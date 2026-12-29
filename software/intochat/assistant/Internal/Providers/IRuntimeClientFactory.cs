using IntoChat.Sdk.AI;
using IntoChat.Sdk.AI.Devices;
using IntoChat.Software.Assistant.Contracts;
using IntoChat.Telemetry;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using OllamaSharp;
using Polly;

namespace IntoChat.Software.Assistant.Internal.Providers;

internal interface IRuntimeClientFactory
{
    RuntimeId RuntimeId { get; }

    int Priority { get; }

    ValueTask<RuntimeHealth> ProbeAsync(CancellationToken ct = default);

    bool Supports(ModelId modelId, ModelAbilities required);

    IChatClient CreateChatClient(ModelId modelId);
}

internal interface ITtsSynthesizer
{
    string ModelId { get; }

    IAsyncEnumerable<AudioChunk> StreamSynthesizeAsync(
        string text,
        TtsOptions? options = null,
        CancellationToken ct = default);
}

internal sealed class LlamaCppRuntimeClientFactory(
    LocalLlamaCppRuntime runtime,
    LocalLlamaCppHttpClient http,
    TimeProvider? clock = null) : IRuntimeClientFactory
{
    private readonly ResiliencePipeline _pipeline = SmartRoutingChatClientFactory.CreateDefaultResiliencePipeline(clock ?? TimeProvider.System);

    public RuntimeId RuntimeId => RuntimeId.LlamaCpp;

    public int Priority => 80;

    public ValueTask<RuntimeHealth> ProbeAsync(CancellationToken ct = default)
        => ValueTask.FromResult(runtime.HasLocalAssets
            ? RuntimeHealth.Ready("Local llama.cpp ready")
            : RuntimeHealth.Unavailable("No local GGUF or llama-server binary found."));

    public bool Supports(ModelId modelId, ModelAbilities required)
        => (required & (ModelAbilities.Hear | ModelAbilities.Speak | ModelAbilities.Embed)) == 0
            && (modelId.Value.StartsWith("llamacpp/", StringComparison.OrdinalIgnoreCase)
                || !modelId.Value.Contains('/', StringComparison.Ordinal));

    public IChatClient CreateChatClient(ModelId modelId)
    {
        var alias = modelId.Value.StartsWith("llamacpp/", StringComparison.OrdinalIgnoreCase)
            ? modelId.Value["llamacpp/".Length..]
            : modelId.Value;
        return SmartRoutingChatClientFactory.BuildGuardedChatClient(
            new LazyLlamaCppChatClient(runtime, http.Http, alias),
            _pipeline,
            applyOllamaContextFloor: false);
    }
}

internal sealed class OllamaRuntimeClientFactory(
    OllamaHttpClient ollamaHttp,
    ILocalInferenceDiscovery discovery,
    IOptions<AssistantOptions>? options = null,
    TimeProvider? clock = null) : IRuntimeClientFactory
{
    private readonly ResiliencePipeline _pipeline = SmartRoutingChatClientFactory.CreateDefaultResiliencePipeline(clock ?? TimeProvider.System);

    public RuntimeId RuntimeId => RuntimeId.Ollama;

    public int Priority => 50;

    public async ValueTask<RuntimeHealth> ProbeAsync(CancellationToken ct = default)
    {
        var snap = await discovery.DiscoverAsync(ct: ct).ConfigureAwait(false);
        return snap.Ollama.IsAvailable
            ? RuntimeHealth.Ready($"Ollama ready ({snap.Ollama.Models.Length} model(s))")
            : RuntimeHealth.Unavailable("Ollama daemon not reachable.");
    }

    public bool Supports(ModelId modelId, ModelAbilities required)
        => (required & (ModelAbilities.Hear | ModelAbilities.Speak)) == 0;

    public IChatClient CreateChatClient(ModelId modelId)
    {
        var tag = modelId.Value.StartsWith("ollama/", StringComparison.OrdinalIgnoreCase)
            ? modelId.Value["ollama/".Length..]
            : modelId.Value;
        var uri = options?.Value.OllamaEndpoint ?? ollamaHttp.Http.BaseAddress ?? new Uri("http://localhost:11434/");
        var ollamaClient = ollamaHttp.Http.BaseAddress is { } existing && Uri.Compare(existing, uri, UriComponents.SchemeAndServer, UriFormat.Unescaped, StringComparison.OrdinalIgnoreCase) == 0
            ? new OllamaApiClient(ollamaHttp.Http, tag)
            : new OllamaApiClient(uri, tag);
        return SmartRoutingChatClientFactory.BuildGuardedChatClient(
            ollamaClient,
            _pipeline,
            applyOllamaContextFloor: true);
    }
}

