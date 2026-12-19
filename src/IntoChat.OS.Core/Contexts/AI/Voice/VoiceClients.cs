using System.Collections.Concurrent;
using DigitalBrain;
using DigitalBrain.Brains;
using DigitalBrain.Neurons;
using IntoChat.OS.Host.Brains;
using IntoChat.OS.Host.Configuration;
using IntoChat.OS.Host.Primitives;
using IntoChat.OS.Modules.AI.Calls.Domain;
using IntoChat.OS.Modules.AI.Conversations;
using IntoChat.OS.Modules.AI.Models;
using IntoChat.OS.Modules.AI.Models.AzureFoundry;
using IntoChat.OS.Modules.Devices;
using IntoChat.OS.Modules.Devices.Voice;
using IntoChat.OS.Modules.Flutter.Conversations;
using IntoChat.OS.Runtime;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace IntoChat.OS.Modules.AI.Voice;

internal readonly record struct ProbeResult(bool Ok, string? Error);

/// <summary>
/// Probe-backed, ordered, cached voice capability resolver.
/// Never assumes an endpoint means a deployment exists: probes Speech-to-Text candidates with a 1s silent PCM16 WAV,
/// falls back across ordered candidates (<c>Person Override -&gt; Deployment Role -&gt; Active ModelPreset -&gt; Ready Catalog Cards</c>),
/// and caches positive verdicts for 10 min and negative verdicts (e.g. HTTP 404 DeploymentNotFound) for 60 s.
/// </summary>
internal sealed partial class VoiceClients : IVoiceClients
{
    internal const string TelemetrySource = "IntoChat.OS.Modules.AI.voice";
    private static readonly TimeSpan PositiveCacheTtl = TimeSpan.FromMinutes(10);
    private static readonly TimeSpan NegativeCacheTtl = TimeSpan.FromSeconds(60);
    private static readonly TimeSpan ProbeTimeout = TimeSpan.FromSeconds(8);

    private readonly INeuronProxies _neurons;
    private readonly IConfiguration _configuration;
    private readonly IVoiceActivityDetector? _vad;
    private readonly Func<string, ConversationId, Func<TalkTool, CancellationToken, Task>?, CancellationToken, Task<IChatClient?>> _chatFactory;
    private readonly ILoggerFactory _loggerFactory;
    private readonly ILogger _logger;
    private readonly LocalRuntimeInventory _inventory;
    private readonly ProviderClientBuilder _clientBuilder;
    private readonly TimeProvider _clock;
    private readonly Func<string, ModelCard, ISpeechToTextClient, CancellationToken, Task<ProbeResult>>? _hearProbe;
    private readonly ConcurrentDictionary<(string Brain, ModelRole Role, string ModelId), CachedVerdict> _verdicts = new();

    public VoiceClients(
        INeuronProxies neurons,
        IEnumerable<ILocalRuntime> runtimes,
        IAiCredentials credentials,
        IConfiguration configuration,
        IServiceProvider services,
        ProviderPublicEndpoints? publicEndpoints = null,
        IVoiceActivityDetector? vad = null,
        ILoggerFactory? loggerFactory = null,
        TimeProvider? clock = null)
        : this(neurons, runtimes, credentials, configuration, vad, publicEndpoints, DefaultChatFactory(neurons, services, loggerFactory), loggerFactory, foundryFactory: null, clock: clock, services: services)
    {
    }

    internal VoiceClients(
        INeuronProxies neurons,
        IEnumerable<ILocalRuntime> runtimes,
        IAiCredentials credentials,
        IConfiguration configuration,
        IVoiceActivityDetector? vad = null,
        ProviderPublicEndpoints? publicEndpoints = null,
        Func<string, ConversationId, CancellationToken, Task<IChatClient?>>? chatFactory = null,
        ILoggerFactory? loggerFactory = null,
        AzureFoundryProviderFactory? foundryFactory = null,
        DigitalBrain.Capabilities.Http.VettedConnect.Resolver? realtimeResolve = null,
        TimeProvider? clock = null,
        Func<string, ModelCard, ISpeechToTextClient, CancellationToken, Task<ProbeResult>>? hearProbe = null)
        : this(
            neurons,
            runtimes,
            credentials,
            configuration,
            vad,
            publicEndpoints,
            chatFactory is null ? null : (brain, conversation, _, ct) => chatFactory(brain, conversation, ct),
            loggerFactory,
            foundryFactory,
            realtimeResolve,
            clock,
            hearProbe)
    {
    }

