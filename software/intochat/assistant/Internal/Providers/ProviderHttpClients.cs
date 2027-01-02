using IntoChat.Software.Assistant.Contracts;
using System.Collections.Concurrent;
using System.ClientModel;
using System.ClientModel.Primitives;
using System.Runtime.CompilerServices;
using Anthropic;
using Anthropic.Core;
using Anthropic.Exceptions;
using IntoChat.Sdk.AI;
using IntoChat.Sdk.AI.Models;
using IntoChat.Sdk.Secrets;
using IntoChat.Sdk.AI.Agents;
using IntoChat.Sdk.AI.Knowledge;
using IntoChat.Telemetry;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging;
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
    TimeProvider? clock = null,
    OpenAiCompatibleHttpClient? openAiCompatible = null,
    IEnumerable<IRuntimeClientFactory>? runtimeFactories = null,
    ILoggerFactory? loggerFactory = null,
    AntigravityCliDiscovery? antigravity = null) : IProviderChatClientFactory
{
    private readonly TimeProvider _clock = clock ?? TimeProvider.System;
    private readonly ILoggerFactory? _loggerFactory = loggerFactory;
    private readonly ConcurrentDictionary<string, ResiliencePipeline> _pipelinesByProvider = new(StringComparer.OrdinalIgnoreCase);
    private readonly IReadOnlyList<IRuntimeClientFactory> _runtimeFactories = runtimeFactories is not null ? [.. runtimeFactories] : [];

    internal ResiliencePipeline GetPipeline(string providerId)
        => _pipelinesByProvider.GetOrAdd(
            string.IsNullOrWhiteSpace(providerId) ? "default" : providerId.Trim(),
            _ => CreateDefaultResiliencePipeline(_clock));

    internal static bool IsTransientAnthropicException(AnthropicApiException ex)
        => (int)ex.StatusCode is 429 or 500 or 502 or 503 or 504 or 529;

    internal static ResiliencePipeline CreateDefaultResiliencePipeline(TimeProvider timeProvider)
    {
        var transientPredicate = new PredicateBuilder()
            .Handle<HttpRequestException>()
            .Handle<TimeoutRejectedException>()
            .Handle<ClientResultException>(static ex => ex.Status is 429 or 502 or 503 or 504)
            .Handle<AnthropicApiException>(IsTransientAnthropicException);

        return new ResiliencePipelineBuilder { TimeProvider = timeProvider }
            .AddRetry(new RetryStrategyOptions
            {
                MaxRetryAttempts = 2,
                Delay = TimeSpan.FromMilliseconds(200),
                BackoffType = DelayBackoffType.Exponential,
                UseJitter = true,
                ShouldHandle = transientPredicate,
            })
            .AddCircuitBreaker(new CircuitBreakerStrategyOptions
            {
                FailureRatio = 0.5,
                MinimumThroughput = 5,
                SamplingDuration = TimeSpan.FromSeconds(30),
                BreakDuration = TimeSpan.FromSeconds(15),
                ShouldHandle = transientPredicate,
            })
            .AddTimeout(TimeSpan.FromSeconds(120))
            .Build();
    }

    internal static IChatClient BuildGuardedChatClient(
        IChatClient rawClient,
        ResiliencePipeline? resiliencePipeline,
        bool applyOllamaContextFloor,
        int minContextTokens = 16_384,
        int maxContextTokens = 131_072,
        ILoggerFactory? loggerFactory = null)
    {
        var builder = rawClient.AsBuilder()
            .UseOpenTelemetry(
                sourceName: IntoChatTelemetry.ServiceName,
                configure: static o => o.EnableSensitiveData = false);

        if (loggerFactory is not null)
        {
            builder = builder.UseLogging(loggerFactory);
        }

        if (resiliencePipeline is not null)
        {
            builder = builder.Use(inner => new PollyResilienceChatClient(inner, resiliencePipeline));
        }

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
        var effectiveRole = role;
        if (explicitModel is { Value.Length: > 0 } explicitId
            && !string.Equals(explicitId.Value, "auto", StringComparison.OrdinalIgnoreCase)
            && !string.Equals(explicitId.Value, "intochat/auto", StringComparison.OrdinalIgnoreCase))
        {
            var mappedRole = explicitId.Value.Trim().ToLowerInvariant() switch
            {
                "intochat/spark" or "intochat/light" => (ModelRole?)ModelRole.Light,
                "intochat/medium" => ModelRole.Medium,
                "intochat/deep" or "intochat/hard" => ModelRole.Hard,
                "intochat/vision" => ModelRole.Vision,
                _ => null,
            };

            if (string.Equals(explicitId.Value.Trim(), "intochat/uncensored", StringComparison.OrdinalIgnoreCase))
            {
                var policy = options?.Value.GetEffectiveEnterprisePolicy();
                if (policy?.DisallowUncensoredModels == true)
                {
                    throw new InvalidOperationException("enterprise_policy_blocked: Uncensored models are disallowed by enterprise policy.");
                }

                return (CreatePrivateServerClient(ResolveIntoChatUncensoredUpstreamModel(), routerSnapshot), "intochat/uncensored");
            }

            if (mappedRole is { } mapped)
            {
                effectiveRole = mapped;
            }
            else
            {
                return BuildExplicit(explicitId.Value, routerSnapshot);
            }
        }

        // 1. Honor explicit or auto-resolved role binding from ModelRegistry when available
        var bound = routerSnapshot?.RoleBindings?.FirstOrDefault(b => b.Role == effectiveRole);
        if (bound is { IsReady: true, ResolvedModelId.Length: > 0 })
        {
            return BuildExplicit(bound.ResolvedModelId, routerSnapshot);
        }

        if (KnownModels.CommandLineId(bound?.ConfiguredModelId) is { } boundCommandLineModel)
        {
            return BuildExplicit(boundCommandLineModel, routerSnapshot);
        }

        var local = discovery is not null
            ? await discovery.DiscoverAsync(ct: ct).ConfigureAwait(false)
            : null;
        var candidates = new List<(IChatClient Client, string ModelId)>();
        var profile = RoutingProfiles.Parse(routerSnapshot?.RoutingProfile);

        if (profile == RoutingProfile.LocalOnly)
        {
            AddIntoChatSparkIfConfigured(candidates, routerSnapshot, effectiveRole);
            AddLocalCandidates(candidates, local, effectiveRole);
        }
        else if (profile == RoutingProfile.LocalFirst
            || (profile == RoutingProfile.Balanced && effectiveRole != ModelRole.Hard))
        {
            AddIntoChatSparkIfConfigured(candidates, routerSnapshot, effectiveRole);
            AddLocalCandidates(candidates, local, effectiveRole);
            await AddCloudCandidatesAsync(candidates, brain, effectiveRole, routerSnapshot, ct).ConfigureAwait(false);
        }
        else
        {
            AddIntoChatSparkIfConfigured(candidates, routerSnapshot, effectiveRole);
            await AddCloudCandidatesAsync(candidates, brain, effectiveRole, routerSnapshot, ct).ConfigureAwait(false);
            AddLocalCandidates(candidates, local, effectiveRole);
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

    private void AddIntoChatSparkIfConfigured(
        List<(IChatClient Client, string ModelId)> candidates,
        ProviderRouterSnapshotDto? routerSnapshot,
        ModelRole role)
    {
        if (!(options?.Value.PreferPrivateIntoChatServer ?? true))
        {
            return;
        }

        var endpoint = ResolveIntoChatEndpoint(routerSnapshot);
        if (!IsPrivateServer(endpoint))
        {
            return;
        }

        var upstreamModel = ResolveIntoChatUpstreamModel(role, endpoint);
        candidates.Add((CreateIntoChatClient(upstreamModel, routerSnapshot), upstreamModel));
    }

    private async Task AddCloudCandidatesAsync(
        List<(IChatClient Client, string ModelId)> candidates,
        BrainId brain,
        ModelRole role,
        ProviderRouterSnapshotDto? routerSnapshot,
        CancellationToken ct)
    {
        if (await HasIntoChatInferenceAsync(brain, routerSnapshot, ct).ConfigureAwait(false))
        {
            var endpoint = ResolveIntoChatEndpoint(routerSnapshot);
            var upstreamModel = ResolveIntoChatUpstreamModel(role, endpoint);
            if (!candidates.Any(c => string.Equals(c.ModelId, upstreamModel, StringComparison.OrdinalIgnoreCase)))
            {
                candidates.Add((CreateIntoChatClient(upstreamModel, routerSnapshot), upstreamModel));
            }
        }

        if (await HasSecretAsync(brain, "provider.openrouter.api_key", ct).ConfigureAwait(false))
        {
            var model = role switch
            {
                ModelRole.Light => "openrouter/auto",
                ModelRole.Hard => "anthropic/claude-opus-4.5",
                _ => "openrouter/auto",
            };
            candidates.Add((CreateOpenAiCompatible(openRouter.Http, model, "openrouter"), model));
        }

        if (await HasSecretAsync(brain, "provider.anthropic.api_key", ct).ConfigureAwait(false))
        {
            var model = role == ModelRole.Hard ? "claude-opus-4-6" : "claude-sonnet-4-6";
            candidates.Add((CreateAnthropicClient(model), model));
        }

        if (await HasSecretAsync(brain, "provider.openai.api_key", ct).ConfigureAwait(false))
        {
            var model = role == ModelRole.Light ? "gpt-4.1-mini" : "gpt-4.1";
            candidates.Add((CreateOpenAiClient(model, routerSnapshot), model));
        }

        if (await HasSecretAsync(brain, "provider.google.api_key", ct).ConfigureAwait(false))
        {
            var model = role == ModelRole.Hard ? "gemini-2.5-pro" : "gemini-2.5-flash";
            candidates.Add((CreateOpenAiCompatible(google.Http, model, "google"), model));
        }

        if (await HasSecretAsync(brain, "provider.host.api_key", ct).ConfigureAwait(false))
        {
            candidates.Add((CreateOpenAiCompatible(cloudPro.Http, "intochat/auto", "cloudpro"), "intochat/auto"));
        }
    }

    private void AddLocalCandidates(
        List<(IChatClient Client, string ModelId)> candidates,
        LocalDiscoverySnapshot? local,
        ModelRole role)
    {
        if (local is { Ollama.IsAvailable: true, Ollama.Models.Length: > 0 })
        {
            var chosen = role == ModelRole.Light ? local.Ollama.Models[^1] : local.Ollama.Models[0];
            var tag = chosen.ModelId.StartsWith("ollama/", StringComparison.OrdinalIgnoreCase)
                ? chosen.ModelId["ollama/".Length..]
                : chosen.ModelId;
            candidates.Add((CreateOllamaClient(local.OllamaUri, tag), $"ollama/{tag}"));
        }

        if (localLlama is { HasLocalAssets: true } && localLlamaHttp is not null)
        {
            var ggufs = localLlama.DiscoverModels();
            var chosen = ggufs.Count > 0
                ? (role == ModelRole.Light ? ggufs[^1].Alias : ggufs[0].Alias)
                : "local";
            candidates.Add((CreateLlamaCppClient(chosen, preferSmallest: role == ModelRole.Light), $"llamacpp/{chosen}"));
        }
    }

    private (IChatClient Client, string ModelId) BuildExplicit(string modelId, ProviderRouterSnapshotDto? routerSnapshot)
    {
        if (KnownModels.CommandLineId(modelId) is { } commandLineId)
        {
            return (CreateCommandLineClient(commandLineId), commandLineId);
        }

        if (modelId.StartsWith("gemini-cli", StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException("command_line_provider_unavailable: Gemini CLI models were removed. Pick another model.");
        }

        if (IsListedBy("openai", modelId, routerSnapshot))
        {
            ThrowIfUncensoredIsBlocked(modelId);
            return (CreateOpenAiClient(modelId, routerSnapshot), modelId);
        }

        var policy = options?.Value.GetEffectiveEnterprisePolicy();
        var endpoint = ResolveIntoChatEndpoint(routerSnapshot);

        if (string.Equals(modelId, "intochat/uncensored", StringComparison.OrdinalIgnoreCase))
        {
            if (policy?.DisallowUncensoredModels == true)
            {
                throw new InvalidOperationException("enterprise_policy_blocked: Uncensored models are disallowed by enterprise policy.");
            }

            return (CreatePrivateServerClient(ResolveIntoChatUncensoredUpstreamModel(), routerSnapshot), modelId);
        }

        if (string.Equals(modelId, "intochat/vision", StringComparison.OrdinalIgnoreCase))
        {
            return (CreatePrivateServerClient(ResolveIntoChatVisionUpstreamModel(), routerSnapshot), modelId);
        }

        if (modelId.StartsWith("intochat/", StringComparison.OrdinalIgnoreCase))
        {
            var role = string.Equals(modelId, "intochat/deep", StringComparison.OrdinalIgnoreCase)
                ? ModelRole.Hard
                : string.Equals(modelId, "intochat/spark", StringComparison.OrdinalIgnoreCase)
                    ? ModelRole.Light
                    : ModelRole.Medium;
            return (CreateIntoChatClient(ResolveIntoChatUpstreamModel(role, endpoint), routerSnapshot), modelId);
        }

        if (modelId.StartsWith("llamacpp/", StringComparison.OrdinalIgnoreCase)
            && localLlama is not null
            && localLlamaHttp is not null)
        {
            var alias = modelId["llamacpp/".Length..];
            return (CreateLlamaCppClient(alias, preferSmallest: false), modelId);
        }

        if (IsIntoChatClusterModel(modelId, routerSnapshot, endpoint))
        {
            ThrowIfUncensoredIsBlocked(modelId);
            return (CreatePrivateServerClient(modelId, routerSnapshot), modelId);
        }

        if (modelId.StartsWith("ollama/", StringComparison.OrdinalIgnoreCase))
        {
            var tag = modelId["ollama/".Length..];
            var uri = options?.Value.OllamaEndpoint ?? ollama.Http.BaseAddress ?? new Uri("http://localhost:11434/");
            return (CreateOllamaClient(uri, tag), modelId);
        }

        if (modelId.Contains('/', StringComparison.Ordinal))
        {
            return (CreateOpenAiCompatible(openRouter.Http, modelId, "openrouter"), modelId);
        }

        if (modelId.StartsWith("claude", StringComparison.OrdinalIgnoreCase))
        {
            return (CreateAnthropicClient(modelId), modelId);
        }

        if (modelId.StartsWith("gpt", StringComparison.OrdinalIgnoreCase)
            || modelId.StartsWith("o1", StringComparison.OrdinalIgnoreCase)
            || modelId.StartsWith("o3", StringComparison.OrdinalIgnoreCase)
            || modelId.StartsWith("o4", StringComparison.OrdinalIgnoreCase))
        {
            return (CreateOpenAiClient(modelId, routerSnapshot), modelId);
        }

        if (modelId.StartsWith("gemini", StringComparison.OrdinalIgnoreCase))
        {
            return (CreateOpenAiCompatible(google.Http, modelId, "google"), modelId);
        }

        return (CreateOpenAiCompatible(cloudPro.Http, modelId, "cloudpro"), modelId);
    }

    private void ThrowIfUncensoredIsBlocked(string modelId)
    {
        if (options?.Value.GetEffectiveEnterprisePolicy().DisallowUncensoredModels == true
            && modelId.Contains("uncensored", StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException($"enterprise_policy_blocked: Model '{modelId}' is disallowed by enterprise policy.");
        }
    }

    private Uri? ResolveIntoChatEndpoint(ProviderRouterSnapshotDto? routerSnapshot)
    {
        if (!string.IsNullOrWhiteSpace(routerSnapshot?.IntoChatEndpoint)
            && Uri.TryCreate(routerSnapshot.IntoChatEndpoint, UriKind.Absolute, out var parsed))
        {
            return parsed;
        }

        return options?.Value.IntoChatEndpoint;
    }

    private static bool IsIntoChatClusterModel(
        string modelId,
        ProviderRouterSnapshotDto? routerSnapshot,
        Uri? endpoint)
    {
        if (string.Equals(modelId, "deepseek-v4-flash", StringComparison.OrdinalIgnoreCase)
            || string.Equals(modelId, "muse-glimmer-1.5-uncensored", StringComparison.OrdinalIgnoreCase)
            || string.Equals(modelId, "muse-glimmer-1.5", StringComparison.OrdinalIgnoreCase)
            || string.Equals(modelId, "flux-schnell", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        return endpoint is not null && IsListedBy("intochat", modelId, routerSnapshot);
    }

    private static bool IsListedBy(string providerId, string modelId, ProviderRouterSnapshotDto? routerSnapshot)
        => routerSnapshot?.Providers?
            .FirstOrDefault(p => string.Equals(p.ProviderId, providerId, StringComparison.OrdinalIgnoreCase))
            ?.Models.Any(m => string.Equals(m.ModelId, modelId, StringComparison.OrdinalIgnoreCase)) == true;

    private async Task<bool> HasIntoChatInferenceAsync(
        BrainId brain,
        ProviderRouterSnapshotDto? routerSnapshot,
        CancellationToken ct)
    {
        if (ResolveIntoChatEndpoint(routerSnapshot) is not null)
        {
            return true;
        }

        return await HasSecretAsync(brain, "provider.intochat.api_key", ct)
            || await HasSecretAsync(brain, "provider.google.api_key", ct);
    }

    private string ResolveIntoChatUpstreamModel(ModelRole role, Uri? endpoint)
    {
        if (role == ModelRole.Vision)
        {
            return ResolveIntoChatVisionUpstreamModel();
        }

        if (IsPrivateServer(endpoint))
        {
            var medium = string.IsNullOrWhiteSpace(options?.Value.IntoChatMediumModel)
                ? "deepseek-v4-flash"
                : options.Value.IntoChatMediumModel.Trim();
            if (role == ModelRole.Light)
            {
                return medium;
            }

            if (role == ModelRole.Hard)
            {
                return string.IsNullOrWhiteSpace(options?.Value.IntoChatDeepModel)
                    || string.Equals(options.Value.IntoChatDeepModel, "gemini-2.5-pro", StringComparison.OrdinalIgnoreCase)
                    ? "deepseek-v4-flash"
                    : options.Value.IntoChatDeepModel.Trim();
            }

            return medium;
        }

        var fast = string.IsNullOrWhiteSpace(options?.Value.IntoChatFastModel)
            ? "gemini-2.5-flash"
            : options.Value.IntoChatFastModel.Trim();
        var deep = string.IsNullOrWhiteSpace(options?.Value.IntoChatDeepModel)
            ? "gemini-2.5-pro"
            : options.Value.IntoChatDeepModel.Trim();
        return role == ModelRole.Hard ? deep : fast;
    }

    private string ResolveIntoChatUncensoredUpstreamModel()
        => string.IsNullOrWhiteSpace(options?.Value.IntoChatUncensoredModel)
            ? "muse-glimmer-1.5-uncensored"
            : options.Value.IntoChatUncensoredModel.Trim();

    private string ResolveIntoChatVisionUpstreamModel()
        => string.IsNullOrWhiteSpace(options?.Value.IntoChatVisionModel)
            ? "muse-glimmer-1.5-uncensored"
            : options.Value.IntoChatVisionModel.Trim();

    private static bool IsPrivateServer(Uri? endpoint)
        => endpoint is not null
        && !string.Equals(endpoint.Host, "generativelanguage.googleapis.com", StringComparison.OrdinalIgnoreCase);

    /// <summary>For a model that only an IntoChat server has. Without one the turn is refused, not sent to Google.</summary>
    private IChatClient CreatePrivateServerClient(string upstreamModel, ProviderRouterSnapshotDto? routerSnapshot)
        => IsPrivateServer(ResolveIntoChatEndpoint(routerSnapshot))
            ? CreateIntoChatClient(upstreamModel, routerSnapshot)
            : throw new InvalidOperationException("intochat_server_not_connected: This model runs only on an IntoChat server, and none is connected. Pick another model.");

    private IChatClient CreateIntoChatClient(string upstreamModel, ProviderRouterSnapshotDto? routerSnapshot)
    {
        var http = intoChat?.Http ?? google.Http;
        var rawEndpoint = ResolveIntoChatEndpoint(routerSnapshot)
            ?? http.BaseAddress
            ?? new Uri("https://generativelanguage.googleapis.com/v1beta/openai/");
        var endpoint = string.Equals(rawEndpoint.Host, "generativelanguage.googleapis.com", StringComparison.OrdinalIgnoreCase)
            ? rawEndpoint
            : IntoChatClusterDiscovery.EnsureV1Base(rawEndpoint);
        var clientOptions = new OpenAIClientOptions
        {
            Endpoint = endpoint,
            Transport = new HttpClientPipelineTransport(http),
            RetryPolicy = new ClientRetryPolicy(maxRetries: 0),
        };
        var sdkClient = new OpenAIClient(new ApiKeyCredential("egress-bound"), clientOptions);
        return BuildGuardedChatClient(sdkClient.GetChatClient(upstreamModel).AsIChatClient(), GetPipeline("intochat"), applyOllamaContextFloor: false, loggerFactory: _loggerFactory);
    }

    private IChatClient CreateCommandLineClient(string modelId)
    {
        var provider = ProviderTable.CommandLineProviderOf(modelId)!;
        if (!CommandLineProviders.AreOn(options?.Value))
        {
            throw new InvalidOperationException($"command_line_providers_off: {provider.DisplayName} is switched off on this server. Pick another model.");
        }

        if (!CommandLineProviders.HasClient(provider.Id) || antigravity is null)
        {
            throw new InvalidOperationException($"command_line_provider_unavailable: IntoChat cannot use {provider.DisplayName} yet. Pick another model.");
        }

        return BuildGuardedChatClient(new AntigravityCliChatClient(modelId, antigravity), GetPipeline("antigravity"), applyOllamaContextFloor: false, loggerFactory: _loggerFactory);
    }

    private IChatClient CreateAnthropicClient(string modelId)
    {
        var sdkClient = new AnthropicClient(new ClientOptions
        {
            HttpClient = anthropic.Http,
            ApiKey = "egress-bound",
            MaxRetries = 0,
        });
        return BuildGuardedChatClient(sdkClient.AsIChatClient(modelId), GetPipeline("anthropic"), applyOllamaContextFloor: false, loggerFactory: _loggerFactory);
    }

    private IChatClient CreateOpenAiClient(string modelId, ProviderRouterSnapshotDto? routerSnapshot)
    {
        // The snapshot carries the address saved in Settings. What a custom server lists must also run there.
        var customEndpoint = Uri.TryCreate(routerSnapshot?.OpenAiEndpoint, UriKind.Absolute, out var saved)
            ? saved
            : options?.Value.OpenAiEndpoint;
        if (customEndpoint is not null
            && !string.Equals(customEndpoint.Host, "api.openai.com", StringComparison.OrdinalIgnoreCase)
            && openAiCompatible is not null)
        {
            var clientOptions = new OpenAIClientOptions
            {
                Endpoint = customEndpoint,
                Transport = new HttpClientPipelineTransport(openAiCompatible.Http),
                RetryPolicy = new ClientRetryPolicy(maxRetries: 0),
            };
            var sdkClient = new OpenAIClient(new ApiKeyCredential("egress-bound"), clientOptions);
            return BuildGuardedChatClient(sdkClient.GetChatClient(modelId).AsIChatClient(), GetPipeline("openai-compatible"), applyOllamaContextFloor: false, loggerFactory: _loggerFactory);
        }

        return CreateOpenAiCompatible(openAi.Http, modelId, "openai");
    }

    private IChatClient CreateOllamaClient(Uri endpoint, string tag)
    {
        var factory = _runtimeFactories.FirstOrDefault(static f => f.RuntimeId == IntoChat.Sdk.AI.Devices.RuntimeId.Ollama);
        if (factory is not null && options?.Value.OllamaEndpoint is null)
        {
            return factory.CreateChatClient(new ModelId($"ollama/{tag}"));
        }

        var ollamaClient = ollama.Http.BaseAddress is { } existing
            && Uri.Compare(existing, endpoint, UriComponents.SchemeAndServer, UriFormat.Unescaped, StringComparison.OrdinalIgnoreCase) == 0
            ? new OllamaApiClient(ollama.Http, tag)
            : new OllamaApiClient(endpoint, tag);
        return BuildGuardedChatClient(ollamaClient, GetPipeline("ollama"), applyOllamaContextFloor: true, loggerFactory: _loggerFactory);
    }

    private IChatClient CreateLlamaCppClient(string alias, bool preferSmallest)
    {
        if (!preferSmallest)
        {
            var factory = _runtimeFactories.FirstOrDefault(static f => f.RuntimeId == IntoChat.Sdk.AI.Devices.RuntimeId.LlamaCpp);
            if (factory is not null)
            {
                return factory.CreateChatClient(new ModelId($"llamacpp/{alias}"));
            }
        }

        return BuildGuardedChatClient(new LazyLlamaCppChatClient(localLlama!, localLlamaHttp!.Http, alias, preferSmallest), GetPipeline("llamacpp"), applyOllamaContextFloor: false, loggerFactory: _loggerFactory);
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

    private IChatClient CreateOpenAiCompatible(HttpClient http, string modelId, string providerId)
    {
        var clientOptions = new OpenAIClientOptions
        {
            Endpoint = http.BaseAddress ?? new Uri("https://api.openai.com/v1/"),
            Transport = new HttpClientPipelineTransport(http),
            RetryPolicy = new ClientRetryPolicy(maxRetries: 0),
        };
        var sdkClient = new OpenAIClient(new ApiKeyCredential("egress-bound"), clientOptions);
        return BuildGuardedChatClient(sdkClient.GetChatClient(modelId).AsIChatClient(), GetPipeline(providerId), applyOllamaContextFloor: false, loggerFactory: _loggerFactory);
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
                var e = base.GetStreamingResponseAsync(materialized, options, cancellationToken).GetAsyncEnumerator(cancellationToken);
                try
                {
                    if (await e.MoveNextAsync().AsTask().WaitAsync(ct))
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
            RetryPolicy = new ClientRetryPolicy(maxRetries: 0),
        };
        var sdkClient = new OpenAIClient(new ApiKeyCredential("local-llama"), clientOptions);
        return sdkClient.GetChatClient(modelAlias).AsIChatClient();
    }
}

internal sealed class OrderedFailoverChatClient(IReadOnlyList<(IChatClient Client, string ModelId)> candidates)
    : DelegatingChatClient(candidates is { Count: > 0 } ? candidates[0].Client : throw new NoProviderConfiguredException())
{
    public override async Task<ChatResponse> GetResponseAsync(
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

    public override async IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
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

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            foreach (var (client, _) in candidates)
            {
                client.Dispose();
            }
        }

        base.Dispose(disposing);
    }
}
