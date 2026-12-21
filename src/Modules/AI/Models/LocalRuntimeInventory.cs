using System.Collections.Immutable;
using DigitalBrain;
using DigitalBrain.Brains;
using IntoChat.OS.Host.Configuration;
using IntoChat.OS.Modules.AI.Connections;
using IntoChat.OS.Modules.Devices;
using IntoChat.OS.Modules.Devices.Runtimes;
using IntoChat.OS.Modules.Devices.Voice;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace IntoChat.OS.Modules.AI.Models;

internal sealed partial class LocalRuntimeInventory
{
    private static readonly TimeSpan ProbeCacheTtl = TimeSpan.FromSeconds(5);
    private readonly IServiceProvider? _services;
    private readonly IEnumerable<ILocalRuntime>? _localRuntimes;
    private readonly IDeviceChatRoute? _deviceRoute;
    private readonly ILogger _logger;
    private readonly System.Collections.Concurrent.ConcurrentDictionary<string, (long ExpiresTicks, Task<LocalRuntimeSnapshot> ProbeTask)> _probeCache = new(StringComparer.Ordinal);

    internal static readonly AiProvider[] CloudChatProviders =
    [
        AiProvider.OpenAI,
        AiProvider.Anthropic,
        AiProvider.Google,
        AiProvider.XAI,
        AiProvider.OpenRouter,
        AiProvider.AzureFoundry,
        AiProvider.Antigravity,
        AiProvider.ClaudeCli,
        AiProvider.CodexCli,
    ];

    internal LocalRuntimeInventory(
        IServiceProvider services,
        IEnumerable<ILocalRuntime>? localRuntimes = null,
        ILogger<LocalRuntimeInventory>? logger = null)
    {
        ArgumentNullException.ThrowIfNull(services);
        _services = services;
        _localRuntimes = localRuntimes;
        _logger = (ILogger?)logger ?? NullLogger<LocalRuntimeInventory>.Instance;
    }

    internal LocalRuntimeInventory(
        IEnumerable<ILocalRuntime> localRuntimes,
        IDeviceChatRoute? deviceRoute = null,
        ILogger<LocalRuntimeInventory>? logger = null)
    {
        ArgumentNullException.ThrowIfNull(localRuntimes);
        _localRuntimes = localRuntimes;
        _deviceRoute = deviceRoute;
        _logger = (ILogger?)logger ?? NullLogger<LocalRuntimeInventory>.Instance;
    }

    internal static bool IsCloudChatProvider(AiProvider provider)
        => provider is AiProvider.OpenAI or AiProvider.Anthropic or AiProvider.Google or AiProvider.XAI or AiProvider.OpenRouter or AiProvider.AzureFoundry or AiProvider.Antigravity or AiProvider.ClaudeCli or AiProvider.CodexCli;

    internal static bool IsDeviceProvider(AiProvider provider)
        => provider is AiProvider.Ollama or AiProvider.FoundryLocal or AiProvider.OpenAICompatible or AiProvider.SherpaOnnx or AiProvider.LlamaCpp;

    internal static bool IsDeviceChatProvider(AiProvider provider)
        => provider is AiProvider.Ollama or AiProvider.FoundryLocal or AiProvider.OpenAICompatible or AiProvider.LlamaCpp;

    internal static AiProvider ProviderOf(RuntimeId id)
        => id == RuntimeId.Ollama ? AiProvider.Ollama
            : id == RuntimeId.FoundryLocal ? AiProvider.FoundryLocal
            : id == RuntimeId.LlamaCpp ? AiProvider.LlamaCpp
            : string.Equals(id.Value, "sherpa-onnx", StringComparison.OrdinalIgnoreCase) ? AiProvider.SherpaOnnx
            : AiProvider.OpenAICompatible;

    private IDeviceChatRoute? DeviceRoute => _deviceRoute ?? _services?.GetService<IDeviceChatRoute>();
    private InferenceConnectionClients? InferenceNodes => _services?.GetService<InferenceConnectionClients>();

    internal ILocalRuntime[] ActiveRuntimes()
        => LocalRuntimeSurvey.Order(_localRuntimes ?? _services?.GetServices<ILocalRuntime>());

    private bool IsCloudOnlyTopology => string.Equals(
        IntoChatOSNames.CanonicalTopology(_services?.GetService<IConfiguration>()?[IntoChatOSNames.TopologyKey]),
        IntoChatOSNames.TopologyCloud,
        StringComparison.Ordinal);

