using System.ClientModel;
using System.Runtime.CompilerServices;
using Microsoft.Extensions.AI;
using OpenAI;

namespace IntoChat.OS.Modules.Devices.Runtimes.LlamaCpp;

internal sealed class LazyLlamaCppChatClient(string modelId, Func<CancellationToken, Task<Uri>> ensureEndpoint) : IChatClient
{
    private static readonly TimeSpan InferenceNetworkTimeout = TimeSpan.FromMinutes(15);
    private readonly ChatClientMetadata _metadata = new("llama-cpp", defaultModelId: modelId);

    public async Task<ChatResponse> GetResponseAsync(
        IEnumerable<ChatMessage> messages,
        ChatOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        var inner = await ResolveClientAsync(cancellationToken).ConfigureAwait(false);
        return await inner.GetResponseAsync(messages, options, cancellationToken).ConfigureAwait(false);
    }

    public async IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
        IEnumerable<ChatMessage> messages,
        ChatOptions? options = null,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        var inner = await ResolveClientAsync(cancellationToken).ConfigureAwait(false);
        await foreach (var update in inner.GetStreamingResponseAsync(messages, options, cancellationToken).ConfigureAwait(false))
        {
            yield return update;
        }
    }

    public object? GetService(Type serviceType, object? serviceKey = null)
    {
        ArgumentNullException.ThrowIfNull(serviceType);
        if (serviceKey is not null) { return null; }
        if (serviceType == typeof(ChatClientMetadata)) { return _metadata; }
        return serviceType.IsInstanceOfType(this) ? this : null;
    }

    public void Dispose() { }

    private async Task<IChatClient> ResolveClientAsync(CancellationToken ct)
    {
        var endpoint = await ensureEndpoint(ct).ConfigureAwait(false);
        var clientOptions = new OpenAIClientOptions { Endpoint = endpoint, NetworkTimeout = InferenceNetworkTimeout };
        return new OpenAIClient(new ApiKeyCredential("local"), clientOptions).GetChatClient(modelId).AsIChatClient();
    }
}
