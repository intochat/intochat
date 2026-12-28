using IntoChat.Software.Assistant.Contracts;
using ModelRole = IntoChat.Sdk.AI.ModelRole;
using System.ClientModel;
using System.ClientModel.Primitives;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using IntoChat.Sdk.AI;
using IntoChat.Sdk.AI.Models;
using IntoChat.Sdk.Secrets;
using IntoChat.Sdk.AI.Agents;
using IntoChat.Sdk.AI.Audio;
using IntoChat.Sdk.AI.Knowledge;
using IntoChat.Telemetry;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Options;
using OllamaSharp;
using OpenAI;
using Polly;
using Polly.CircuitBreaker;
using Polly.Retry;
using Polly.Timeout;

namespace IntoChat.Software.Assistant.Internal.Providers;

internal sealed class IntoChatInferenceHttpClient(HttpClient http)
{
    public HttpClient Http { get; } = http;
}

internal sealed class OpenRouterHttpClient(HttpClient http)
{
    public HttpClient Http { get; } = http;
}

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

internal sealed class OllamaHttpClient(HttpClient http)
{
    public HttpClient Http { get; } = http;
}

internal sealed class NoProviderConfiguredException()
    : InvalidOperationException("no_provider_configured: Connect an AI provider key in Settings or start local Ollama.");

internal interface IProviderChatClientFactory
{
    Task<(IChatClient Client, string ModelId)> CreateAsync(
        BrainId brain,
        ModelRole role,
        ModelId? explicitModel,
        CancellationToken ct = default)
        => CreateAsync(brain, role, explicitModel, routerSnapshot: null, ct);

    Task<(IChatClient Client, string ModelId)> CreateAsync(
        BrainId brain,
        ModelRole role,
        ModelId? explicitModel,
        ProviderRouterSnapshotDto? routerSnapshot,
        CancellationToken ct = default);
}

