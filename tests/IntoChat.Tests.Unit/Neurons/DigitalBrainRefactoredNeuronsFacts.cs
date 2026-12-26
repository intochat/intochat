using System.Net;
using System.Runtime.CompilerServices;
using System.Text;
using Hanzhad.DevTools;
using IntoChat.Assistant;
using IntoChat.Runtime.Hosting;
using IntoChat.Sandbox;
using IntoChat.Sandbox.Wire;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace IntoChat.Tests.Unit.Neurons;

public sealed class DigitalBrainRefactoredNeuronsFacts
{
    [Fact]
    public async Task DevContainerNeuronAcquiresExecsAndReleasesSlot()
    {
        var ct = TestContext.Current.CancellationToken;
        var fake = new FakeOrchestrator();
        var state = new InMemoryNeuronState<DevContainerState>();
        var synapses = new InMemoryNeuronState<SynapseTable>();
        using var sp = new ServiceCollection().BuildServiceProvider();
        var dc = new DevContainer(state, synapses, fake);
        dc.AttachTestContext(new NeuronId(new BrainId("b1"), "devcontainer", "repo"), sp);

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
