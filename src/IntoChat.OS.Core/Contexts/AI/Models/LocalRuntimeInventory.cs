using System.Collections.Immutable;
using DigitalBrain;
using DigitalBrain.Brains;
using IntoChat.OS.Host.Devices;
using IntoChat.OS.Modules.AI.Connections;
using IntoChat.OS.Modules.Devices;
using IntoChat.OS.Modules.Devices.Runtimes.LlamaCpp;
using IntoChat.OS.Modules.Devices.Runtimes.SherpaOnnx;
using IntoChat.OS.Modules.Devices.Voice;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace IntoChat.OS.Modules.AI.Models;

internal sealed record InstalledLocalModel(ILocalRuntime Runtime, RuntimeStatus Probe, ModelCard Card);

internal sealed record ProviderProbeState(bool AnyReachable, Uri? FirstEndpoint);

internal sealed record LocalRuntimeSnapshot(
    ImmutableArray<ModelCard> Cards,
    ImmutableDictionary<string, InstalledLocalModel> InstalledById,
    ImmutableDictionary<AiProvider, ProviderProbeState> ProviderProbes)
{
    internal static LocalRuntimeSnapshot Empty { get; } = new(
        [.. KnownModels.All],
        ImmutableDictionary<string, InstalledLocalModel>.Empty.WithComparers(StringComparer.OrdinalIgnoreCase),
        ImmutableDictionary<AiProvider, ProviderProbeState>.Empty);

    internal bool TryGetInstalled(string modelId, out InstalledLocalModel installed)
        => InstalledById.TryGetValue(modelId, out installed!);

    internal bool IsProviderReachable(AiProvider provider, out Uri? firstEndpoint)
    {
        if (ProviderProbes.TryGetValue(provider, out var state) && state.AnyReachable)
        {
            firstEndpoint = state.FirstEndpoint;
            return true;
        }

        firstEndpoint = null;
        return false;
    }

    internal bool AnyDeviceChatReachable()
        => ProviderProbes.Any(static entry => LocalRuntimeInventory.IsDeviceChatProvider(entry.Key) && entry.Value.AnyReachable);
}

/// <summary>
/// Probes registered <see cref="ILocalRuntime"/> instances and <see cref="IDeviceChatRoute"/> into
/// an immutable <see cref="LocalRuntimeSnapshot"/> and resolves local runtime ownership for models.
/// </summary>
internal sealed partial class LocalRuntimeInventory
{
    private readonly IServiceProvider? _services;
    private readonly IEnumerable<ILocalRuntime>? _localRuntimes;
    private readonly IDeviceChatRoute? _deviceRoute;
    private readonly ILogger _logger;

    internal static readonly AiProvider[] CloudChatProviders =
    [
        AiProvider.OpenAI,
        AiProvider.Anthropic,
        AiProvider.Google,
        AiProvider.XAI,
        AiProvider.OpenRouter,
        AiProvider.AzureFoundry,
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
        => provider is AiProvider.OpenAI or AiProvider.Anthropic or AiProvider.Google or AiProvider.XAI or AiProvider.OpenRouter or AiProvider.AzureFoundry;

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
        IntoChat.OS.Host.Configuration.IntoChatOSNames.CanonicalTopology(
            _services?.GetService<IConfiguration>()?[IntoChat.OS.Host.Configuration.IntoChatOSNames.TopologyKey]),
        IntoChat.OS.Host.Configuration.IntoChatOSNames.TopologyCloud,
        StringComparison.Ordinal);

    internal Task<LocalRuntimeSnapshot> ProbeAsync(CancellationToken ct)
        => ProbeAsync(brain: null, ct);