internal sealed class SmartRoutingChatClientFactory(
    OpenRouterHttpClient openRouter,
    AnthropicHttpClient anthropic,
    OpenAiHttpClient openAi,
    GoogleGeminiHttpClient google,
    CloudProHttpClient cloudPro,
    OllamaHttpClient ollama,
    ISecretStatus? secretStatus = null,
    IOptions<AssistantOptions>? options = null,
    LocalLlamaCppRuntime? localLlama = null,
    LocalLlamaCppHttpClient? localLlamaHttp = null,
    IntoChatInferenceHttpClient? intoChat = null,
    ILocalInferenceDiscovery? discovery = null,
    TimeProvider? clock = null) : IProviderChatClientFactory
{
    private readonly ResiliencePipeline _resiliencePipeline = CreateDefaultResiliencePipeline(clock ?? TimeProvider.System);

    internal static ResiliencePipeline CreateDefaultResiliencePipeline(TimeProvider timeProvider) =>
        new ResiliencePipelineBuilder { TimeProvider = timeProvider }
            .AddRetry(new RetryStrategyOptions
            {
                MaxRetryAttempts = 2,
                Delay = TimeSpan.FromMilliseconds(200),
                BackoffType = DelayBackoffType.Exponential,
                UseJitter = true,
                ShouldHandle = new PredicateBuilder()
                    .Handle<HttpRequestException>()
                    .Handle<TimeoutRejectedException>()
                    .Handle<ClientResultException>(static ex => ex.Status is 429 or 502 or 503 or 504),
            })
            .AddCircuitBreaker(new CircuitBreakerStrategyOptions
            {
                FailureRatio = 0.5,
                MinimumThroughput = 5,
                SamplingDuration = TimeSpan.FromSeconds(30),
                BreakDuration = TimeSpan.FromSeconds(15),
                ShouldHandle = new PredicateBuilder()
                    .Handle<HttpRequestException>()
                    .Handle<TimeoutRejectedException>(),
            })
            .AddTimeout(TimeSpan.FromSeconds(120))
            .Build();

    internal static IChatClient BuildGuardedChatClient(
        IChatClient rawClient,
        ResiliencePipeline resiliencePipeline,
        bool applyOllamaContextFloor,
        int minContextTokens = 16_384,
        int maxContextTokens = 131_072)
    {
        var builder = rawClient.AsBuilder()
            .UseOpenTelemetry(
                sourceName: IntoChatTelemetry.ServiceName,
                configure: static o => o.EnableSensitiveData = false)
            .Use(inner => new PollyResilienceChatClient(inner, resiliencePipeline));

        if (applyOllamaContextFloor)
        {
            builder = builder.Use(inner => new OllamaContextFloorChatClient(inner, minContextTokens, maxContextTokens));
        }

        return builder
            .Use(static inner => new ReasoningStreamSanitizerChatClient(inner))
            .Build();
    }
    public Task<(IChatClient Client, string ModelId)> CreateAsync(
        BrainId brain,
        ModelRole role,
        ModelId? explicitModel,
        CancellationToken ct = default)
        => CreateAsync(brain, role, explicitModel, routerSnapshot: null, ct);

    public async Task<(IChatClient Client, string ModelId)> CreateAsync(
        BrainId brain,
        ModelRole role,
        ModelId? explicitModel,
        ProviderRouterSnapshotDto? routerSnapshot,
        CancellationToken ct = default)
    {
        var tier = ModelTierExtensions.FromModelRole(role);
        if (explicitModel is { Value.Length: > 0 } explicitId
            && !string.Equals(explicitId.Value, "auto", StringComparison.OrdinalIgnoreCase)
            && !string.Equals(explicitId.Value, "intochat/auto", StringComparison.OrdinalIgnoreCase))
        {
            var mappedTier = explicitId.Value.Trim().ToLowerInvariant() switch
            {
                "intochat/spark" or "intochat/light" => (ModelTier?)ModelTier.Light,
                "intochat/medium" => ModelTier.Medium,
                "intochat/deep" or "intochat/hard" => ModelTier.Hard,
                _ => null,
            };

            if (mappedTier is { } t)
            {
                tier = t;
            }
            else
            {
                return BuildExplicit(explicitId.Value);
            }
        }

        // 1. Honor explicit or auto-resolved role binding from ModelCatalog when available
        var bound = routerSnapshot?.RoleBindings?.FirstOrDefault(b => b.Tier == tier);
        if (bound is { IsReady: true, ResolvedModelId.Length: > 0 })
        {
            return BuildExplicit(bound.ResolvedModelId);
        }

        var local = discovery is not null
            ? await discovery.DiscoverAsync(ct: ct).ConfigureAwait(false)
            : null;
        var candidates = new List<(IChatClient Client, string ModelId)>();
        var preferLocal = string.Equals(routerSnapshot?.RoutingProfile, "local-first", StringComparison.OrdinalIgnoreCase);

        if (preferLocal)
        {
            AddLocalCandidates(candidates, local, tier);
            await AddCloudCandidatesAsync(candidates, brain, role, ct).ConfigureAwait(false);
        }
        else
        {
            await AddCloudCandidatesAsync(candidates, brain, role, ct).ConfigureAwait(false);
            AddLocalCandidates(candidates, local, tier);
        }

        if (candidates.Count == 0)
        {
            throw new NoProviderConfiguredException();
        }

        if (candidates.Count == 1)
        {
            return candidates[0];
        }

        return (new OrderedFailoverChatClient(candidates), candidates[0].ModelId);
    }

    private async Task AddCloudCandidatesAsync(
        List<(IChatClient Client, string ModelId)> candidates,
        BrainId brain,
        ModelRole role,
        CancellationToken ct)
    {
        if (await HasIntoChatInferenceAsync(brain, ct).ConfigureAwait(false))
        {
            var upstreamModel = ResolveIntoChatUpstreamModel(role);
            candidates.Add((CreateIntoChatClient(upstreamModel), upstreamModel));
        }

        if (await HasSecretAsync(brain, "provider.openrouter.api_key", ct).ConfigureAwait(false))
        {
            var model = role switch
            {
                ModelRole.Fast => "openrouter/auto",
                ModelRole.Code => "anthropic/claude-sonnet-4.5",
                ModelRole.Deep => "anthropic/claude-opus-4.5",
                _ => "openrouter/auto",
            };
            candidates.Add((CreateOpenAiCompatible(openRouter.Http, model), model));
        }

        if (await HasSecretAsync(brain, "provider.anthropic.api_key", ct).ConfigureAwait(false))
        {
            var model = role == ModelRole.Deep ? "claude-opus-4-6" : "claude-sonnet-4-6";
            candidates.Add((BuildGuardedChatClient(new AnthropicMessagesSseChatClient(anthropic.Http, model), _resiliencePipeline, applyOllamaContextFloor: false), model));
        }

        if (await HasSecretAsync(brain, "provider.openai.api_key", ct).ConfigureAwait(false))
        {
            var model = role == ModelRole.Fast ? "gpt-4.1-mini" : "gpt-4.1";
            candidates.Add((CreateOpenAiCompatible(openAi.Http, model), model));
        }

        if (await HasSecretAsync(brain, "provider.google.api_key", ct).ConfigureAwait(false))
        {
            var model = role == ModelRole.Deep ? "gemini-2.5-pro" : "gemini-2.5-flash";
            candidates.Add((CreateOpenAiCompatible(google.Http, model), model));
        }

        if (await HasSecretAsync(brain, "provider.host.api_key", ct).ConfigureAwait(false))
        {
            candidates.Add((CreateOpenAiCompatible(cloudPro.Http, "intochat/auto"), "intochat/auto"));
        }
    }

    private void AddLocalCandidates(
        List<(IChatClient Client, string ModelId)> candidates,
        LocalDiscoverySnapshot? local,
        ModelTier tier)
    {
        if (local is { Ollama.IsAvailable: true, Ollama.Models.Length: > 0 })
        {
            var chosen = tier == ModelTier.Light ? local.Ollama.Models[^1] : local.Ollama.Models[0];
            var tag = chosen.ModelId.StartsWith("ollama/", StringComparison.OrdinalIgnoreCase)
                ? chosen.ModelId["ollama/".Length..]
                : chosen.ModelId;
            candidates.Add((BuildGuardedChatClient(new OllamaApiClient(local.OllamaUri, tag), _resiliencePipeline, applyOllamaContextFloor: true), $"ollama/{tag}"));
        }
        else if (options?.Value.OllamaEndpoint is { } explicitOllamaUri)
        {
            const string fallbackTag = "llama3.2";
            candidates.Add((BuildGuardedChatClient(new OllamaApiClient(explicitOllamaUri, fallbackTag), _resiliencePipeline, applyOllamaContextFloor: true), $"ollama/{fallbackTag}"));
        }

        if (localLlama is { HasLocalAssets: true } && localLlamaHttp is not null)
        {
            var ggufs = localLlama.DiscoverModels();
            var chosen = ggufs.Count > 0
                ? (tier == ModelTier.Light ? ggufs[^1].Alias : ggufs[0].Alias)
                : "local";
            candidates.Add((BuildGuardedChatClient(new LazyLlamaCppChatClient(localLlama, localLlamaHttp.Http, chosen, preferSmallest: tier == ModelTier.Light), _resiliencePipeline, applyOllamaContextFloor: false), $"llamacpp/{chosen}"));
        }
    }

    private (IChatClient Client, string ModelId) BuildExplicit(string modelId)
    {
        if (modelId.StartsWith("intochat/", StringComparison.OrdinalIgnoreCase))
        {
            var role = string.Equals(modelId, "intochat/deep", StringComparison.OrdinalIgnoreCase)
                ? ModelRole.Deep
                : ModelRole.Chat;
            return (CreateIntoChatClient(ResolveIntoChatUpstreamModel(role)), modelId);
        }

        if (modelId.StartsWith("llamacpp/", StringComparison.OrdinalIgnoreCase)
            && localLlama is not null
            && localLlamaHttp is not null)
        {
            var alias = modelId["llamacpp/".Length..];
            return (BuildGuardedChatClient(new LazyLlamaCppChatClient(localLlama, localLlamaHttp.Http, alias), _resiliencePipeline, applyOllamaContextFloor: false), modelId);
        }

        if (modelId.StartsWith("ollama/", StringComparison.OrdinalIgnoreCase))
        {
            var tag = modelId["ollama/".Length..];
            var uri = options?.Value.OllamaEndpoint ?? ollama.Http.BaseAddress ?? new Uri("http://localhost:11434/");
            return (BuildGuardedChatClient(new OllamaApiClient(uri, tag), _resiliencePipeline, applyOllamaContextFloor: true), modelId);
        }

        if (modelId.Contains('/', StringComparison.Ordinal))
        {
            return (CreateOpenAiCompatible(openRouter.Http, modelId), modelId);
        }

        if (modelId.StartsWith("claude", StringComparison.OrdinalIgnoreCase))
        {
            return (BuildGuardedChatClient(new AnthropicMessagesSseChatClient(anthropic.Http, modelId), _resiliencePipeline, applyOllamaContextFloor: false), modelId);
        }

        if (modelId.StartsWith("gpt", StringComparison.OrdinalIgnoreCase)
            || modelId.StartsWith("o1", StringComparison.OrdinalIgnoreCase)
            || modelId.StartsWith("o3", StringComparison.OrdinalIgnoreCase)
            || modelId.StartsWith("o4", StringComparison.OrdinalIgnoreCase))
        {
            return (CreateOpenAiCompatible(openAi.Http, modelId), modelId);
        }

        if (modelId.StartsWith("gemini", StringComparison.OrdinalIgnoreCase))
        {
            return (CreateOpenAiCompatible(google.Http, modelId), modelId);
        }

        return (CreateOpenAiCompatible(cloudPro.Http, modelId), modelId);
    }

    private async Task<bool> HasIntoChatInferenceAsync(BrainId brain, CancellationToken ct)
    {
        if (options?.Value.IntoChatEndpoint is not null)
        {
            return true;
        }

        return await HasSecretAsync(brain, "provider.intochat.api_key", ct)
            || await HasSecretAsync(brain, "provider.google.api_key", ct);
    }

    private string ResolveIntoChatUpstreamModel(ModelRole role)
    {
        var fast = string.IsNullOrWhiteSpace(options?.Value.IntoChatFastModel)
            ? "gemini-2.5-flash"
            : options.Value.IntoChatFastModel.Trim();
        var deep = string.IsNullOrWhiteSpace(options?.Value.IntoChatDeepModel)
            ? "gemini-2.5-pro"
            : options.Value.IntoChatDeepModel.Trim();
        return role is ModelRole.Deep or ModelRole.Code ? deep : fast;
    }

    private IChatClient CreateIntoChatClient(string upstreamModel)
    {
        var http = intoChat?.Http ?? google.Http;
        var endpoint = options?.Value.IntoChatEndpoint
            ?? http.BaseAddress
            ?? new Uri("https://generativelanguage.googleapis.com/v1beta/openai/");
        var clientOptions = new OpenAIClientOptions
        {
            Endpoint = endpoint,
            Transport = new HttpClientPipelineTransport(http),
        };
        var sdkClient = new OpenAIClient(new ApiKeyCredential("egress-bound"), clientOptions);
        return BuildGuardedChatClient(sdkClient.GetChatClient(upstreamModel).AsIChatClient(), _resiliencePipeline, applyOllamaContextFloor: false);
    }

    private async Task<bool> HasSecretAsync(BrainId brain, string key, CancellationToken ct)
    {
        if (secretStatus is null)
        {
            return false;
        }

        try
        {
            return await secretStatus.IsConfiguredAsync(brain, key, ct);
        }
        catch (InvalidOperationException)
        {
            return false;
        }
    }

    private IChatClient CreateOpenAiCompatible(HttpClient http, string modelId)
    {
        var clientOptions = new OpenAIClientOptions
        {
            Endpoint = http.BaseAddress ?? new Uri("https://api.openai.com/v1/"),
            Transport = new HttpClientPipelineTransport(http),
        };
        var sdkClient = new OpenAIClient(new ApiKeyCredential("egress-bound"), clientOptions);
        return BuildGuardedChatClient(sdkClient.GetChatClient(modelId).AsIChatClient(), _resiliencePipeline, applyOllamaContextFloor: false);
    }
}