    internal VoiceClients(
        INeuronProxies neurons,
        IEnumerable<ILocalRuntime> runtimes,
        IAiCredentials credentials,
        IConfiguration configuration,
        IVoiceActivityDetector? vad,
        ProviderPublicEndpoints? publicEndpoints,
        Func<string, ConversationId, Func<TalkTool, CancellationToken, Task>?, CancellationToken, Task<IChatClient?>>? chatFactory,
        ILoggerFactory? loggerFactory = null,
        AzureFoundryProviderFactory? foundryFactory = null,
        DigitalBrain.Capabilities.Http.VettedConnect.Resolver? realtimeResolve = null,
        TimeProvider? clock = null,
        Func<string, ModelCard, ISpeechToTextClient, CancellationToken, Task<ProbeResult>>? hearProbe = null,
        IServiceProvider? services = null)
    {
        ArgumentNullException.ThrowIfNull(neurons);
        ArgumentNullException.ThrowIfNull(runtimes);
        ArgumentNullException.ThrowIfNull(credentials);
        ArgumentNullException.ThrowIfNull(configuration);

        _neurons = neurons;
        _configuration = configuration;
        _vad = vad;
        _chatFactory = chatFactory ?? (static (_, _, _, _) => Task.FromResult<IChatClient?>(null));
        _loggerFactory = loggerFactory ?? NullLoggerFactory.Instance;
        _logger = _loggerFactory.CreateLogger<VoiceClients>();
        _clock = clock ?? TimeProvider.System;
        _hearProbe = hearProbe ?? ProbeSpeechToTextAsync;

        _inventory = services is not null
            ? new LocalRuntimeInventory(services, runtimes, _loggerFactory.CreateLogger<LocalRuntimeInventory>())
            : new LocalRuntimeInventory(runtimes, logger: _loggerFactory.CreateLogger<LocalRuntimeInventory>());
        _clientBuilder = new ProviderClientBuilder(
            credentials,
            configuration,
            _inventory,
            publicEndpoints,
            _loggerFactory,
            foundryFactory,
            realtimeResolve,
            services);
    }

    private string? Topology => _configuration[IntoChatOSNames.TopologyKey];

    public Task<Voice<ISpeechToTextClient>> Hear(string brain, CancellationToken ct)
        => ResolveVoiceWithProbeAsync(
            brain,
            ModelRole.Hear,
            Abilities.Hear,
            createClient: async (b, card, token) => ToVoice(await _clientBuilder.CreateSpeechToTextResolutionAsync(b, card, TelemetrySource, token).ConfigureAwait(false)),
            probeAsync: _hearProbe,
            ct);

    public Task<Voice<ITextToSpeechClient>> Speak(string brain, CancellationToken ct)
        => ResolveVoiceWithProbeAsync(
            brain,
            ModelRole.Speak,
            Abilities.Speak,
            createClient: async (b, card, token) => ToVoice(await _clientBuilder.CreateTextToSpeechResolutionAsync(b, card, TelemetrySource, token).ConfigureAwait(false)),
            probeAsync: null,
            ct);

    public async Task<TalkVoice> Talk(string brain, ConversationId conversation, CancellationToken ct)
    {
        var catalog = CatalogFor(brain);
        var roles = await catalog.Roles().WaitAsync(ct).ConfigureAwait(false);
        var selection = ModelDecisionPolicy.SelectTalkBinding(roles, Topology);

        if (selection.ModelId is { Value.Length: > 0 })
        {
            if (selection.UnavailableReason is null && selection.Card is not null)
            {
                var realtime = await _clientBuilder.CreateRealtimeResolutionAsync(brain, selection.Card, TelemetrySource, ct).ConfigureAwait(false);
                if (realtime.Client is not null)
                {
                    return new TalkVoice(realtime.Client, realtime.Model, RecordsItself: false, realtime.InputRate, realtime.Unavailable);
                }
            }
        }

        var hear = await Hear(brain, ct).ConfigureAwait(false);
        if (hear.Client is null)
        {
            return new TalkVoice(null, null, RecordsItself: true, InputRate: 16_000,
                $"Talk needs Hear: {hear.Unavailable ?? "no speech-to-text model is ready."}");
        }

        var speak = await Speak(brain, ct).ConfigureAwait(false);
        if (speak.Client is null)
        {
            hear.Client.Dispose();
            return new TalkVoice(null, null, RecordsItself: true, InputRate: 16_000,
                $"Talk needs Speak: {speak.Unavailable ?? "no text-to-speech model is ready."}");
        }

        var vad = _vad is { Ready: true } ? _vad : new EnergyVoiceActivityDetector();
        var probeChat = await _chatFactory(brain, conversation, null, ct).ConfigureAwait(false);
        if (probeChat is null)
        {
            hear.Client.Dispose();
            speak.Client.Dispose();
            return new TalkVoice(null, null, RecordsItself: true, InputRate: 16_000,
                "Talk needs Chat: no chat model is ready.");
        }

        if (probeChat is IDisposable disposableProbe && probeChat is Conversations.ConversationChatClient)
        {
            disposableProbe.Dispose();
        }

        var cascaded = new CascadedVoicePipeline(
            hear.Client,
            speak.Client,
            vad,
            async (onTool, token) => await _chatFactory(brain, conversation, onTool, token).ConfigureAwait(false)
                ?? throw new InvalidOperationException("No chat model is ready."));

        return new TalkVoice(Client: null, Model: null, RecordsItself: true, InputRate: 16_000, Unavailable: null, Cascaded: cascaded);
    }

