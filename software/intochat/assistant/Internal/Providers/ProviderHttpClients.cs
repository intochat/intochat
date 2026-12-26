using IntoChat.AI.Models;
using IntoChat.Sdk.AI;
using Microsoft.Extensions.AI;
using ModelRole = IntoChat.Sdk.AI.ModelRole;

namespace IntoChat.Assistant.Internal.Providers;

internal sealed class AnthropicHttpClient(HttpClient http)
{
    public HttpClient Http { get; } = http;
}

internal sealed class OpenAiHttpClient(HttpClient http)
{
    public HttpClient Http { get; } = http;
}

internal sealed class GoogleGeminiHttpClient(HttpClient http)
{
    public HttpClient Http { get; } = http;
}

internal sealed class CloudProHttpClient(HttpClient http)
{
    public HttpClient Http { get; } = http;
}

internal interface IProviderChatClientFactory
{
    Task<(IChatClient Client, string ModelId)> CreateAsync(ModelRole role, ModelId? explicitModel, CancellationToken ct = default);
}

internal sealed class DefaultProviderChatClientFactory(
    AnthropicHttpClient anthropic,
    OpenAiHttpClient openAi,
    GoogleGeminiHttpClient google,
    CloudProHttpClient cloudPro) : IProviderChatClientFactory
{
    private readonly AnthropicHttpClient _anthropic = anthropic;
    private readonly OpenAiHttpClient _openAi = openAi;
    private readonly GoogleGeminiHttpClient _google = google;
    private readonly CloudProHttpClient _cloudPro = cloudPro;

    public Task<(IChatClient Client, string ModelId)> CreateAsync(ModelRole role, ModelId? explicitModel, CancellationToken ct = default)
    {
        var modelId = explicitModel?.Value ?? role switch
        {
            ModelRole.Fast => "gemini-2.5-flash",
            ModelRole.Code => "claude-sonnet-4-6",
            ModelRole.Deep => "claude-opus-4-6",
            _ => "claude-sonnet-4-6",
        };

        var http = modelId.StartsWith("claude", StringComparison.OrdinalIgnoreCase)
            ? _anthropic.Http
            : modelId.StartsWith("gpt", StringComparison.OrdinalIgnoreCase) || modelId.StartsWith("o", StringComparison.OrdinalIgnoreCase)
                ? _openAi.Http
                : modelId.StartsWith("gemini", StringComparison.OrdinalIgnoreCase)
                    ? _google.Http
                    : _cloudPro.Http;

        IChatClient client = new HttpBackedChatClient(http, modelId);
        return Task.FromResult((client, modelId));
    }

    private sealed class HttpBackedChatClient(HttpClient http, string modelId) : IChatClient
    {
        public async Task<ChatResponse> GetResponseAsync(
            IEnumerable<ChatMessage> messages,
            ChatOptions? options = null,
            CancellationToken cancellationToken = default)
        {
            using var req = new HttpRequestMessage(HttpMethod.Post, "chat/completions");
            using var resp = await http.SendAsync(req, cancellationToken);
            resp.EnsureSuccessStatusCode();
            var body = await resp.Content.ReadAsStringAsync(cancellationToken);
            return new ChatResponse(new ChatMessage(ChatRole.Assistant, body)) { ModelId = modelId };
        }

        public async IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
            IEnumerable<ChatMessage> messages,
            ChatOptions? options = null,
            [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken cancellationToken = default)
        {
            var response = await GetResponseAsync(messages, options, cancellationToken);
            yield return new ChatResponseUpdate(ChatRole.Assistant, response.Text) { ModelId = modelId };
        }

        public object? GetService(Type serviceType, object? serviceKey = null) => null;

        public void Dispose() { }
    }
}