internal sealed class PollyResilienceChatClient(
    IChatClient innerClient,
    ResiliencePipeline resiliencePipeline) : DelegatingChatClient(innerClient)
{
    public override async Task<ChatResponse> GetResponseAsync(
        IEnumerable<ChatMessage> messages,
        ChatOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        var materialized = messages as IReadOnlyList<ChatMessage> ?? [.. messages];
        return await resiliencePipeline.ExecuteAsync(
            async ct => await base.GetResponseAsync(materialized, options, ct),
            cancellationToken);
    }

    public override async IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
        IEnumerable<ChatMessage> messages,
        ChatOptions? options = null,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        var materialized = messages as IReadOnlyList<ChatMessage> ?? [.. messages];
        var (enumerator, hasFirst, first) = await resiliencePipeline.ExecuteAsync(
            async ct =>
            {
                var e = base.GetStreamingResponseAsync(materialized, options, ct).GetAsyncEnumerator(ct);
                try
                {
                    if (await e.MoveNextAsync())
                    {
                        return (e, true, e.Current);
                    }

                    await e.DisposeAsync();
                    return ((IAsyncEnumerator<ChatResponseUpdate>?)null, false, (ChatResponseUpdate?)null);
                }
                catch
                {
                    await e.DisposeAsync();
                    throw;
                }
            },
            cancellationToken);

        if (!hasFirst || enumerator is null)
        {
            yield break;
        }

        try
        {
            if (first is not null)
            {
                yield return first;
            }

            while (await enumerator.MoveNextAsync())
            {
                yield return enumerator.Current;
            }
        }
        finally
        {
            await enumerator.DisposeAsync();
        }
    }
}