    private async Task<Voice<T>> ResolveVoiceWithProbeAsync<T>(
        string brain,
        ModelRole role,
        Abilities ability,
        Func<string, ModelCard, CancellationToken, Task<Voice<T>>> createClient,
        Func<string, ModelCard, T, CancellationToken, Task<ProbeResult>>? probeAsync,
        CancellationToken ct) where T : class
    {
        var candidates = await OrderedCandidatesAsync(brain, role, ability, ct).ConfigureAwait(false);
        if (candidates.Count == 0)
        {
            var fallbackReason = await DescribeMissingRoleAsync(CatalogFor(brain), role, ct).ConfigureAwait(false);
            return new Voice<T>(null, null, fallbackReason ?? $"No {role} model candidate is configured.");
        }

        var now = _clock.GetUtcNow();
        var failures = new List<string>(candidates.Count);

        foreach (var card in candidates)
        {
            var cacheKey = (brain, role, card.Id.Value);
            if (_verdicts.TryGetValue(cacheKey, out var cached) && now < cached.ExpiresAt)
            {
                if (!cached.Ok)
                {
                    failures.Add($"{card.Id.Value}: {cached.Error}");
                    continue;
                }

                var cachedBuilt = await createClient(brain, card, ct).ConfigureAwait(false);
                if (cachedBuilt.Client is not null)
                {
                    return cachedBuilt;
                }
                _verdicts.TryRemove(cacheKey, out _);
            }

            var built = await createClient(brain, card, ct).ConfigureAwait(false);
            if (built.Client is null)
            {
                failures.Add($"{card.Id.Value}: {built.Unavailable ?? "not configured"}");
                continue;
            }

            if (probeAsync is null)
            {
                _verdicts[cacheKey] = new CachedVerdict(true, null, now + PositiveCacheTtl);
                return built;
            }

            var verdict = await probeAsync(brain, card, built.Client, ct).ConfigureAwait(false);
            if (verdict.Ok)
            {
                _verdicts[cacheKey] = new CachedVerdict(true, null, now + PositiveCacheTtl);
                return built;
            }

            if (built.Client is IDisposable disposable)
            {
                disposable.Dispose();
            }
            _verdicts[cacheKey] = new CachedVerdict(false, verdict.Error, now + NegativeCacheTtl);
            failures.Add($"{card.Id.Value}: {verdict.Error}");
        }

        return new Voice<T>(null, null, $"No {role} model answered: {string.Join("; ", failures)}.");
    }