internal sealed class AcceleratorRuntimeClientFactoryAdapter(
    IRuntimeAccelerator accelerator,
    Func<ModelId, IChatClient> clientFactory,
    HardwareCapabilityProfile? hardware = null) : IRuntimeClientFactory
{
    private readonly HardwareCapabilityProfile _hardware = hardware ?? new HardwareCapabilityProfile(16L * 1024 * 1024 * 1024, 0, 128L * 1024 * 1024 * 1024, [Accelerator.Cpu]);

    public RuntimeId RuntimeId => accelerator.RuntimeId;

    public int Priority => accelerator.GetEffectivePriority(_hardware);

    public ValueTask<RuntimeHealth> ProbeAsync(CancellationToken ct = default)
        => accelerator.ProbeAsync(ct);

    public bool Supports(ModelId modelId, ModelAbilities required)
        => accelerator.Supports(modelId, required);

    public IChatClient CreateChatClient(ModelId modelId)
        => clientFactory(modelId);
}

internal sealed class AiModelRouter
{
    private readonly IRuntimeClientFactory[] _ordered;

    public AiModelRouter(
        IEnumerable<IRuntimeClientFactory> factories,
        IEnumerable<IRuntimeAccelerator>? accelerators = null,
        IEnumerable<Tuple<RuntimeId, Func<ModelId, IChatClient>>>? acceleratorClients = null,
        HardwareCapabilityProfile? hardware = null)
    {
        var merged = new List<IRuntimeClientFactory>(factories);
        if (accelerators is not null && acceleratorClients is not null)
        {
            var clientMap = acceleratorClients.ToDictionary(static t => t.Item1, static t => t.Item2);
            foreach (var accelerator in accelerators)
            {
                if (clientMap.TryGetValue(accelerator.RuntimeId, out var clientFactory))
                {
                    merged.Add(new AcceleratorRuntimeClientFactoryAdapter(accelerator, clientFactory, hardware));
                }
            }
        }

        _ordered = [.. merged.OrderByDescending(static f => f.Priority)];
    }

    public async Task<(IChatClient Client, RuntimeId RuntimeId)> SelectClientAsync(
        ModelRole role,
        ModelId modelId,
        ModelAbilities required,
        RoutingProfile profile = RoutingProfile.LocalFirst,
        CancellationToken ct = default)
    {
        RuntimeId? skipped = null;
        foreach (var factory in _ordered)
        {
            if (!factory.Supports(modelId, required))
            {
                continue;
            }

            var health = await factory.ProbeAsync(ct).ConfigureAwait(false);
            if (!health.IsHealthy)
            {
                skipped ??= factory.RuntimeId;
                continue;
            }

            if (skipped is { } from)
            {
                IntoChatTelemetry.AiEngineFallback.Add(
                    1,
                    new KeyValuePair<string, object?>("from", from.Value),
                    new KeyValuePair<string, object?>("to", factory.RuntimeId.Value));
            }

            IntoChatTelemetry.AiRouteResolved.Add(
                1,
                new KeyValuePair<string, object?>("role", role.ToString()),
                new KeyValuePair<string, object?>("runtime", factory.RuntimeId.Value),
                new KeyValuePair<string, object?>("profile", profile.ToString()));

            return (factory.CreateChatClient(modelId), factory.RuntimeId);
        }

        throw new NoProviderConfiguredException();
    }
}
