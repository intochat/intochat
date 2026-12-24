using IntoChat.Access;
using IntoChat.Capabilities.Connections;
using IntoChat.Capabilities.Connections.Requests;
using IntoChat.Confirmation;
using IntoChat.Host.Kernel;
using IntoChat.Host.Primitives;
using IntoChat.Modules.Apps.Rules;
using IntoChat.Modules.Apps.Signals;
using IntoChat.Units;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace IntoChat.Modules.Apps;

[IntoChat.Neurons.Neuron(AppGrainType.Name, State = "app2")]
internal sealed partial class AppNeuron(
    TimeProvider clock,
    IOptions<AppsOptions> options,
    IEnumerable<IAppStorageHook> storageHooks,
    ILogger<AppNeuron> logger,
    IMarketplace? marketplace = null,
    IHostedAppTypes? hostedAppTypes = null,
    IServiceProvider? services = null)
    : IntoChat.Neurons.Neuron<AppState>, IApp
{
    private const int MaxHistory = 3;
    internal const int MaxActivity = 50;
    internal const int MaxReceipts = 64;
    private const int RetainedCapacity = 64;
    internal const int MaxFocus = 16;
    internal const int MaxFocusKeyLength = 512;
    internal const string OpenOperation = "open";
    private static readonly AppState Cleared = new();

    private AppInstallationCollaborator? _installer;
    private AppPublicationCollaborator? _publisher;
    private AppSlotBindingService? _slots;
    private AppLifecycleService? _lifecycle;

    private IMarketplace Marketplace => marketplace ?? services?.GetService<IGrainFactory>()?.GetGrain<IMarketplace>(IMarketplace.Key) ?? throw new InvalidOperationException("No IGrainFactory");
    private CallerAuthority? Edge => services?.GetService<CallerAuthority>();
    private IInstalls Installs => Get<IInstalls>(new DigitalBrain.NeuronId(Id.Brain, "synapse.installs", "default"));
    private IConfirmations? Confirmations => Context.ClassOf(IConfirmations.NeuronType) is not null ? Brain.Get<IConfirmations>(IConfirmations.NeuronKey) : null;
    private IConnectionRequests? ConnectionCatalog => Context.ClassOf("integrations.accounts") is not null ? Brain.Get<IConnectionRequests>("main") : null;
    private bool Exists => State.Manifest is not null;
    private string Key => Id.FullKey();
    private string AppComponentId => "app." + Name();

    private Task CheckAgentHandleUniqueAsync(string? handle) => Lifecycle.CheckAgentHandleUniqueAsync(handle);

    private AppInstallationCollaborator Installer => _installer ??= new(
        services, hostedAppTypes, logger, clock, () => State, Name, BrainId, () => Key, () => Context.Caller,
        IsOwnerInPerson, CapturePublisher, Check, CheckAgentHandleUniqueAsync, ForgetConnections, Reopen,
        AdvanceProgram, Record, Persist, Snapshot, Describe, MaxActivity);

    private AppPublicationCollaborator Publisher => _publisher ??= new(
        clock, Edge, () => Marketplace, () => State, Name, BrainId, () => Context.Caller,
        Check, (next, first, second) => Save(next, first, second), Snapshot);

    private AppSlotBindingService Slots => _slots ??= new(
        storageHooks, logger, () => State, BrainId, () => Key, () => ConnectionCatalog, Connections);

    private AppLifecycleService Lifecycle => _lifecycle ??= new(
        clock, options, storageHooks, services, Slots, Installer, () => State, Name, BrainId, () => Key,
        IsOwnerInPerson, CapturePublisher, () => Marketplace, () => Edge, Check,
        Persist, Store, (s, sig) => Save(s, sig), (s, f, sec) => Save(s, f, sec), PublishEphemeral,
        Connections, BindConnections, ForgetConnections, ClearAndDeleteAsync, Snapshot, AdvanceProgram, Record);

    protected override async Task OnActivate(CancellationToken cancellationToken)
    {
        if (State.LegacyPrincipal is not null)
        {
            var next = State.Clone();
            if (next.MigrateLegacyPrincipal()) { await Store(next).ConfigureAwait(true); }
        }
        await Lifecycle.InterruptAsync().ConfigureAwait(true);
        if (Confirmations is not null)
        {
            await Context.Wires.Ensure<ConfirmationAnswered>(IConfirmations.Of(Id.Brain)).ConfigureAwait(true);
        }
        if (State.Manifest is null || State.Refused is not null) { return; }
        await MigrateLegacyConnections(cancellationToken).ConfigureAwait(true);
        if (AppInstallationCollaborator.HasProgram(State)) { Defer(Installer.RestoreAsync); }
    }

    public Task<AppSnapshot> Read() => Snapshot();
    public Task<AppSnapshot> Create(SoftwareScreenSpec manifest, string spec) => Lifecycle.CreateAsync(manifest, spec);
    internal Task<AppSnapshot> SaveSpec(string spec, Guid operationId) => Lifecycle.SaveSpecAsync(spec, operationId);
    internal Task<AppSnapshot> SaveManifest(SoftwareScreenSpec manifest, Guid operationId) => Lifecycle.SaveManifestAsync(manifest, operationId);
    public Task<AppSnapshot> Configure(Dictionary<string, string> settings, Dictionary<string, string> connections) => Lifecycle.ConfigureAsync(settings, connections);

    [IntoChat.Neurons.On]
    public Task OnConfirmationAnswered(ConfirmationAnswered answered)
    {
        ArgumentNullException.ThrowIfNull(answered);
        return Lifecycle.OnConfirmationAnsweredAsync(answered);
    }

    public Task<AppSnapshot> Rollback(string version) => Lifecycle.RollbackAsync(version);
    public Task<AppSnapshot> BeginBuild(string? instruction) => Lifecycle.BeginBuildAsync(instruction);
    public Task<Guid> CurrentBuildAttempt() => Task.FromResult(State.BuildAttempt);
    internal string BuildFlowKey(Guid attempt) => $"{Name()}-{attempt:N}";
    internal Task<string?> BuildFlow() => Task.FromResult(State.BuildFlowId);
    internal Task Progress(string state, string detail) => Lifecycle.ProgressAsync(state, detail);
    public Task<AppSnapshot> CompleteUnitBuild(Guid attempt, string hash, InstallStatus status, string sentence) => Lifecycle.CompleteUnitBuildAsync(attempt, hash, status, sentence);

    public async Task Delete()
    {
        if (State.Manifest is null) { return; }
        await Installs.Uninstall(AppComponentId).ConfigureAwait(true);
        await Lifecycle.DeleteAsync().ConfigureAwait(true);
    }

    public async Task<Guid> Emit(string signal, string args)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(signal);
        ArgumentNullException.ThrowIfNull(args);
        await Check("Emit", new AppExists(Name(), State.Manifest), new RequestPayloadFits(args.Length)).ConfigureAwait(true);
        if (State.Status == AppStatus.Live
            && State.Files.Count > 0
            && services?.GetService<ISandboxRuntimeBridge>() is { } bridge)
        {
            var brainId = BrainId();
            var appName = Name();
            var appRefKey = IntoChat.Host.Primitives.AppRef.TryParse(Id.Brain, Key, out var parsedApp)
                ? parsedApp.Key
                : IntoChat.Host.Primitives.AppRef.Of(Id.Brain, appName).Key;
            string[] operations = [.. State.Manifest!.Operations.Select(static c => c.Name)];
            var isDeclaredOperation = operations.Contains(signal, StringComparer.Ordinal)
                || (IsParameterlessOpen(signal, args) && !operations.Contains(OpenOperation, StringComparer.Ordinal));
            var extracted = AppSandboxDeployer.TryExtractPackage(appName, State, logger);
            var isDeclaredSignal = AppSignalDispatchBarrier.IsSignalDeclared(appRefKey, signal)
                || (extracted?.Needs is { } needs
                    && (needs.Signals.Contains(signal, StringComparer.OrdinalIgnoreCase)
                        || needs.Commands.Any(c => string.Equals(c.Name, signal, StringComparison.OrdinalIgnoreCase))));
            if (!isDeclaredOperation && !isDeclaredSignal)
            {
                return await Request(signal, args).ConfigureAwait(true);
            }

            var id = Guid.NewGuid();
            var requested = new AppRequested(signal, args, id);
            var payloadJson = JsonSerializer.Serialize(requested, WorkspaceJsonContext.Default.AppRequested);
            _ = AppSignalDispatchBarrier.DispatchLiveSignalAsync(bridge, brainId, appName, appRefKey, signal, args, operations, payloadJson, logger);
            return id;
        }

        return await Request(signal, args).ConfigureAwait(true);
    }

    public async Task<Guid> Request(string operation, string input)
    {
        await Check("Request", new AppExists(Name(), State.Manifest)).ConfigureAwait(true);
        ArgumentException.ThrowIfNullOrWhiteSpace(operation);
        ArgumentNullException.ThrowIfNull(input);
        string[] operations = [.. State.Manifest!.Operations.Select(static c => c.Name)];
        if (IsParameterlessOpen(operation, input) && !operations.Contains(OpenOperation, StringComparer.Ordinal))
        {
            return Guid.NewGuid();
        }
        await Check("Request", new OperationIsDeclared(operation, operations, Name()), new RequestPayloadFits(input.Length)).ConfigureAwait(true);
        var id = Guid.NewGuid();
        var requested = new AppRequested(operation, input, id);
        var next = State.Clone();
        var retained = new RetainedRequest(next.RequestSequence + 1, requested);
        next.RequestSequence = retained.Sequence;
        next.RequestRetention = [.. next.RequestRetention.TakeLast(RetainedCapacity - 1), retained];
        await Save(next, requested).ConfigureAwait(true);
        if (State.Status == AppStatus.Live
            && State.Files.Count > 0
            && services?.GetService<ISandboxRuntimeBridge>() is { } bridge)
        {
            try
            {
                if (!string.Equals(operation, OpenOperation, StringComparison.Ordinal))
                {
                    var signalDispatch = await bridge.DispatchSignalAsync(
                        BrainId(),
                        Name(),
                        operation,
                        input,
                        CancellationToken.None).ConfigureAwait(true);
                    if (signalDispatch.Handled)
                    {
                        if (!string.IsNullOrWhiteSpace(signalDispatch.Error))
                        {
                            throw new InvalidOperationException(signalDispatch.Error);
                        }

                        return id;
                    }
                }

                var payloadJson = JsonSerializer.Serialize(requested, WorkspaceJsonContext.Default.AppRequested);
                var dispatch = await bridge.DispatchSignalAsync(
                    BrainId(),
                    Name(),
                    IntoChat.Kernel.SignalAliases.Of(typeof(AppRequested)),
                    payloadJson,
                    CancellationToken.None).ConfigureAwait(true);
                if (dispatch.Handled && !string.IsNullOrWhiteSpace(dispatch.Error))
                {
                    throw new InvalidOperationException(dispatch.Error);
                }
            }
            catch (KeyNotFoundException ex)
            {
                logger.LogDebug(ex, "Sandbox app {App} is not currently deployed in worker; AppRequested recorded without live worker dispatch.", Key);
            }
        }
        return id;
    }

    internal static bool IsParameterlessOpen(string operation, string input)
        => string.Equals(operation, OpenOperation, StringComparison.Ordinal) && input.Trim() is "" or "{}" or "null" or "\"\"";

    public Task<AppSnapshot> Import(SoftwareAppPackage bundle, AppOrigin? origin = null, AppInstallReceipt? installation = null) => Installer.ImportAsync(bundle, origin, installation);
    public Task<AppSnapshot> Replace(SoftwareAppPackage bundle, AppOrigin? origin = null) => Installer.ReplaceAsync(bundle, origin);
    public Task<SoftwareAppPackage> Export() => Publisher.ExportAsync();
    public Task<AppSnapshot> Publish() => Publisher.PublishAsync();
    public Task<SoftwareAppPackage> ExportPublished() => Publisher.ExportPublishedAsync();
    public Task<SoftwareAppPackage> ExportRelease(string version, string digest) => Publisher.ExportReleaseAsync(version, digest);

    private bool IsOwnerInPerson() => Context.Caller is { } caller && caller.IsPersonInPerson(Id.Brain) && caller.IsOwnerPresent;
    private AppPublisher? CapturePublisher() => Context.Caller is { For: { } person } caller && CallerRules.ActsFor(caller) is not null ? new AppPublisher(person.Account, caller.Brain.Value) : null;
    private string Name() => IntoChat.Host.Primitives.AppRef.TryParse(Id.Brain, Key, out var app) ? app.Name : IntoChat.Host.Primitives.AppRef.TryParse(Id.Brain, Id.Key, out var alt) ? alt.Name : Id.Key;
    private string BrainId() => Id.Brain.Value;
    private async Task Reopen() { foreach (var hook in storageHooks) { await hook.OnCreated(BrainId(), Key, CancellationToken.None).ConfigureAwait(true); } }
    private static void AdvanceProgram(AppState next) { next.ProgramRevision = checked(next.ProgramRevision + 1); next.Presentation = null; }
    private void Record(AppState next) => next.History = [.. next.History.Where(h => h.Version != next.Version).TakeLast(MaxHistory - 1), new AppVersionRecord(next.Version, clock.GetUtcNow(), next.Manifest!, next.Spec, next.Files)];
    private Task Persist(AppState next) => next.ProgramRevision == State.ProgramRevision ? Save(next, new AppChanged(Name(), next.Version, next.Status)) : Save(next, new AppChanged(Name(), next.Version, next.Status), new PresentationChanged(Key, next.ProgramRevision, 0));
    private async Task<AppSnapshot> Snapshot() => Describe(State, await Connections(CancellationToken.None).ConfigureAwait(true));
    private AppSnapshot Describe(AppState state, Dictionary<string, string> connections) => new(Name(), state.Manifest ?? new("", "", [], [], []), state.Spec, new(state.Files, StringComparer.Ordinal), new(state.Settings, StringComparer.Ordinal), connections, state.Version, state.Status, [.. state.Activity], [.. state.History.Select(r => new AppVersionSummary(r.Version, r.SavedAt))], state.PublishedVersion, state.Origin, state.Edited, state.Installation, state.Presentation, state.ProgramRevision);
    private async Task ClearAndDeleteAsync()
    {
        if (IntoChat.Host.Primitives.AppRef.IsValidName(Name()))
        {
            AppSignalDispatchBarrier.ClearDeployedSignals(IntoChat.Host.Primitives.AppRef.Of(Id.Brain, Name()).Key);
        }
        await Store(Cleared).ConfigureAwait(true);
        await Publish(new AppChanged(Name(), Cleared.Version, Cleared.Status)).ConfigureAwait(true);
    }

    private async Task MigrateLegacyConnections(CancellationToken cancellationToken)
    {
        var slots = State.Manifest?.Slots ?? [];
        var legacy = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var (slot, connectionId) in State.Connections)
        {
            if (string.IsNullOrWhiteSpace(slot) || string.IsNullOrWhiteSpace(connectionId)) { continue; }
            if (ConnectionKeys.Is(connectionId)) { legacy[slot] = connectionId; continue; }
            var declared = slots.FirstOrDefault(s => string.Equals(s.Name, slot, StringComparison.Ordinal));
            if (!string.IsNullOrWhiteSpace(declared?.Connector)) { legacy[slot] = ConnectionKeys.For(BrainId(), declared.Connector, connectionId); }
        }
        if (legacy.Count == 0) { return; }
        try { if ((await Connections(cancellationToken).ConfigureAwait(true)).Count == 0) { await BindConnections(legacy, cancellationToken).ConfigureAwait(true); } }
        catch (InvalidOperationException error) { logger.LogWarning(error, "Could not import the legacy connections of app {App} into IInstalls.", Key); }
    }

    private async Task<Dictionary<string, string>> Connections(CancellationToken ct)
    {
        var connections = new Dictionary<string, string>(StringComparer.Ordinal);
        if (!Exists) { return connections; }
        var record = await Installs.Describe(AppComponentId, ct).ConfigureAwait(true);
        if (record?.Bindings is { Count: > 0 } bindings)
        {
            foreach (var (slot, key) in bindings)
            {
                if (!string.IsNullOrWhiteSpace(key)) { connections[slot] = key; }
            }
        }
        return connections;
    }

    private async Task BindConnections(IReadOnlyDictionary<string, string> connections, CancellationToken ct)
    {
        if (connections.Count == 0) { return; }
        var record = await Installs.Describe(AppComponentId, ct).ConfigureAwait(true);
        var merged = new Dictionary<string, string>(StringComparer.Ordinal);
        if (record?.Bindings is { Count: > 0 } existing)
        {
            foreach (var (slot, key) in existing) { merged[slot] = key; }
        }
        foreach (var (slot, key) in connections) { merged[slot] = key; }
        await Installs.SetBindings(AppComponentId, merged, ct).ConfigureAwait(true);
    }

    private async Task ForgetConnections(CancellationToken ct)
    {
        if (await Installs.Describe(AppComponentId, ct).ConfigureAwait(true) is not { Bindings.Count: > 0 }) { return; }
        await Installs.SetBindings(AppComponentId, new Dictionary<string, string>(StringComparer.Ordinal), ct).ConfigureAwait(true);
    }
}