    internal async Task<LocalRuntimeSnapshot> ProbeAsync(BrainId? brain, CancellationToken ct)
    {
        var runtimes = ActiveRuntimes();
        var omitUnbackedDeviceCatalog = IsCloudOnlyTopology && runtimes.Length == 0;
        var cards = new List<ModelCard>(KnownModels.All.Count + 8);
        var indexById = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        foreach (var card in KnownModels.All)
        {
            if (omitUnbackedDeviceCatalog && card.Where == Where.Device)
            {
                continue;
            }
            indexById[card.Id.Value] = cards.Count;
            cards.Add(card);
        }

        var installedById = ImmutableDictionary.CreateBuilder<string, InstalledLocalModel>(StringComparer.OrdinalIgnoreCase);
        var providerProbes = ImmutableDictionary.CreateBuilder<AiProvider, ProviderProbeState>();

        foreach (var (runtime, probe, installed) in await LocalRuntimeSurvey.ReadAsync(ActiveRuntimes(), ct, _logger).ConfigureAwait(false))
        {
            var runtimeProvider = ProviderOf(runtime.Id);

            providerProbes[runtimeProvider] = providerProbes.TryGetValue(runtimeProvider, out var existingProbe)
                ? new ProviderProbeState(
                    existingProbe.AnyReachable || probe.Reachable,
                    existingProbe.FirstEndpoint ?? probe.Endpoint)
                : new ProviderProbeState(probe.Reachable, probe.Endpoint);

            if (!probe.Reachable)
            {
                continue;
            }

            foreach (var localCard in installed)
            {
                var canonical = KnownModels.Find(localCard.Id.Value);
                var lookupId = canonical?.Id.Value ?? localCard.Id.Value;

                ModelCard effectiveCard;
                if (indexById.TryGetValue(lookupId, out var existingIndex))
                {
                    effectiveCard = localCard.Bytes is { } bytes && cards[existingIndex].Bytes != bytes
                        ? cards[existingIndex] with { Bytes = bytes }
                        : cards[existingIndex];
                    cards[existingIndex] = effectiveCard;
                }
                else
                {
                    effectiveCard = localCard;
                    indexById[localCard.Id.Value] = cards.Count;
                    cards.Add(effectiveCard);
                }

                var installedEntry = new InstalledLocalModel(runtime, probe, effectiveCard);
                installedById.TryAdd(lookupId, installedEntry);
                installedById.TryAdd(localCard.Id.Value, installedEntry);
            }
        }

        if (brain is { } owner && InferenceNodes is { } nodes)
        {
            foreach (var nodeCard in await nodes.ListModelCardsAsync(owner, ct).ConfigureAwait(false))
            {
                if (!indexById.ContainsKey(nodeCard.Id.Value))
                {
                    indexById[nodeCard.Id.Value] = cards.Count;
                    cards.Add(nodeCard);
                }
            }
        }

        return new LocalRuntimeSnapshot([.. cards], installedById.ToImmutable(), providerProbes.ToImmutable());
    }

    internal async Task<ModelCard[]> ListWithDeviceRoutesAsync(
        LocalRuntimeSnapshot snapshot,
        BrainId? brain,
        Abilities need,
        CancellationToken ct)
    {
        var cards = new List<ModelCard>(snapshot.Cards.Length + 4);
        cards.AddRange(snapshot.Cards);
        var seen = new HashSet<string>(snapshot.Cards.Select(static c => c.Id.Value), StringComparer.OrdinalIgnoreCase);

        if (brain is { } owner)
        {
            foreach (var deviceCard in await SafeRouteModelsAsync(owner, ct).ConfigureAwait(false))
            {
                if (seen.Add(deviceCard.Id.Value))
                {
                    cards.Add(deviceCard);
                }
            }
        }

        return need == Abilities.None
            ? [.. cards]
            : [.. cards.Where(card => (card.Can & need) == need)];
    }

    internal async Task<ModelCard[]> SafeRouteModelsAsync(BrainId owner, CancellationToken ct)
    {
        if (DeviceRoute is not { } route)
        {
            return [];
        }

        try
        {
            return await route.Models(owner, ct).ConfigureAwait(false);
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            LogRouteModelsFailed(_logger, error, owner.Value);
            return [];
        }
    }