internal sealed class LazyLlamaCppChatClient(
    LocalLlamaCppRuntime runtime,
    HttpClient http,
    string? requestedAlias = null,
    bool preferSmallest = false) : IChatClient
{
    public async Task<ChatResponse> GetResponseAsync(
        IEnumerable<ChatMessage> messages,
        ChatOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        var (endpoint, alias) = await runtime.EnsureStartedAsync(requestedAlias, preferSmallest, cancellationToken);
        using var inner = CreateLocalOpenAiClient(endpoint, alias);
        return await inner.GetResponseAsync(messages, options, cancellationToken);
    }

    public async IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
        IEnumerable<ChatMessage> messages,
        ChatOptions? options = null,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        var (endpoint, alias) = await runtime.EnsureStartedAsync(requestedAlias, preferSmallest, cancellationToken);
        using var inner = CreateLocalOpenAiClient(endpoint, alias);
        await foreach (var update in inner.GetStreamingResponseAsync(messages, options, cancellationToken))
        {
            yield return update;
        }
    }

    public object? GetService(Type serviceType, object? serviceKey = null) => null;

    public void Dispose() { }

    private IChatClient CreateLocalOpenAiClient(Uri endpoint, string modelAlias)
    {
        var clientOptions = new OpenAIClientOptions
        {
            Endpoint = endpoint,
            Transport = new HttpClientPipelineTransport(http),
        };
        var sdkClient = new OpenAIClient(new ApiKeyCredential("local-llama"), clientOptions);
        return sdkClient.GetChatClient(modelAlias).AsIChatClient();
    }
}

