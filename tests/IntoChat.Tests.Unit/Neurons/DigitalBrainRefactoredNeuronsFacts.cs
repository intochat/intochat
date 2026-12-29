using System.Net;
using System.Runtime.CompilerServices;
using System.Text;
using IntoChat.Runtime.Hosting;
using IntoChat.Sdk.Orleans.Serialization;
using IntoChat.Sdk.Sandbox;
using IntoChat.Sdk.Sandbox.Wire;
using IntoChat.Software.Assistant;
using IntoChat.Software.Assistant.Contracts;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace IntoChat.Tests.Unit.Neurons;

public sealed class DigitalBrainRefactoredNeuronsFacts
{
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
