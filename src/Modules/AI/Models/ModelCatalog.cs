using DigitalBrain;
using DigitalBrain.Access;
using DigitalBrain.Brains;
using DigitalBrain.Neurons;
using IntoChat.OS.Host.Configuration;
using IntoChat.OS.Modules.AI.Connections;
using IntoChat.OS.Modules.AI.Inference;
using IntoChat.OS.Modules.Apps;
using IntoChat.OS.Modules.Devices; using IntoChat.OS.Runtime;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace IntoChat.OS.Modules.AI.Models;

public sealed class ModelCatalog
{
    private readonly IServiceProvider _services;
    private readonly IOptionsMonitor<AIOptions> _options;
    private readonly LocalRuntimeInventory _inventory;
    private readonly ProviderClientBuilder _clientBuilder;
    private readonly ILogger _logger;
    private readonly ILoggerFactory _loggerFactory;

    public ModelCatalog(IServiceProvider services, IOptionsMonitor<AIOptions> options, ILogger<ModelCatalog>? logger = null, ILoggerFactory? loggerFactory = null)
        : this(services, options, localRuntimes: null, logger: logger, loggerFactory: loggerFactory)
    {
    }

    internal ModelCatalog(
        IServiceProvider services,
        IOptionsMonitor<AIOptions> options,
        IEnumerable<ILocalRuntime>? localRuntimes,
        ILogger<ModelCatalog>? logger = null,
        ILoggerFactory? loggerFactory = null)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(options);
        _services = services;
        _options = options;
        _logger = (ILogger?)logger ?? NullLogger<ModelCatalog>.Instance;
        _loggerFactory = loggerFactory ?? NullLoggerFactory.Instance;
        _inventory = new LocalRuntimeInventory(services, localRuntimes, _loggerFactory.CreateLogger<LocalRuntimeInventory>());
        _clientBuilder = new ProviderClientBuilder(services, options, _inventory, loggerFactory: _loggerFactory);
    }

    internal const string NoKeyReason = ModelDecisionPolicy.NoKeyReason;
    internal const string NotInstalledReason = ModelDecisionPolicy.NotInstalledReason;
    internal const string OllamaNotRunningReason = ModelDecisionPolicy.OllamaNotRunningReason;
    internal const string FoundryNotAvailableReason = ModelDecisionPolicy.FoundryNotAvailableReason;
    internal const string NotConfiguredReason = ModelDecisionPolicy.NotConfiguredReason;

    internal IServiceProvider Services => _services;
    internal ProviderClientBuilder ClientBuilder => _clientBuilder;
    internal ILogger Logger => _logger;
    internal ILoggerFactory LoggerFactory => _loggerFactory;
    private string? Topology => _services.GetService<IConfiguration>()?[IntoChatOSNames.TopologyKey];

    internal bool HasProfile(string name) => _options.CurrentValue.ModelProfiles.ContainsKey(name);

    internal static void ApplyTopologyDefaults(AIOptions ai, IConfiguration? configuration)
        => ModelDecisionPolicy.ApplyTopologyDefaults(ai, configuration);

    public Task<ResolvedModel> Resolve(ModelSelection? selection, bool requiresTools, CancellationToken ct)
        => Resolve(null, selection, requiresTools, ct);

    public Task<ResolvedModel> Resolve(string? brainId, ModelSelection? selection, bool requiresTools, CancellationToken ct)
        => Decide(brainId, ModelRole.Chat, selection, requiresTools, ct);

    public Task<ResolvedModel> Decide(string? brainId, ModelRole role, ModelSelection? turn = null, bool requiresTools = false, CancellationToken ct = default)
        => DecideCore(brainId, role, turn, requiresTools, personSettingsReader: null, ct);

    internal Task<ResolvedModel> Decide(BrainId? brain, ModelRole role, ModelSelection? turn, bool requiresTools, Func<CancellationToken, Task<UserSettingsState?>>? personSettingsReader, CancellationToken ct)
        => DecideCore(brain?.Value, role, turn, requiresTools, personSettingsReader, ct);

    public Task<ModelCard[]> List(Abilities need = Abilities.None, CancellationToken ct = default)
        => List(brain: null, need, ct);

    public async Task<ModelCard[]> List(BrainId? brain, Abilities need = Abilities.None, CancellationToken ct = default)
    {
        var snapshot = await _inventory.ProbeAsync(brain, ct).ConfigureAwait(false);
        return await _inventory.ListWithDeviceRoutesAsync(snapshot, brain, need, ct).ConfigureAwait(false);
    }

    internal async Task<ModelId> Pick(BrainId? brain, ModelRole role, ModelId? turn, Func<CancellationToken, Task<UserSettingsState?>>? personSettingsReader, CancellationToken ct)
    {
        var selection = turn is { Value.Length: > 0 } explicitTurn ? new ModelSelection(explicitTurn.Value) : null;
        var resolved = await DecideCore(brain?.Value, role, selection, RoleNeeds.Of(role).HasFlag(Abilities.Tools), personSettingsReader, ct).ConfigureAwait(false);
        if (resolved.Provider == AiProvider.Host && string.Equals(resolved.Model, "default", StringComparison.Ordinal))
        {
            throw new NoProviderConfiguredException($"No available model is configured for role '{role}'.");
        }

        return new ModelId(resolved.Model);
    }

    internal async Task<RoleMap> Roles(BrainId? brain, Func<CancellationToken, Task<UserSettingsState?>>? personSettingsReader, CancellationToken ct)
    {
        var person = await ReadPersonSettingsAsync(brain?.Value, personSettingsReader, ct).ConfigureAwait(false);
        return ModelDecisionPolicy.EffectiveRoles(_options.CurrentValue, person);
    }

    internal async Task<ModelAvailability[]> Availability(BrainId? brain, CancellationToken ct)
    {
        var configuration = _options.CurrentValue;
        var credentials = _clientBuilder.CredentialsFor(brain?.Value);
        var local = await _inventory.ProbeAsync(brain, ct).ConfigureAwait(false);
        var readiness = await _clientBuilder.ReadReadinessAsync(configuration, credentials, ct).ConfigureAwait(false);
        var deviceCards = brain is { } owner ? await _inventory.SafeRouteModelsAsync(owner, ct).ConfigureAwait(false) : null;
        return ModelDecisionPolicy.EvaluateAvailability(configuration, local, readiness, deviceCards);
    }

    internal Task<(IChatClient? Client, string? UnavailableReason)> TryCreateDeviceRouteClientAsync(string? brainId, ResolvedModel resolved, CancellationToken ct)
        => _inventory.TryCreateDeviceRouteClientAsync(brainId, resolved, ct);

    internal async Task<ResolvedModel> ResolveCloudFallbackAsync(
        string? brainId, ModelRole role, ModelSelection? selection, bool requiresTools, string deviceModelId, string reason, CancellationToken ct)
    {
        var configuration = _options.CurrentValue;
        var credentials = _clientBuilder.CredentialsFor(brainId);
        var local = await _inventory.ProbeAsync(ct).ConfigureAwait(false);
        var readiness = await _clientBuilder.ReadReadinessAsync(configuration, credentials, ct).ConfigureAwait(false);
        var decision = ModelDecisionPolicy.ResolveCloudFallback(role, selection, requiresTools, configuration, Topology, local, readiness, deviceModelId, reason);
        return await MaterializeDecisionAsync(decision, credentials, ct).ConfigureAwait(false);
    }

    public async Task<ResolvedModel?> DecideFrontier(BrainId? brain, ModelRole role, bool requiresTools, CancellationToken ct)
    {
        var configuration = _options.CurrentValue;
        var credentials = _clientBuilder.CredentialsFor(brain?.Value);
        var local = await _inventory.ProbeAsync(ct).ConfigureAwait(false);
        var readiness = await _clientBuilder.ReadReadinessAsync(configuration, credentials, ct).ConfigureAwait(false);
        return ModelDecisionPolicy.DecideFrontier(role, requiresTools, configuration, local, readiness, _logger);
    }

    public Task<IChatClient> CreateClient(ResolvedModel resolved, CancellationToken ct, bool invokesTools = false)
        => CreateClient(null, resolved, ct, invokesTools);

    public Task<IChatClient> CreateClient(string? brainId, ResolvedModel resolved, CancellationToken ct, bool invokesTools = false)
        => _clientBuilder.CreateChatClientAsync(brainId, resolved, ct, invokesTools);

    internal async Task<IEmbeddingGenerator<string, Embedding<float>>?> TryCreateEmbeddingGeneratorAsync(string? brainId, CancellationToken ct = default)
    {
        try
        {
            var resolved = await Decide(brainId, ModelRole.Embed, ct: ct).ConfigureAwait(false);
            if (resolved.Provider is AiProvider.Host or AiProvider.Device) { return null; }

            if (IInferenceConnection.TryParseModelId(resolved.Model, out var connId, out var modelId)
                && !string.IsNullOrWhiteSpace(brainId) && BrainScope.IsValidId(brainId)
                && _services.GetService<InferenceConnectionClients>() is { } nodeClients)
            {
                return nodeClients.CreateEmbeddingGenerator(new BrainId(brainId), connId, modelId);
            }

            var card = KnownModels.Find(resolved.Model);
            return card is not null && card.Can.HasFlag(Abilities.Embed)
                ? _services.GetKeyedService<IEmbeddingGenerator<string, Embedding<float>>>(card.Id)
                : null;
        }
        catch (NoProviderConfiguredException)
        {
            return null;
        }
    }

    public static ModelSelection? ToSelection(ResolvedModel resolved)
    {
        ArgumentNullException.ThrowIfNull(resolved);
        return resolved.Provider == AiProvider.Host ? null
            : resolved.Profile is { Length: > 0 } ? new($"profile:{resolved.Profile}", resolved.Reasoning, resolved.MaxOutputTokens)
            : resolved.Provider == AiProvider.Ollama ? new($"ollama/{resolved.Model}", resolved.Reasoning, resolved.MaxOutputTokens)
            : new(resolved.Model, resolved.Reasoning, resolved.MaxOutputTokens);
    }

    public Task<ResolvedRoleClient> ResolveRoleClientAsync(
        BrainId? brain, ModelRole role, ModelSelection? explicitSelection = null, bool requiresTools = false, bool invokesTools = false,
        Action<FunctionInvokingChatClient>? configureFunctionInvocation = null, int? ollamaContextWindowTokens = null, bool rejectDowngradedThink = false, CancellationToken ct = default)
        => ModelRoleClientResolver.ResolveAsync(this, brain, role, explicitSelection, requiresTools, invokesTools, configureFunctionInvocation, ollamaContextWindowTokens, rejectDowngradedThink, ct);

    public async Task<ResolvedRoleClient?> ResolveFrontierClientAsync(
        BrainId? brain, ModelRole role, bool requiresTools = false, bool invokesTools = false,
        Action<FunctionInvokingChatClient>? configureFunctionInvocation = null, CancellationToken ct = default)
        => await DecideFrontier(brain, role, requiresTools, ct).ConfigureAwait(false) is { } frontier
            ? await ModelRoleClientResolver.BuildRoleClientAsync(this, brain, role, null, requiresTools, frontier, invokesTools, configureFunctionInvocation, null, ct).ConfigureAwait(false)
            : null;

    internal static Task<ResolvedRoleClient> ResolveRoleClientAsync(
        IServiceProvider? services, BrainId? brain, ModelRole role, ModelSelection? explicitSelection = null, bool requiresTools = false, bool invokesTools = false,
        Action<FunctionInvokingChatClient>? configureFunctionInvocation = null, int? ollamaContextWindowTokens = null, bool rejectDowngradedThink = false,
        CancellationToken ct = default, ILogger<ModelCatalog>? logger = null, ILoggerFactory? loggerFactory = null)
        => ModelRoleClientResolver.ResolveFromServicesAsync(services, brain, role, explicitSelection, requiresTools, invokesTools, configureFunctionInvocation, ollamaContextWindowTokens, rejectDowngradedThink, ct, logger, loggerFactory);

    public ModelDescriptor Describe(ResolvedModel model) => ModelDecisionPolicy.Describe(model, _options.CurrentValue);
    public static ChatOptions CreateOptions(ResolvedModel resolved) => ModelDecisionPolicy.CreateOptions(resolved);

    private async Task<ResolvedModel> DecideCore(
        string? brainId, ModelRole role, ModelSelection? turn, bool requiresTools, Func<CancellationToken, Task<UserSettingsState?>>? personSettingsReader, CancellationToken ct)
    {
        var configuration = _options.CurrentValue;
        var credentials = _clientBuilder.CredentialsFor(brainId);
        turn ??= new();

        var turnKey = ModelDecisionPolicy.Clean(turn.Model);
        var person = turnKey is null ? await ReadPersonSettingsAsync(brainId, personSettingsReader, ct).ConfigureAwait(false) : null;
        var explicitKey = turnKey ?? ModelDecisionPolicy.Clean(person?.RoleOf(role)?.Value);
        var readiness = await _clientBuilder.ReadReadinessAsync(configuration, credentials, ct).ConfigureAwait(false);
        var parsedBrain = !string.IsNullOrWhiteSpace(brainId) && BrainScope.IsValidId(brainId) ? new BrainId(brainId) : (BrainId?)null;
        var local = ModelDecisionPolicy.NeedsLocalProbeForExplicit(explicitKey, configuration, readiness, requiresTools)
            ? await _inventory.ProbeAsync(parsedBrain, ct).ConfigureAwait(false)
            : LocalRuntimeSnapshot.Empty;

        return await MaterializeDecisionAsync(ModelDecisionPolicy.Decide(role, turn, person, configuration, Topology, local, readiness, requiresTools), credentials, ct).ConfigureAwait(false);
    }

    private async Task<ResolvedModel> MaterializeDecisionAsync(ModelDecision decision, IAiCredentials credentials, CancellationToken ct)
    {
        if (decision.MissingCredentialProvider is { } missing)
        {
            await credentials.RequireReady(missing == AiProvider.TypeSafe ? AiIntegrations.TypeSafe.Id : AiIntegrations.IdOf(missing), ct).ConfigureAwait(false);
        }
        if (decision.UnavailableDetail is { Length: > 0 } detail) { throw new NoProviderConfiguredException(detail); }

        var resolved = decision.Model ?? throw new NoProviderConfiguredException("No AI provider is configured.");
        if (decision.FallbackFromDeviceModelId is { Length: > 0 } deviceModelId)
        {
            _logger.LogInformation("device-fallback: device model '{DeviceModel}' fell back to cloud model '{FallbackModel}' (reason: {Reason}).", deviceModelId, resolved.Model, decision.FallbackReason);
        }

        return resolved;
    }

    private async Task<UserSettingsState?> ReadPersonSettingsAsync(string? brainId, Func<CancellationToken, Task<UserSettingsState?>>? overrideReader, CancellationToken ct)
    {
        if (overrideReader is not null) { return await overrideReader(ct).ConfigureAwait(false); }
        if (brainId is null || !BrainScope.IsValidId(brainId) || _services.GetService<INeuronProxies>() is not { } proxies) { return null; }

        try
        {
            var edge = _services.GetService<EdgeAuthority>();
            using var own = edge?.Enter(edge.Module(AIModule.ModuleName, new BrainId(brainId)));
            return await proxies.Get<IUserSettings>(IUserSettings.Key(new BrainId(brainId))).Read().ConfigureAwait(false);
        }
        catch (Exception error) when (error is not OperationCanceledException) { _logger.LogDebug(error, "User settings for brain '{BrainId}' are unavailable; skipping person role override.", brainId); return null; }
    }
}
