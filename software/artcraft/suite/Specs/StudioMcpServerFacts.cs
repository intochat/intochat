using System.Text.Json;
using ArtCraft.Software.Suite.Contracts;
using ArtCraft.Software.Suite.Internal;
using IntoChat.Sdk.Storage;
using IntoChat.Sdk.Tools;
using Microsoft.Extensions.Options;
using Xunit;

namespace ArtCraft.Software.Suite.Specs;

public sealed class StudioMcpServerFacts
{
    private static readonly BrainId Brain = new("owner");

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task ListingTools_OffersTheStudiosCommandsWithoutOpeningAWindow()
    {
        var bridge = new FakeBridge { Open = false };

        var tools = await Server(bridge).ListToolsAsync(Brain, Ct);

        Assert.Equal(
            ["list_commands", "run_command", "inspect_document", "screenshot", "request", "open_file", "save_file"],
            tools.Select(static t => t.Name));
        Assert.All(tools, static t => Assert.Equal("object", JsonDocument.Parse(t.InputSchema).RootElement.GetProperty("type").GetString()));
        Assert.Empty(bridge.Opened);
    }

    [Fact]
    public async Task RunCommand_OpensTheStudioWhenItIsClosed_ThenRunsTheCommandInIt()
    {
        var bridge = new FakeBridge { Open = false, Replies = { ["execute"] = """{"id":7}""" } };

        var result = await Server(bridge).CallToolAsync(
            Brain, "run_command", """{"command":"shape.rectangle","params":{"width":100}}""", Ct);

        Assert.False(result.IsError, result.Text);
        Assert.Equal("""{"id":7}""", result.Text);
        Assert.Equal(["figcraft"], bridge.Opened);
        var (method, sent) = Assert.Single(bridge.Calls);
        Assert.Equal("execute", method);
        using var json = JsonDocument.Parse(sent);
        Assert.Equal("shape.rectangle", json.RootElement.GetProperty("command").GetString());
        Assert.Equal(100, json.RootElement.GetProperty("params").GetProperty("width").GetInt32());
    }

    [Fact]
    public async Task RunCommand_WaitsForAStudioThatIsStillLoading()
    {
        var bridge = new FakeBridge { NotReadyReplies = 2, Replies = { ["execute"] = "true" } };

        var result = await Server(bridge).CallToolAsync(Brain, "run_command", """{"command":"edit.undo"}""", Ct);

        Assert.False(result.IsError, result.Text);
        Assert.Equal(3, bridge.Calls.Count);
    }

    [Theory]
    [InlineData("""[{"id":"align.left","label":"Align left","params":"ids"},{"id":"align.top","label":"Align top"},{"id":"edit.undo","label":"Undo"}]""")]
    [InlineData("""{"commands":[{"id":"align.left","label":"Align left","params":"ids"},{"id":"align.top","label":"Align top"},{"id":"edit.undo","label":"Undo"}]}""")]
    public async Task ListCommands_FiltersAndSaysHowManyThereAre(string reply)
    {
        var bridge = new FakeBridge
        {
            Replies =
            {
                ["commands"] = reply,
            },
        };

        var result = await Server(bridge).CallToolAsync(Brain, "list_commands", """{"filter":"ALIGN","limit":1}""", Ct);

        using var json = JsonDocument.Parse(result.Text);
        Assert.Equal(3, json.RootElement.GetProperty("total").GetInt32());
        Assert.Equal(2, json.RootElement.GetProperty("matched").GetInt32());
        var command = Assert.Single(json.RootElement.GetProperty("commands").EnumerateArray());
        Assert.Equal("align.left", command.GetProperty("id").GetString());
        Assert.Equal("ids", command.GetProperty("params").GetString());
    }

