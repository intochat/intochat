using System.Collections.Concurrent;
using DigitalBrain;
using DigitalBrain.Brains;
using DigitalBrain.Capabilities.Http;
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

namespace IntoChat.OS.Modules.AI.Voice;

internal readonly record struct ProbeResult(bool Ok, string? Error);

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
    private readonly ILogger? _logger;
    private readonly ProviderClientBuilder _clientBuilder;
    private readonly VoiceClientCandidateResolver _candidates;
    private readonly TimeProvider _clock;
    private readonly Func<string, ModelCard, ISpeechToTextClient, CancellationToken, Task<ProbeResult>>? _hearProbe;
    private readonly ConcurrentDictionary<(string Brain, ModelRole Role, string ModelId), CachedVerdict> _verdicts = new();

    public VoiceClients(
        INeuronProxies neurons, IEnumerable<ILocalRuntime> runtimes, IAiCredentials credentials,
        IConfiguration configuration, IServiceProvider services, ProviderPublicEndpoints? publicEndpoints = null,
        IVoiceActivityDetector? vad = null, ILoggerFactory? loggerFactory = null, TimeProvider? clock = null)
        : this(neurons, runtimes, credentials, configuration, vad, publicEndpoints, DefaultChatFactory(neurons, services, loggerFactory), loggerFactory, null, null, clock, null, services)
    {
    }

    internal VoiceClients(
        INeuronProxies neurons, IEnumerable<ILocalRuntime> runtimes, IAiCredentials credentials,
        IConfiguration configuration, IVoiceActivityDetector? vad = null, ProviderPublicEndpoints? publicEndpoints = null,
        Func<string, ConversationId, CancellationToken, Task<IChatClient?>>? chatFactory = null, ILoggerFactory? loggerFactory = null,
        AzureFoundryProviderFactory? foundryFactory = null, VettedConnect.Resolver? realtimeResolve = null,
        TimeProvider? clock = null, Func<string, ModelCard, ISpeechToTextClient, CancellationToken, Task<ProbeResult>>? hearProbe = null)
        : this(neurons, runtimes, credentials, configuration, vad, publicEndpoints,
            chatFactory is null ? null : (brain, conversation, _, ct) => chatFactory(brain, conversation, ct),
            loggerFactory, foundryFactory, realtimeResolve, clock, hearProbe)
    {
    }

    internal VoiceClients(
        INeuronProxies neurons, IEnumerable<ILocalRuntime> runtimes, IAiCredentials credentials,
        IConfiguration configuration, IVoiceActivityDetector? vad, ProviderPublicEndpoints? publicEndpoints,
        Func<string, ConversationId, Func<TalkTool, CancellationToken, Task>?, CancellationToken, Task<IChatClient?>>? chatFactory,
        ILoggerFactory? loggerFactory = null, AzureFoundryProviderFactory? foundryFactory = null,
        VettedConnect.Resolver? realtimeResolve = null, TimeProvider? clock = null,
        Func<string, ModelCard, ISpeechToTextClient, CancellationToken, Task<ProbeResult>>? hearProbe = null, IServiceProvider? services = null)
    {
        ArgumentNullException.ThrowIfNull(neurons);
        ArgumentNullException.ThrowIfNull(runtimes);
        ArgumentNullException.ThrowIfNull(credentials);
        ArgumentNullException.ThrowIfNull(configuration);

        _neurons = neurons;
        _configuration = configuration;
        _vad = vad;
        _chatFactory = chatFactory ?? (static (_, _, _, _) => Task.FromResult<IChatClient?>(null));
        _logger = loggerFactory?.CreateLogger<VoiceClients>();
        _clock = clock ?? TimeProvider.System;
        _hearProbe = hearProbe ?? ProbeSpeechToTextAsync;

        var inventoryLogger = loggerFactory?.CreateLogger<LocalRuntimeInventory>();
        var inventory = services is not null && inventoryLogger is not null
            ? new LocalRuntimeInventory(services, runtimes, inventoryLogger)
            : new LocalRuntimeInventory(runtimes, logger: inventoryLogger);
        _candidates = new VoiceClientCandidateResolver(inventory, configuration[IntoChatOSNames.TopologyKey], _logger);
        _clientBuilder = new ProviderClientBuilder(credentials, configuration, inventory, publicEndpoints, loggerFactory, foundryFactory, realtimeResolve, services);
    }

    private string? Topology => _configuration[IntoChatOSNames.TopologyKey];

    public Task<Voice<ISpeechToTextClient>> Hear(string brain, CancellationToken ct)
        => ResolveVoiceWithProbeAsync(brain, ModelRole.Hear, Abilities.Hear,
            async (b, card, token) => ToVoice(await _clientBuilder.CreateSpeechToTextResolutionAsync(b, card, TelemetrySource, token).ConfigureAwait(false)), _hearProbe, ct);

    public Task<Voice<ITextToSpeechClient>> Speak(string brain, CancellationToken ct)
        => ResolveVoiceWithProbeAsync(brain, ModelRole.Speak, Abilities.Speak,
            async (b, card, token) => ToVoice(await _clientBuilder.CreateTextToSpeechResolutionAsync(b, card, TelemetrySource, token).ConfigureAwait(false)), null, ct);

    public async Task<TalkVoice> Talk(string brain, ConversationId conversation, CancellationToken ct)
    {
        var roles = await CatalogFor(brain).Roles().WaitAsync(ct).ConfigureAwait(false);
        var selection = ModelDecisionPolicy.SelectTalkBinding(roles, Topology);
        if (selection.ModelId is { Value.Length: > 0 } && selection.UnavailableReason is null && selection.Card is not null)
        {
            var rt = await _clientBuilder.CreateRealtimeResolutionAsync(brain, selection.Card, TelemetrySource, ct).ConfigureAwait(false);
            if (rt.Client is not null) { return new TalkVoice(rt.Client, rt.Model, false, rt.InputRate, rt.Unavailable); }
        }

        return await BuildCascadedTalkAsync(brain, conversation, ct).ConfigureAwait(false);
    }

    private async Task<TalkVoice> BuildCascadedTalkAsync(string brain, ConversationId conversation, CancellationToken ct)
    {
        var hear = await Hear(brain, ct).ConfigureAwait(false);
        if (hear.Client is null) { return new TalkVoice(null, null, true, 16_000, $"Talk needs Hear: {hear.Unavailable ?? "no speech-to-text model is ready."}"); }

        var speak = await Speak(brain, ct).ConfigureAwait(false);
        if (speak.Client is null) { hear.Client.Dispose(); return new TalkVoice(null, null, true, 16_000, $"Talk needs Speak: {speak.Unavailable ?? "no text-to-speech model is ready."}"); }

        var vad = _vad is { Ready: true } ? _vad : new EnergyVoiceActivityDetector();
        var probeChat = await _chatFactory(brain, conversation, null, ct).ConfigureAwait(false);
        if (probeChat is null) { hear.Client.Dispose(); speak.Client.Dispose(); return new TalkVoice(null, null, true, 16_000, "Talk needs Chat: no chat model is ready."); }
        if (probeChat is IDisposable disposable && probeChat is ConversationChatClient) { disposable.Dispose(); }

        var cascaded = new CascadedVoicePipeline(hear.Client, speak.Client, vad,
            async (onTool, token) => await _chatFactory(brain, conversation, onTool, token).ConfigureAwait(false) ?? throw new InvalidOperationException("No chat model is ready."));
        return new TalkVoice(null, null, true, 16_000, null, cascaded);
    }

    private async Task<Voice<T>> ResolveVoiceWithProbeAsync<T>(
        string brain, ModelRole role, Abilities ability,
        Func<string, ModelCard, CancellationToken, Task<Voice<T>>> createClient,
        Func<string, ModelCard, T, CancellationToken, Task<ProbeResult>>? probeAsync, CancellationToken ct) where T : class
    {
        var candidates = await _candidates.OrderedCandidatesAsync(CatalogFor(brain), brain, role, ability, ct).ConfigureAwait(false);
        if (candidates.Count == 0)
        {
            return new Voice<T>(null, null, await DescribeMissingRoleAsync(CatalogFor(brain), role, ct).ConfigureAwait(false) ?? $"No {role} model candidate is configured.");
        }

        var now = _clock.GetUtcNow();
        var failures = new List<string>(candidates.Count);
        foreach (var card in candidates)
        {
            var verdict = await TryCandidateAsync(brain, role, card, now, createClient, probeAsync, failures, ct).ConfigureAwait(false);
            if (verdict is not null) { return verdict; }
        }

        return new Voice<T>(null, null, $"No {role} model answered: {string.Join("; ", failures)}.");
    }

    private async Task<Voice<T>?> TryCandidateAsync<T>(
        string brain, ModelRole role, ModelCard card, DateTimeOffset now,
        Func<string, ModelCard, CancellationToken, Task<Voice<T>>> createClient,
        Func<string, ModelCard, T, CancellationToken, Task<ProbeResult>>? probeAsync,
        List<string> failures, CancellationToken ct) where T : class
    {
        var cacheKey = (brain, role, card.Id.Value);
        if (_verdicts.TryGetValue(cacheKey, out var cached) && now < cached.ExpiresAt)
        {
            if (!cached.Ok) { failures.Add($"{card.Id.Value}: {cached.Error}"); return null; }
            var cachedBuilt = await createClient(brain, card, ct).ConfigureAwait(false);
            if (cachedBuilt.Client is not null) { return cachedBuilt; }
            _verdicts.TryRemove(cacheKey, out _);
        }

        var built = await createClient(brain, card, ct).ConfigureAwait(false);
        if (built.Client is null) { failures.Add($"{card.Id.Value}: {built.Unavailable ?? "not configured"}"); return null; }
        if (probeAsync is null) { _verdicts[cacheKey] = new CachedVerdict(true, null, now + PositiveCacheTtl); return built; }

        var verdict = await probeAsync(brain, card, built.Client, ct).ConfigureAwait(false);
        if (verdict.Ok) { _verdicts[cacheKey] = new CachedVerdict(true, null, now + PositiveCacheTtl); return built; }
        if (built.Client is IDisposable d) { d.Dispose(); }
        _verdicts[cacheKey] = new CachedVerdict(false, verdict.Error, now + NegativeCacheTtl);
        failures.Add($"{card.Id.Value}: {verdict.Error}");
        return null;
    }

    private async Task<ProbeResult> ProbeSpeechToTextAsync(string brain, ModelCard card, ISpeechToTextClient client, CancellationToken ct)
    {
        if (card.Where == Where.Device) { return new ProbeResult(true, null); }
        try
        {
            using var wav = Pcm16Wav.SilentProbe(16_000);
            await client.GetTextAsync(wav, new SpeechToTextOptions { ModelId = card.Id.Value }, ct).WaitAsync(ProbeTimeout, ct).ConfigureAwait(false);
            return new ProbeResult(true, null);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger?.LogWarning(ex, "VoiceCapabilities Hear probe failed for brain {BrainId} model {ModelId}.", brain, card.Id.Value);
            return new ProbeResult(false, ex.Message);
        }
    }

    private IModelCatalog CatalogFor(string brain)
        => _neurons.Get<IModelCatalog>(BrainScope.IsValidId(brain) ? IModelCatalog.Key(brain) : IModelCatalog.DeploymentKey);

    private async Task<string?> DescribeMissingRoleAsync(IModelCatalog catalog, ModelRole role, CancellationToken ct)
    {
        try { return ModelDecisionPolicy.DescribeMissingVoiceRole(await catalog.Roles().WaitAsync(ct).ConfigureAwait(false), Topology, role); }
        catch (Exception error) when (error is not OperationCanceledException) { if (_logger is not null) { LogDescribeMissingRoleFailed(_logger, error, role); } return null; }
    }

    internal static Func<string, ConversationId, Func<TalkTool, CancellationToken, Task>?, CancellationToken, Task<IChatClient?>> DefaultChatFactory(
        INeuronProxies neurons, IServiceProvider services, ILoggerFactory? loggerFactory = null)
    {
        ArgumentNullException.ThrowIfNull(neurons);
        ArgumentNullException.ThrowIfNull(services);
        var chatLogger = loggerFactory?.CreateLogger<ConversationChatClient>();
        return async (brain, conversation, onToolEvent, ct) =>
        {
            if (services.GetService<IIntoChatOSBrains>() is { } brains && BrainScope.IsValidId(brain))
            {
                var conv = neurons.Get<IConversation>(new NeuronId(new BrainId(brain), IConversation.Type, IConversation.KeyOf(conversation)));
                return new ConversationChatClient(conv, brains.Open(brain), onToolEvent is null ? null : (ev, token) => onToolEvent(new TalkTool(ev.Id, ev.Name, ev.Status, ev.Label), token), chatLogger);
            }

            if (services.GetService<ModelCatalog>() is not { } catalog) { return services.GetService<IChatClient>(); }
            try { return await catalog.CreateClient(brain, await catalog.Resolve(brain, null, false, ct).ConfigureAwait(false), ct).ConfigureAwait(false); }
            catch (InvalidOperationException) { return null; }
        };
    }

    private static Voice<T> ToVoice<T>(AudioClientResolution<T> resolution) where T : class => new(resolution.Client, resolution.Model, resolution.Unavailable);
    private sealed record CachedVerdict(bool Ok, string? Error, DateTimeOffset ExpiresAt);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Swallowed failure: describing missing {Role} role model")]
    private static partial void LogDescribeMissingRoleFailed(ILogger logger, Exception error, ModelRole role);
}
