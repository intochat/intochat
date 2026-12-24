using System.Net;
using System.Runtime.CompilerServices;
using System.Text;
using Hanzhad.DevTools;
using IntoChat.Ino;
using IntoChat.Runtime.Hosting;
using IntoChat.Sandbox;
using IntoChat.Sandbox.Wire;
using IntoChat.Software.Qdrant;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Configuration;

namespace IntoChat.Tests.Unit.Neurons;

public sealed class DigitalBrainRefactoredNeuronsFacts
{
    [Fact]
    public async Task QdrantNeuronEnsuresCollectionUpsertsAndSearches()
    {
        var ct = TestContext.Current.CancellationToken;
        var seenPaths = new List<string>();
        using var handler = new StubHandler((req, _) =>
        {
            seenPaths.Add($"{req.Method} {req.RequestUri!.AbsolutePath}");
            var json = req.RequestUri.AbsolutePath.EndsWith("/points/search", StringComparison.Ordinal)
                ? """{"result":[{"id":"doc-1","score":0.94,"payload":{"title":"Hello"}}]}"""
                : """{"status":"ok"}""";
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(json, Encoding.UTF8, "application/json"),
            });
        });

        using var http = new HttpClient(handler) { BaseAddress = new Uri("http://qdrant.local:6333") };
        var state = new InMemoryNeuronState<QdrantState>();
        var synapses = new InMemoryNeuronState<SynapseTable>();
        var qdrant = new Qdrant(state, synapses, new FixedHttpClientFactory(http));
        qdrant.AttachTestContext(new NeuronId(new BrainId("b1"), "qdrant", "docs"));

        await qdrant.EnsureCollection(3, ct);
        Assert.True(state.State.Initialized);
        Assert.Equal(3, state.State.Dimensions);

        await qdrant.Upsert([new VectorPoint("doc-1", [0.1f, 0.2f, 0.3f], new() { ["title"] = "Hello" })], ct);
        var hits = await qdrant.Search([0.1f, 0.2f, 0.3f], limit: 5, ct: ct);

        Assert.Single(hits);
        Assert.Equal("doc-1", hits[0].Id);
        Assert.Equal("Hello", hits[0].Payload?["title"]);
        Assert.Contains("PUT /collections/b1_docs", seenPaths);
        Assert.Contains("PUT /collections/b1_docs/points", seenPaths);
        Assert.Contains("POST /collections/b1_docs/points/search", seenPaths);
    }

    [Fact]
    public async Task DevContainerNeuronAcquiresExecsAndReleasesSlot()
    {
        var ct = TestContext.Current.CancellationToken;
        var fake = new FakeOrchestrator();
        var state = new InMemoryNeuronState<DevContainerState>();
        var synapses = new InMemoryNeuronState<SynapseTable>();
        var dc = new DevContainer(state, synapses, fake);
        dc.AttachTestContext(new NeuronId(new BrainId("b1"), "devcontainer", "repo"));

        var lease = await dc.AcquireSlot("/projects/intochat", "main", ct);
        Assert.Equal("warm-slot-1", lease.SlotId);

        var exec = await dc.Exec(["dotnet", "--version"], "/projects/intochat", ct);
        Assert.Equal(0, exec.ExitCode);
        Assert.Equal("11.0.100", exec.Stdout);

        await dc.ReleaseSlot(ct);
        Assert.Null(await dc.CurrentLease());
        Assert.True(fake.Released);
    }

    [Fact]
    public async Task InoNeuronRunsTurnThroughMicrosoftAgentsAiHarness()
    {
        var ct = TestContext.Current.CancellationToken;
        var state = new InMemoryNeuronState<InoState>();
        var synapses = new InMemoryNeuronState<SynapseTable>();
        var ino = new Ino(state, synapses, new StubChatClient("Hello from Harness!"));
        ino.AttachTestContext(new NeuronId(new BrainId("b1"), "ino", "main"));

        var emitted = new List<Signal>();
        await foreach (var sig in ino.RunTurn("Say hi", ct))
        {
            emitted.Add(sig);
        }

        Assert.Contains(emitted, s => s is InoTurnChunk { TextDelta: "Hello from Harness!" });
        Assert.Contains(emitted, s => s is InoTurnCompleted { FullText: "Hello from Harness!" });
        Assert.Equal(1, state.State.TurnCount);
    }

    [Fact]
    public async Task SandboxCompilesVerifiesAndExecutesScriptInCollectibleAlc()
    {
        var ct = TestContext.Current.CancellationToken;
        var compiler = new SandboxScriptCompiler();
        var compile = compiler.Compile(new CompileScriptWireRequest(
            ScriptId: "echo_demo",
            Files:
            [
                new SourceFileEntry("script.cs", """
                    using System.Threading;
                    using System.Threading.Tasks;

                    public sealed class EchoScript
                    {
                        public Task<string> HandleAsync(string payloadJson, CancellationToken ct)
                            => Task.FromResult("{\"echo\":" + payloadJson + "}");
                    }
                    """),
            ],
            IsPackage: false));

        Assert.True(compile.Succeeded, string.Join("; ", compile.Errors));
        Assert.NotNull(compile.AssemblyBase64);

        var host = new SandboxAppHost();
        _ = await host.DeployAsync(new DeployAppRequest(
            "b1", "echo_demo", "1", compile.Sha256, compile.AssemblyBase64!, null, "http://127.0.0.1"), ct);

        var reply = await host.DispatchAsync(new DispatchAppRequest(
            "b1", "echo_demo", "signal", "ping", "{\"n\":42}", null, null, "http://127.0.0.1", "tok"), ct);

        Assert.True(reply.Handled);
        Assert.Equal("{\"echo\":{\"n\":42}}", reply.ResultJson);

        var unload = await host.UnloadAsync(new UnloadAppRequest("b1", "echo_demo"));
        Assert.True(unload.Unloaded);
    }

    [Fact]
    public void AzureStorageOrleansStorageProviderActivatesWhenCloudStorageConfigured()
    {
        var config = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["IntoChatOS:Cloud:Storage:BlobEndpoint"] = "https://intochat.blob.core.windows.net",
            })
            .Build();

        var provider = new AzureStorageOrleansStorageProvider();
        Assert.True(provider.CanConfigure(config));
        Assert.Equal(200, provider.Priority);
    }

    private sealed class FixedHttpClientFactory(HttpClient client) : IHttpClientFactory
    {
        public HttpClient CreateClient(string name) => client;
    }

    private sealed class StubHandler(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> fn) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            => fn(request, cancellationToken);
    }

    private sealed class FakeOrchestrator : IDevContainerOrchestratorClient
    {
        public bool Released { get; private set; }
        public Task<string> AcquireWarmSlotAsync(string workspace, string? branch, CancellationToken ct) => Task.FromResult("warm-slot-1");
        public Task<DevContainerExecResult> ExecAsync(string slotId, IReadOnlyList<string> command, string? workdir, CancellationToken ct)
            => Task.FromResult(new DevContainerExecResult(0, "11.0.100", string.Empty));
        public Task ReleaseSlotAsync(string slotId, CancellationToken ct) { Released = true; return Task.CompletedTask; }
    }

    private sealed class StubChatClient(string reply) : IChatClient
    {
        public Task<ChatResponse> GetResponseAsync(IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default)
            => Task.FromResult(new ChatResponse(new ChatMessage(ChatRole.Assistant, reply)));

        public async IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
            IEnumerable<ChatMessage> messages,
            ChatOptions? options = null,
            [EnumeratorCancellation] CancellationToken cancellationToken = default)
        {
            await Task.CompletedTask;
            yield return new ChatResponseUpdate(ChatRole.Assistant, reply);
        }

        public object? GetService(Type serviceType, object? serviceKey = null) => null;
        public void Dispose() { }
    }
}