    internal async Task<ILocalRuntime?> FindRuntimeForModelAsync(AiProvider provider, string modelId, CancellationToken ct)
    {
        var matching = ActiveRuntimes().Where(r => ProviderOf(r.Id) == provider).ToArray();
        if (matching.Length == 0)
        {
            return null;
        }

        if (matching.Length == 1)
        {
            return matching[0];
        }

        foreach (var candidate in matching)
        {
            var installed = await LocalRuntimeSurvey.InstalledAsync(candidate, ct, _logger).ConfigureAwait(false);
            if (installed.Any(c => string.Equals(c.Id.Value, modelId, StringComparison.OrdinalIgnoreCase)))
            {
                return candidate;
            }
        }

        return matching[0];
    }

    internal async Task<ILocalRuntime?> FindInstalledRuntimeAsync(ModelId id, CancellationToken ct)
    {
        foreach (var runtime in ActiveRuntimes())
        {
            foreach (var installed in await LocalRuntimeSurvey.InstalledAsync(runtime, ct, _logger).ConfigureAwait(false))
            {
                if (string.Equals(installed.Id.Value, id.Value, StringComparison.OrdinalIgnoreCase)
                    || KnownModels.Find(installed.Id.Value)?.Id == id)
                {
                    return runtime;
                }
            }
        }

        return null;
    }

    internal async Task<(IChatClient? Client, string? UnavailableReason)> TryCreateDeviceRouteClientAsync(
        string? brainId,
        ResolvedModel resolved,
        CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(resolved);
        if (!DeviceModelRef.TryParse(resolved.Model, out var deviceRef))
        {
            return (null, "invalid-device-id");
        }

        if (string.IsNullOrWhiteSpace(brainId) || !BrainScope.IsValidId(brainId))
        {
            return (null, "no-brain");
        }

        if (DeviceRoute is not { } route)
        {
            return (null, "no-route");
        }

        var client = await route.Chat(new BrainId(brainId), deviceRef, ct).ConfigureAwait(false);
        return client is not null ? (client, null) : (null, "offline");
    }

