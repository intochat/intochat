using System.Text.Json;
using DigitalBrain;
using DigitalBrain.Neurons;
using DigitalBrain.Testing;
using IntoChat.OS.Modules.Mcp;
using IntoChat.OS.Modules.Tools;
using Microsoft.Extensions.DependencyInjection;

namespace IntoChat.OS.Modules.ArtCraft.Tests;

public sealed class StudioNeuronFacts(ArtCraftFixture fixture) : IClassFixture<ArtCraftFixture>
{
    private static readonly BrainId FactsBrain = new("facts");

    [Fact]
    public async Task AnAppThatIsNotArtCraftIsRefused()
    {
        using var person = IntoChat.OS.Tests.TestEdge.Authority.Enter(IntoChat.OS.Tests.TestEdge.Authority.Person("facts", "facts", new BrainId("facts")));
        var runtime = fixture.Runtime;
        var studio = runtime.Get<IArtCraftStudio>(new NeuronId(FactsBrain, "artcraft.studio", "artcraft"));

        await Assert.ThrowsAsync<ArgumentException>(() => studio.Open("paint", TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task AnAppWithoutAnMcpServerInThisDeploymentIsRefused()
    {
        using var person = IntoChat.OS.Tests.TestEdge.Authority.Enter(IntoChat.OS.Tests.TestEdge.Authority.Person("facts", "facts", new BrainId("facts")));
        var runtime = fixture.Runtime;
        var studio = runtime.Get<IArtCraftStudio>(new NeuronId(FactsBrain, "artcraft.studio", "artcraft"));

        await Assert.ThrowsAsync<InvalidOperationException>(() => studio.Open("photocraft", TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task MalformedJsonArgumentsAreRejectedBeforeDispatch()
    {
        using var person = IntoChat.OS.Tests.TestEdge.Authority.Enter(IntoChat.OS.Tests.TestEdge.Authority.Person("facts", "facts", new BrainId("facts")));
        var runtime = fixture.Runtime;
        var studio = runtime.Get<IArtCraftStudio>(new NeuronId(FactsBrain, "artcraft.studio", "artcraft"));

        await Assert.ThrowsAsync<ArgumentException>(() => studio.RunTool("figcraft", "doc_inspect", "not-json", TestContext.Current.CancellationToken));
        await Assert.ThrowsAsync<ArgumentException>(() => studio.RunTool("figcraft", "doc_inspect", "[1,2,3]", TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task McpStudioBackendExecutesDeclarativeProtocolsAndReconnectsOnceOnDroppedSession()
    {
        var ct = TestContext.Current.CancellationToken;
        RecordingMcpToolConnectionNeuron.Calls.Clear();
        RecordingMcpToolConnectionNeuron.DropFirstRunCall = true;
        await using var os = CreateMcpStudioTestOs();
        using var person = os.Edge.Enter(os.Edge.Person("facts", "facts", FactsBrain));
        var studio = os.Brain.Get<IArtCraftStudio>(IArtCraftStudio.StudioKey);

        await AssertPdfCraftProtocolAsync(studio, ct);
        await AssertFilmCraftProtocolAsync(studio, ct);
    }

    private static TestOS CreateMcpStudioTestOs()
    {
        var services = new ServiceCollection();
        services.Configure<ArtCraftModuleOptions>(o =>
        {
            o.BaseUrl = "http://artcraft-suite:8000";
            o.WorkspaceMountRoot = "/workspaces";
        });
        var os = TestOS.Local(o =>
        {
            o.DefaultBrain = FactsBrain;
            o.Services = services.BuildServiceProvider();
        });
        os.Register<ArtCraftStudioNeuron>();
        os.Register<RecordingMcpToolConnectionNeuron>();
        return os;
    }

    private static async Task AssertPdfCraftProtocolAsync(IArtCraftStudio studio, CancellationToken ct)
    {
        var pdfResult = await studio.EditDocument(
            "pdfcraft", "/work/contracts/nda.pdf", "pdf.optimizeAndOcr", "{\"dpi\":300}", "/work/contracts/nda.ocr.pdf", ct: ct);

        Assert.Equal("pdfcraft", pdfResult.App);
        Assert.Equal("/work/contracts/nda.pdf", pdfResult.InputDocument);
        Assert.Equal("/work/contracts/nda.ocr.pdf", pdfResult.OutputDocument);
        Assert.Equal("data:image/png;base64,QUJD", pdfResult.PreviewDataUrl);
        Assert.Contains(RecordingMcpToolConnectionNeuron.Calls, c => c.Tool == "doc_open" && c.Args.Contains("/workspaces/brains/facts/workspace/contracts/nda.pdf", StringComparison.Ordinal));
        Assert.Contains(RecordingMcpToolConnectionNeuron.Calls, c => c.Tool == "command_run" && c.Args.Contains("\"id\":\"pdf.optimizeAndOcr\"", StringComparison.Ordinal));
        Assert.Contains(RecordingMcpToolConnectionNeuron.Calls, c => c.Tool == "doc_save" && c.Args.Contains("\"doc\":7", StringComparison.Ordinal));
    }

    private static async Task AssertFilmCraftProtocolAsync(IArtCraftStudio studio, CancellationToken ct)
    {
        RecordingMcpToolConnectionNeuron.Calls.Clear();
        var filmResult = await studio.EditDocument("filmcraft", "clips/intro.mp4", "timeline.razor", "{\"track\":\"V1\"}", ct: ct);
        Assert.Equal("/work/intro.edited.mp4", filmResult.OutputDocument);
        Assert.Contains(RecordingMcpToolConnectionNeuron.Calls, c => c.Tool == "media_import" && c.Args.Contains("\"paths\":[\"/workspaces/brains/facts/workspace/clips/intro.mp4\"]", StringComparison.Ordinal));
        Assert.DoesNotContain(RecordingMcpToolConnectionNeuron.Calls, c => c.Tool == "doc_save");
    }

    [Neuron(IMcpToolConnection.TypeName)]
    private sealed class RecordingMcpToolConnectionNeuron : Neuron, IMcpToolConnection
    {
        public static List<(string Tool, string Args)> Calls { get; } = [];
        public static bool DropFirstRunCall { get; set; }

        private string? _connectedUrl;

        public Task<McpServerState> ConnectServer(McpConnectionConfig config, CancellationToken ct = default)
        {
            _connectedUrl = config.Url;
            return ReadState(ct);
        }

        public Task<McpServerState> Configure(McpConnectionConfig config, CancellationToken ct = default) => ConnectServer(config, ct);
        public Task DisconnectServer(CancellationToken ct = default) { _connectedUrl = null; return Task.CompletedTask; }

        public Task<McpServerState> ReadState(CancellationToken ct = default)
            => Task.FromResult(new McpServerState("TestCraft", _connectedUrl ?? string.Empty, _connectedUrl is not null,
                [new ToolDescriptor("render_preview", "Preview", "Render", "{}", true)], null, DateTimeOffset.UtcNow));

        public Task<ToolSet> Tools(CancellationToken ct = default)
            => Task.FromResult(new ToolSet("TestCraft", [new ToolDescriptor("render_preview", "Preview", "Render", "{}", true)]));

        public Task<ToolResult> Run(string tool, string arguments, CancellationToken ct = default)
        {
            if (DropFirstRunCall)
            {
                DropFirstRunCall = false;
                throw new HttpRequestException("Simulated upstream mcp-proxy scale-to-zero session drop.");
            }

            lock (Calls) { Calls.Add((tool, arguments)); }

            return tool switch
            {
                "doc_open" => Task.FromResult(new ToolResult(false, "{\"doc\":7}", [])),
                "render_preview" => Task.FromResult(new ToolResult(false, "{\"ok\":true}", [new ToolBlob("image/png", "QUJD")])),
                _ => Task.FromResult(new ToolResult(false, "{\"ok\":true}", [])),
            };
        }

        public Task<IReadOnlyList<string>> List() => Task.FromResult<IReadOnlyList<string>>([]);
        public Task<JsonElement> Run(string tool, JsonElement args, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<IReadOnlyList<ToolDescriptor>> Search(string query, CancellationToken ct = default) => Task.FromResult<IReadOnlyList<ToolDescriptor>>([]);
        public Task<bool> Validate(string tool, JsonElement args, CancellationToken ct = default) => Task.FromResult(true);
    }

    [Fact]
    public void CatalogRegistersCompleteGetArtCraftSuiteWithUniqueIdsAndPorts()
    {
        Assert.True(ArtCraftCatalog.All.Count >= 16);
        var ids = ArtCraftCatalog.All.Select(a => a.Id).ToHashSet(StringComparer.OrdinalIgnoreCase);
        Assert.Equal(ArtCraftCatalog.All.Count, ids.Count);

        var webPorts = ArtCraftCatalog.All.Select(a => a.DefaultWebPort).ToHashSet();
        var mcpPorts = ArtCraftCatalog.All.Select(a => a.DefaultMcpPort).ToHashSet();
        Assert.Equal(ArtCraftCatalog.All.Count, webPorts.Count);
        Assert.Equal(ArtCraftCatalog.All.Count, mcpPorts.Count);

        foreach (var expected in new[]
        {
            "artcraft", "photocraft", "filmcraft", "vectorcraft", "lightcraft", "effectcraft",
            "designcraft", "pdfcraft", "wordcraft", "soundcraft", "deckcraft", "cadcraft",
            "gridcraft", "figcraft", "texturecraft", "materialcraft", "solidcraft"
        })
        {
            Assert.True(ArtCraftCatalog.TryGet(expected, out var descriptor), $"Missing {expected} in ArtCraftCatalog.");
            Assert.NotEmpty(descriptor.Title);
            Assert.NotEmpty(descriptor.CliBinary);
            Assert.StartsWith("#", descriptor.AccentHex, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void WorkspaceMountConfinesEveryPathUnderBrainWorkspaceAndRefusesTraversalOrOtherMounts()
    {
        var alice = new BrainId("alice");
        Assert.Equal("/workspaces/brains/alice/workspace/portrait.png", ArtCraftWorkspaceMount.ToContainerPath(alice, "/work/portrait.png"));
        Assert.Equal("/workspaces/brains/alice/workspace/decks/q4.pptx", ArtCraftWorkspaceMount.ToContainerPath(alice, "decks/q4.pptx"));
        Assert.Equal("/work/decks/q4.pptx", ArtCraftWorkspaceMount.ToStoredPath("decks/q4.pptx"));

        Assert.Throws<ArgumentException>(() => ArtCraftWorkspaceMount.ToContainerPath(alice, "/work/../bob/workspace/secret.png"));
        Assert.Throws<ArgumentException>(() => ArtCraftWorkspaceMount.ToContainerPath(alice, "/local/secret.png"));
        Assert.Throws<ArgumentException>(() => ArtCraftWorkspaceMount.ToContainerPath(alice, "/workspaces/brains/bob/workspace/secret.png"));
    }
}