    internal Task<LocalRuntimeSnapshot> ProbeAsync(CancellationToken ct) => ProbeAsync(brain: null, ct);

    internal Task<LocalRuntimeSnapshot> ProbeAsync(BrainId? brain, CancellationToken ct)
    {
        if (_localRuntimes is not null) { return ProbeCoreAsync(brain, ct); }
        var cacheKey = brain?.Value ?? "__system__";
        var nowTicks = (_services?.GetService<TimeProvider>() ?? TimeProvider.System).GetUtcNow().UtcTicks;
        if (_probeCache.TryGetValue(cacheKey, out var cached) && cached.ExpiresTicks > nowTicks && !cached.ProbeTask.IsFaulted && !cached.ProbeTask.IsCanceled)
        {
            return cached.ProbeTask.WaitAsync(ct);
        }

        var task = ProbeCoreAsync(brain, CancellationToken.None);
        _probeCache[cacheKey] = (nowTicks + ProbeCacheTtl.Ticks, task);
        return task.WaitAsync(ct);
    }

    private async Task<LocalRuntimeSnapshot> ProbeCoreAsync(BrainId? brain, CancellationToken ct)
    {
        var runtimes = ActiveRuntimes();
        var (cards, indexById) = SeedCatalogCards(IsCloudOnlyTopology && runtimes.Length == 0);
        var installedById = ImmutableDictionary.CreateBuilder<string, InstalledLocalModel>(StringComparer.OrdinalIgnoreCase);
        var providerProbes = ImmutableDictionary.CreateBuilder<AiProvider, ProviderProbeState>();

        foreach (var (runtime, probe, installed) in await LocalRuntimeSurvey.ReadAsync(runtimes, ct, _logger).ConfigureAwait(false))
        {
            RecordRuntimeSurveyEntry(runtime, probe, installed, cards, indexById, installedById, providerProbes);
        }

        if (brain is { } owner && InferenceNodes is { } nodes)
        {
            await AppendInferenceNodeCardsAsync(nodes, owner, cards, indexById, ct).ConfigureAwait(false);
        }

        return new LocalRuntimeSnapshot([.. cards], installedById.ToImmutable(), providerProbes.ToImmutable());
    }

    internal async Task<ModelCard[]> ListWithDeviceRoutesAsync(LocalRuntimeSnapshot snapshot, BrainId? brain, Abilities need, CancellationToken ct)
    {
        var cards = new List<ModelCard>(snapshot.Cards.Length + 4);
        cards.AddRange(snapshot.Cards);
        var seen = new HashSet<string>(snapshot.Cards.Select(static c => c.Id.Value), StringComparer.OrdinalIgnoreCase);

        if (brain is { } owner)
        {
            foreach (var deviceCard in await SafeRouteModelsAsync(owner, ct).ConfigureAwait(false))
            {
                if (seen.Add(deviceCard.Id.Value)) { cards.Add(deviceCard); }
            }
        }

        return need == Abilities.None ? [.. cards] : [.. cards.Where(card => (card.Can & need) == need)];
    }