internal sealed class OrderedFailoverChatClient(IReadOnlyList<(IChatClient Client, string ModelId)> candidates) : IChatClient
{
    public async Task<ChatResponse> GetResponseAsync(
        IEnumerable<ChatMessage> messages,
        ChatOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        Exception? lastError = null;
        var materialized = messages as IReadOnlyList<ChatMessage> ?? [.. messages];
        foreach (var (client, _) in candidates)
        {
            try
            {
                return await client.GetResponseAsync(materialized, options, cancellationToken);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                lastError = ex;
            }
        }

        throw lastError ?? new NoProviderConfiguredException();
    }

    public async IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
        IEnumerable<ChatMessage> messages,
        ChatOptions? options = null,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        Exception? lastError = null;
        var materialized = messages as IReadOnlyList<ChatMessage> ?? [.. messages];
        foreach (var (client, _) in candidates)
        {
            IAsyncEnumerator<ChatResponseUpdate>? enumerator = null;
            var yieldedAny = false;
            var failedBeforeFirst = false;
            try
            {
                enumerator = client.GetStreamingResponseAsync(materialized, options, cancellationToken).GetAsyncEnumerator(cancellationToken);
                while (true)
                {
                    bool moved;
                    try
                    {
                        moved = await enumerator.MoveNextAsync();
                    }
                    catch (Exception ex) when (ex is not OperationCanceledException && !yieldedAny)
                    {
                        lastError = ex;
                        failedBeforeFirst = true;
                        break;
                    }

                    if (!moved)
                    {
                        break;
                    }

                    yieldedAny = true;
                    yield return enumerator.Current;
                }
            }
            finally
            {
                if (enumerator is not null)
                {
                    await enumerator.DisposeAsync();
                }
            }

            if (!failedBeforeFirst)
            {
                yield break;
            }
        }