    private async Task<IReadOnlyList<ModelCard>> OrderedCandidatesAsync(
        string brain,
        ModelRole role,
        Abilities ability,
        CancellationToken ct)
    {
        var catalog = CatalogFor(brain);
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var list = new List<ModelCard>();
        LocalRuntimeSnapshot? localSnapshot = null;

        async Task TryAddIdAsync(string? rawId)
        {
            if (string.IsNullOrWhiteSpace(rawId) || !seen.Add(rawId.Trim())) { return; }
            var card = KnownModels.Find(rawId.Trim());
            if (card is null)
            {
                var parsedBrain = BrainScope.IsValidId(brain) ? new BrainId(brain) : (BrainId?)null;
                localSnapshot ??= await _inventory.ProbeAsync(parsedBrain, ct).ConfigureAwait(false);
                card = localSnapshot.TryGetInstalled(rawId.Trim(), out var installed)
                    ? installed.Card
                    : localSnapshot.Cards.FirstOrDefault(c => string.Equals(c.Id.Value, rawId.Trim(), StringComparison.OrdinalIgnoreCase));
            }
            if (card is not null && (card.Can & ability) == ability)
            {
                list.Add(card);
            }
        }

        // 1. Primary catalog Pick (person override -> explicit deployment role -> stock default)
        try
        {
            var picked = await catalog.Pick(role).WaitAsync(ct).ConfigureAwait(false);
            await TryAddIdAsync(picked.Value).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger.LogWarning(ex, "Primary catalog Pick for {Role} did not yield a model; evaluating ordered fallbacks.", role);
        }

        // 2. Effective role map (both cloud & device candidates for the active topology)
        try
        {
            var roles = await catalog.Roles().WaitAsync(ct).ConfigureAwait(false);
            foreach (var id in RoleMaps.Candidates(roles, Topology, role))
            {
                await TryAddIdAsync(id.Value).ConfigureAwait(false);
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger.LogWarning(ex, "RoleMaps enumeration for {Role} skipped.", role);
        }

        // 3. Shared ModelPreset fallback (AzureFoundryDefault on Cloud/Foundry, LocalSelfHosted on Local)
        var preset = IntoChatOSNames.UsesLocalModuleDefaults(Topology)
            ? ModelPreset.LocalSelfHosted
            : ModelPreset.AzureFoundryDefault;
        if (preset.Roles.TryGetValue(role, out var presetModel))
        {
            await TryAddIdAsync(presetModel.Value).ConfigureAwait(false);
        }
        if (role == ModelRole.Hear)
        {
            await TryAddIdAsync(KnownModels.FoundryGpt4oMiniTranscribe.Id.Value).ConfigureAwait(false);
            await TryAddIdAsync(KnownModels.FoundryGpt4oTranscribe.Id.Value).ConfigureAwait(false);
            await TryAddIdAsync(KnownModels.Gpt4oMiniTranscribe.Id.Value).ConfigureAwait(false);
            await TryAddIdAsync(KnownModels.Gpt4oTranscribe.Id.Value).ConfigureAwait(false);
        }

        return list;
    }

    private async Task<ProbeResult> ProbeSpeechToTextAsync(
        string brain,
        ModelCard card,
        ISpeechToTextClient client,
        CancellationToken ct)
    {
        // Local embedded ONNX/Sherpa runtimes do not need a remote HTTP deployment check.
        if (card.Where == Where.Device)
        {
            return new ProbeResult(true, null);
        }

        try
        {
            using var wav = Pcm16Wav.SilentProbe(16_000);
            await client
                .GetTextAsync(wav, new SpeechToTextOptions { ModelId = card.Id.Value }, ct)
                .WaitAsync(ProbeTimeout, ct)
                .ConfigureAwait(false);
            return new ProbeResult(true, null);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger.LogWarning(ex, "VoiceCapabilities Hear probe failed for brain {BrainId} model {ModelId}.", brain, card.Id.Value);
            return new ProbeResult(false, ex.Message);
        }
    }

    private IModelCatalog CatalogFor(string brain)
    {
        var key = BrainScope.IsValidId(brain) ? IModelCatalog.Key(brain) : IModelCatalog.DeploymentKey;
        return _neurons.Get<IModelCatalog>(key);
    }

    private async Task<string?> DescribeMissingRoleAsync(IModelCatalog catalog, ModelRole role, CancellationToken ct)
    {
        try
        {
            var roles = await catalog.Roles().WaitAsync(ct).ConfigureAwait(false);
            return ModelDecisionPolicy.DescribeMissingVoiceRole(roles, Topology, role);
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            LogDescribeMissingRoleFailed(_logger, error, role);
            return null;
        }
    }

    internal static Func<string, ConversationId, Func<TalkTool, CancellationToken, Task>?, CancellationToken, Task<IChatClient?>> DefaultChatFactory(
        INeuronProxies neurons,
        IServiceProvider services,
        ILoggerFactory? loggerFactory = null)
    {
        ArgumentNullException.ThrowIfNull(neurons);
        ArgumentNullException.ThrowIfNull(services);
        var chatLogger = loggerFactory?.CreateLogger<ConversationChatClient>();
        return async (brain, conversation, onToolEvent, ct) =>
        {
            var brains = services.GetService<IIntoChatOSBrains>();
            if (brains is not null && BrainScope.IsValidId(brain))
            {
                var conv = neurons.Get<IConversation>(new NeuronId(new BrainId(brain), IConversation.Type, IConversation.KeyOf(conversation)));
                var watch = brains.Open(brain);
                return new ConversationChatClient(conv, watch, onToolEvent is null ? null : (ev, token) => onToolEvent(new TalkTool(ev.Id, ev.Name, ev.Status, ev.Label), token), chatLogger);
            }

            var catalog = services.GetService<ModelCatalog>();
            if (catalog is null)
            {
                return services.GetService<IChatClient>();
            }

            try
            {
                var resolved = await catalog.Resolve(brain, selection: null, requiresTools: false, ct).ConfigureAwait(false);
                return await catalog.CreateClient(brain, resolved, ct).ConfigureAwait(false);
            }
            catch (InvalidOperationException)
            {
                return null;
            }
        };
    }

    private static Voice<T> ToVoice<T>(AudioClientResolution<T> resolution) where T : class
        => new(resolution.Client, resolution.Model, resolution.Unavailable);

    private sealed record CachedVerdict(bool Ok, string? Error, DateTimeOffset ExpiresAt);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Swallowed failure: describing missing {Role} role model")]
    private static partial void LogDescribeMissingRoleFailed(ILogger logger, Exception error, ModelRole role);
}