    internal async Task<LocalModelReadinessSnapshot> EvaluateReadinessAsync(
        Hardware? hardware = null,
        IVoiceActivityDetector? vad = null,
        string? sherpaModelDirectory = null,
        int contextWindowTokens = 16_384,
        BrainId? brain = null,
        CancellationToken ct = default)
    {
        var snapshot = await ProbeAsync(brain, ct).ConfigureAwait(false);
        var resolvedHardware = hardware ?? _services?.GetService<IHardwareProbe>()?.Read() ?? new Hardware(0, 0, []);
        var resolvedContextTokens = _services?.GetService<IOptionsMonitor<DevicesOptions>>()?.CurrentValue.LlamaCpp.ContextWindowTokens
            ?? contextWindowTokens;
        var vramFit = LlamaCppRuntime.ComputeVramFitReport(resolvedHardware, resolvedContextTokens);

        var installedCards = snapshot.InstalledById.Values
            .Select(static entry => entry.Card)
            .DistinctBy(static card => card.Id.Value, StringComparer.OrdinalIgnoreCase)
            .ToArray();

        var activeChat = PickPreferredModel(
            installedCards,
            Abilities.Text,
            [
                vramFit.RecommendedChatModelId,
                KnownModels.Qwen25Coder14BUncensored.Id.Value,
                KnownModels.Qwen25Coder14B.Id.Value,
                KnownModels.Qwen35.Id.Value,
                KnownModels.Gemma412B.Id.Value,
            ]);
        var activeCompass = PickPreferredModel(
            installedCards,
            Abilities.Embed,
            [KnownModels.EmbeddingGemma.Id.Value]);
        var activeHear = PickPreferredModel(
            installedCards,
            Abilities.Hear,
            [
                KnownModels.WhisperLargeV3Turbo.Id.Value,
                KnownModels.WhisperSmall.Id.Value,
                KnownModels.WhisperTiny.Id.Value,
            ]);
        var activeSpeak = PickPreferredModel(
            installedCards,
            Abilities.Speak,
            [
                KnownModels.Kokoro82M.Id.Value,
                KnownModels.Supertonic3.Id.Value,
            ]);

        var resolvedVad = vad ?? _services?.GetService<IVoiceActivityDetector>();
        var resolvedSherpaDir = sherpaModelDirectory
            ?? _services?.GetService<IOptionsMonitor<DevicesOptions>>()?.CurrentValue.SherpaOnnx.ModelDirectory;
        var (_, dirSpeakReady, dirVadReady) = KokoroSpeechClient.IsVoicePipelineReady(resolvedSherpaDir, out var speakFilesPresent, out var vadFilePresent)
            ? (true, speakFilesPresent, vadFilePresent)
            : (false, speakFilesPresent, vadFilePresent);

        var chatReady = !string.IsNullOrEmpty(activeChat);
        var compassReady = !string.IsNullOrEmpty(activeCompass);
        var hearReady = !string.IsNullOrEmpty(activeHear);
        var speakReady = !string.IsNullOrEmpty(activeSpeak) || dirSpeakReady;
        var vadReady = resolvedVad?.Ready == true || dirVadReady;

        if (speakReady && string.IsNullOrEmpty(activeSpeak))
        {
            activeSpeak = KnownModels.Kokoro82M.Id.Value;
        }

        var missing = new List<string>(5);
        if (!chatReady)
        {
            missing.Add($"chat: missing local LLM (recommended: {vramFit.RecommendedChatModelId})");
        }
        if (!compassReady)
        {
            missing.Add($"compass: missing local embedding model ({KnownModels.EmbeddingGemma.Id.Value})");
        }
        if (!hearReady)
        {
            missing.Add($"hear: missing local speech-to-text model ({KnownModels.WhisperLargeV3Turbo.Id.Value} / {KnownModels.WhisperSmall.Id.Value})");
        }
        if (!speakReady)
        {
            missing.Add($"speak: missing local text-to-speech model ({KnownModels.Kokoro82M.Id.Value})");
        }
        if (!vadReady)
        {
            missing.Add($"vad: missing Silero VAD ({SherpaModels.VadFileName})");
        }

        return new LocalModelReadinessSnapshot(
            ChatReady: chatReady,
            CompassReady: compassReady,
            HearReady: hearReady,
            SpeakReady: speakReady,
            VadReady: vadReady,
            ActiveChatModelId: activeChat,
            ActiveCompassModelId: activeCompass,
            ActiveHearModelId: activeHear,
            ActiveSpeakModelId: activeSpeak,
            VramFitReport: vramFit,
            MissingOrUnhealthy: [.. missing]);
    }

    private static string PickPreferredModel(
        ModelCard[] installedCards,
        Abilities requiredAbility,
        string[] preferredIds)
    {
        var candidates = installedCards
            .Where(card => (card.Can & requiredAbility) == requiredAbility)
            .ToArray();
        if (candidates.Length == 0)
        {
            return string.Empty;
        }

        foreach (var preferred in preferredIds)
        {
            if (string.IsNullOrWhiteSpace(preferred))
            {
                continue;
            }

            var match = candidates.FirstOrDefault(c => string.Equals(c.Id.Value, preferred, StringComparison.OrdinalIgnoreCase));
            if (match is not null)
            {
                return match.Id.Value;
            }
        }

        return candidates[0].Id.Value;
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Swallowed failure: listing routed device models for brain '{BrainId}'")]
    private static partial void LogRouteModelsFailed(ILogger logger, Exception error, string brainId);
}