        throw lastError ?? new NoProviderConfiguredException();
    }

    public object? GetService(Type serviceType, object? serviceKey = null)
        => candidates.Count > 0 ? candidates[0].Client.GetService(serviceType, serviceKey) : null;

    public void Dispose()
    {
        foreach (var (client, _) in candidates)
        {
            client.Dispose();
        }
    }
}

internal sealed class AnthropicMessagesSseChatClient(HttpClient http, string modelId) : IChatClient
{
    public async Task<ChatResponse> GetResponseAsync(
        IEnumerable<ChatMessage> messages,
        ChatOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        var sb = new StringBuilder();
        await foreach (var update in GetStreamingResponseAsync(messages, options, cancellationToken))
        {
            if (!string.IsNullOrEmpty(update.Text))
            {
                sb.Append(update.Text);
            }
        }

        return new ChatResponse(new ChatMessage(ChatRole.Assistant, sb.ToString())) { ModelId = modelId };
    }

    public async IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
        IEnumerable<ChatMessage> messages,
        ChatOptions? options = null,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        var payload = BuildPayload(messages, options);
        using var req = new HttpRequestMessage(HttpMethod.Post, "v1/messages")
        {
            Content = new StringContent(payload, Encoding.UTF8, "application/json"),
        };
        req.Headers.TryAddWithoutValidation("anthropic-version", "2023-06-01");

        using var resp = await http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
        resp.EnsureSuccessStatusCode();

        await using var stream = await resp.Content.ReadAsStreamAsync(cancellationToken);
        using var reader = new StreamReader(stream, Encoding.UTF8);

        while (await reader.ReadLineAsync(cancellationToken) is { } line)
        {
            if (!line.StartsWith("data: ", StringComparison.Ordinal))
            {
                continue;
            }

            var json = line[6..].Trim();
            if (json.Length == 0 || json == "[DONE]")
            {
                continue;
            }

            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            if (!root.TryGetProperty("type", out var typeProp) || typeProp.GetString() != "content_block_delta")
            {
                continue;
            }

            if (!root.TryGetProperty("delta", out var delta) || !delta.TryGetProperty("type", out var deltaType))
            {
                continue;
            }

            var kind = deltaType.GetString();
            if (kind == "thinking_delta" && delta.TryGetProperty("thinking", out var thinking) && thinking.GetString() is { Length: > 0 } thought)
            {
                yield return new ChatResponseUpdate(ChatRole.Assistant, [new TextReasoningContent(thought)]) { ModelId = modelId };
            }
            else if (kind == "text_delta" && delta.TryGetProperty("text", out var text) && text.GetString() is { Length: > 0 } chunk)
            {
                yield return new ChatResponseUpdate(ChatRole.Assistant, chunk) { ModelId = modelId };
            }
        }
    }

    public object? GetService(Type serviceType, object? serviceKey = null) => null;

    public void Dispose() { }

    private string BuildPayload(IEnumerable<ChatMessage> messages, ChatOptions? options)
    {
        using var ms = new MemoryStream();
        using (var writer = new Utf8JsonWriter(ms))
        {
            writer.WriteStartObject();
            writer.WriteString("model", modelId);
            writer.WriteNumber("max_tokens", options?.MaxOutputTokens ?? 2048);
            writer.WriteBoolean("stream", true);

            var systemParts = new List<string>();
            writer.WriteStartArray("messages");
            foreach (var msg in messages)
            {
                if (msg.Role == ChatRole.System)
                {
                    if (!string.IsNullOrWhiteSpace(msg.Text))
                    {
                        systemParts.Add(msg.Text);
                    }

                    continue;
                }

                writer.WriteStartObject();
                writer.WriteString("role", msg.Role == ChatRole.Assistant ? "assistant" : "user");
                writer.WriteString("content", msg.Text ?? string.Empty);
                writer.WriteEndObject();
            }

            writer.WriteEndArray();
            if (systemParts.Count > 0)
            {
                writer.WriteString("system", string.Join("\n\n", systemParts));
            }

            writer.WriteEndObject();
        }

        return Encoding.UTF8.GetString(ms.ToArray());
    }
}