    internal async Task<ModelCard[]> SafeRouteModelsAsync(BrainId owner, CancellationToken ct)
    {
        if (DeviceRoute is not { } route) { return []; }
        try { return await route.Models(owner, ct).ConfigureAwait(false); }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            LogRouteModelsFailed(_logger, error, owner.Value);
            return [];
        }
    }

    internal async Task<ILocalRuntime?> FindRuntimeForModelAsync(AiProvider provider, string modelId, CancellationToken ct)
    {
        var matching = ActiveRuntimes().Where(r => ProviderOf(r.Id) == provider).ToArray();
        if (matching.Length <= 1) { return matching.FirstOrDefault(); }

        foreach (var candidate in matching)
        {
            var installed = await LocalRuntimeSurvey.InstalledAsync(candidate, ct, _logger).ConfigureAwait(false);
            if (installed.Any(c => string.Equals(c.Id.Value, modelId, StringComparison.OrdinalIgnoreCase))) { return candidate; }
        }

        return matching[0];
    }

    internal async Task<ILocalRuntime?> FindInstalledRuntimeAsync(ModelId id, CancellationToken ct)
    {
        foreach (var runtime in ActiveRuntimes())
        {
            foreach (var installed in await LocalRuntimeSurvey.InstalledAsync(runtime, ct, _logger).ConfigureAwait(false))
            {
                if (string.Equals(installed.Id.Value, id.Value, StringComparison.OrdinalIgnoreCase) || KnownModels.Find(installed.Id.Value)?.Id == id)
                {
                    return runtime;
                }
            }
        }

        return null;
    }

    internal async Task<(IChatClient? Client, string? UnavailableReason)> TryCreateDeviceRouteClientAsync(string? brainId, ResolvedModel resolved, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(resolved);
        if (!DeviceModelRef.TryParse(resolved.Model, out var deviceRef)) { return (null, "invalid-device-id"); }
        if (string.IsNullOrWhiteSpace(brainId) || !BrainScope.IsValidId(brainId)) { return (null, "no-brain"); }
        if (DeviceRoute is not { } route) { return (null, "no-route"); }

        var client = await route.Chat(new BrainId(brainId), deviceRef, ct).ConfigureAwait(false);
        return client is not null ? (client, null) : (null, "offline");
    }

    internal Task<LocalModelReadinessSnapshot> EvaluateReadinessAsync(Hardware? hardware = null, IVoiceActivityDetector? vad = null, string? sherpaModelDirectory = null, int contextWindowTokens = 16_384, BrainId? brain = null, CancellationToken ct = default)
        => LocalRuntimeReadinessEvaluator.EvaluateAsync(this, _services, hardware, vad, sherpaModelDirectory, contextWindowTokens, brain, ct);

    private static (List<ModelCard> Cards, Dictionary<string, int> IndexById) SeedCatalogCards(bool omitUnbackedDeviceCatalog)
    {
        var cards = new List<ModelCard>(KnownModels.All.Count + 8);
        var indexById = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        foreach (var card in KnownModels.All.Where(c => !omitUnbackedDeviceCatalog || c.Where != Where.Device))
        {
            indexById[card.Id.Value] = cards.Count;
            cards.Add(card);
        }

        return (cards, indexById);
    }

    private static void RecordRuntimeSurveyEntry(ILocalRuntime runtime, RuntimeStatus probe, IReadOnlyList<ModelCard> installed, List<ModelCard> cards, Dictionary<string, int> indexById, ImmutableDictionary<string, InstalledLocalModel>.Builder installedById, ImmutableDictionary<AiProvider, ProviderProbeState>.Builder providerProbes)
    {
        var runtimeProvider = ProviderOf(runtime.Id);
        providerProbes[runtimeProvider] = providerProbes.TryGetValue(runtimeProvider, out var existing)
            ? new ProviderProbeState(existing.AnyReachable || probe.Reachable, existing.FirstEndpoint ?? probe.Endpoint)
            : new ProviderProbeState(probe.Reachable, probe.Endpoint);
        if (!probe.Reachable) { return; }

        foreach (var localCard in installed)
        {
            var lookupId = KnownModels.Find(localCard.Id.Value)?.Id.Value ?? localCard.Id.Value;
            ModelCard effectiveCard;
            if (indexById.TryGetValue(lookupId, out var existingIndex))
            {
                effectiveCard = localCard.Bytes is { } bytes && cards[existingIndex].Bytes != bytes ? cards[existingIndex] with { Bytes = bytes } : cards[existingIndex];
                cards[existingIndex] = effectiveCard;
            }
            else { effectiveCard = localCard; indexById[localCard.Id.Value] = cards.Count; cards.Add(effectiveCard); }

            var entry = new InstalledLocalModel(runtime, probe, effectiveCard);
            installedById.TryAdd(lookupId, entry);
            installedById.TryAdd(localCard.Id.Value, entry);
        }
    }

    private static async Task AppendInferenceNodeCardsAsync(
        InferenceConnectionClients nodes, BrainId owner, List<ModelCard> cards, Dictionary<string, int> indexById, CancellationToken ct)
    {
        foreach (var nodeCard in await nodes.ListModelCardsAsync(owner, ct).ConfigureAwait(false))
        {
            if (!indexById.ContainsKey(nodeCard.Id.Value)) { indexById[nodeCard.Id.Value] = cards.Count; cards.Add(nodeCard); }
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Swallowed failure: listing routed device models for brain '{BrainId}'")]
    private static partial void LogRouteModelsFailed(ILogger logger, Exception error, string brainId);
}