    [Theory]
    [InlineData("\"iVBORw0KGgoAAA\"")]
    [InlineData("\"data:image/png;base64,iVBORw0KGgoAAA\"")]
    [InlineData("""{"width":10,"png":"iVBORw0KGgoAAA"}""")]
    public async Task Screenshot_ComesBackAsAnImage(string reply)
    {
        var bridge = new FakeBridge { Replies = { ["screenshot"] = reply } };

        var result = await Server(bridge).CallToolAsync(Brain, "screenshot", "{}", Ct);

        Assert.False(result.IsError, result.Text);
        Assert.Equal(new ToolBlob("image/png", "iVBORw0KGgoAAA"), Assert.Single(result.Blobs));
        Assert.DoesNotContain("iVBORw0KGgo", result.Text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Request_ReachesAnyOtherStudioMethod()
    {
        var bridge = new FakeBridge { Replies = { ["node.get"] = """{"id":2}""" } };

        var result = await Server(bridge).CallToolAsync(Brain, "request", """{"method":"node.get","params":{"id":2}}""", Ct);

        Assert.Equal("""{"id":2}""", result.Text);
        Assert.Equal(("node.get", """{"id":2}"""), Assert.Single(bridge.Calls));
    }

    [Fact]
    public async Task OpenFile_OpensThatDocumentInTheStudio()
    {
        var bridge = new FakeBridge();

        var result = await Server(bridge).CallToolAsync(Brain, "open_file", """{"path":"/work/My Kit.figcraft"}""", Ct);

        Assert.False(result.IsError, result.Text);
        Assert.Equal(["figcraft?doc=%2Fwork%2FMy%20Kit.figcraft"], bridge.Opened);
    }

    [Fact]
    public async Task StudioRefusal_IsAnErrorWithTheStudiosOwnWords()
    {
        var bridge = new FakeBridge { Failure = "unknown command 'nope'" };

        var result = await Server(bridge).CallToolAsync(Brain, "run_command", """{"command":"nope"}""", Ct);

        Assert.True(result.IsError);
        Assert.Contains("unknown command 'nope'", result.Text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task StudioThatNeverOpens_IsAnErrorNotAnEmptySuccess()
    {
        var bridge = new FakeBridge { Open = false, CanOpen = false };

        var result = await Server(bridge).CallToolAsync(Brain, "inspect_document", "{}", Ct);

        Assert.True(result.IsError);
        Assert.Contains("FigCraft did not answer", result.Text, StringComparison.Ordinal);
        Assert.Empty(bridge.Calls);
    }

    [Theory]
    [InlineData("no_such_tool", "{}")]
    [InlineData("run_command", "{}")]
    [InlineData("run_command", "[]")]
    public async Task UnknownToolOrBadArguments_AreErrorsAndNeverOpenAWindow(string tool, string arguments)
    {
        var bridge = new FakeBridge { Open = false };

        var result = await Server(bridge).CallToolAsync(Brain, tool, arguments, Ct);

        Assert.True(result.IsError);
        Assert.Empty(bridge.Opened);
    }

    private static ArtCraftStudioMcpServer Server(FakeBridge bridge)
        => new(ArtCraftCatalog.Find("figcraft")!, new OneNeuron(bridge), Options.Create(new ArtCraftOptions()), TimeProvider.System);

    private sealed class OneNeuron(FakeBridge bridge) : INeuronProxies
    {
        public T Get<T>(NeuronId id)
            where T : class
            => (T)(object)bridge;
    }

    private sealed class FakeBridge : IWebViewBridge
    {
        public bool Open { get; set; } = true;
        public bool CanOpen { get; init; } = true;
        public int NotReadyReplies { get; set; }
        public string? Failure { get; init; }
        public Dictionary<string, string> Replies { get; } = [];
        public List<string> Opened { get; } = [];
        public List<(string Method, string Params)> Calls { get; } = [];

        public Task<bool> HasActiveSessionAsync(string studioId, CancellationToken ct = default) => Task.FromResult(Open);

        public Task OpenStudioWindowAsync(string appTarget, CancellationToken ct = default)
        {
            Opened.Add(appTarget);
            Open = CanOpen;
            return Task.CompletedTask;
        }

        public Task<bool> WaitForReadyAsync(string studioId, TimeSpan timeout, CancellationToken ct = default) => Task.FromResult(Open);

        public Task<string> InvokeDomToolAsync(string studioId, string tool, string paramsJson, TimeSpan timeout, CancellationToken ct = default)
        {
            Calls.Add((tool, paramsJson));
            if (NotReadyReplies-- > 0) { throw new InvalidOperationException("craft-web-api window.figcraft is not available."); }
            return Failure is null ? Task.FromResult(Replies[tool]) : throw new InvalidOperationException(Failure);
        }

        public Task<StudioSaveResult> SaveActiveDocumentAsync(string studioId, string? saveAsPath, TimeSpan timeout, CancellationToken ct = default)
            => Task.FromResult(new StudioSaveResult(true, studioId, saveAsPath ?? "open.figcraft", 3, null, 1));

        public Task NotifyDocumentUpdatedAsync(string studioId, StorageRef documentRef, CancellationToken ct = default) => Task.CompletedTask;

        public Task Fire(Impulse<Signal> impulse) => throw new NotSupportedException();

        public Task Connect(SynapseEdge synapse, CancellationToken ct = default) => throw new NotSupportedException();

        public Task Disconnect(SynapseId id, CancellationToken ct = default) => throw new NotSupportedException();

        public ValueTask<SynapseEdge[]> Synapses() => throw new NotSupportedException();

        public Task Reinforce(CauseId cause, Outcome outcome, CancellationToken ct = default) => throw new NotSupportedException();

        public IAsyncEnumerable<Impulse<Signal>> Propagate(Impulse<Signal> impulse, CancellationToken ct = default) => throw new NotSupportedException();
    }
}
