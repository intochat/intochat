using DigitalBrain;
using DigitalBrain.Access;
using DigitalBrain.Capabilities.Connections;
using DigitalBrain.Capabilities.Connections.Requests;
using DigitalBrain.Components;
using DigitalBrain.Confirmation;
using DigitalBrain.Runtime.Orleans.Hosting;
using DigitalBrain.Units;
using IntoChat.OS.Host.Kernel;
using IntoChat.OS.Host.Primitives;
using IntoChat.OS.Modules.Apps.Rules;
using IntoChat.OS.Modules.Apps.Signals;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace IntoChat.OS.Modules.Apps;

[DigitalBrain.Neurons.Neuron(AppGrainType.Name, State = "app2")]
internal sealed partial class AppNeuron(
    TimeProvider clock,
    IOptions<AppsOptions> options,
    IEnumerable<IAppStorageHook> storageHooks,
    ILogger<AppNeuron> logger,
    IMarketplace? marketplace = null,
    IHostedAppTypes? hostedAppTypes = null,
    IServiceProvider? services = null)
    : DigitalBrain.Neurons.Neuron<AppState>, IApp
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
    private EdgeAuthority? Edge => services?.GetService<EdgeAuthority>();
    private IInstalls Installs => Get<IInstalls>(new DigitalBrain.NeuronId(Id.Brain, "synapse.installs", "default"));
    private IConfirmationRequests? Confirmations => Context.ClassOf(IConfirmationRequests.Of(Id.Brain).Type) is not null ? Brain.Get<IConfirmationRequests>(IConfirmations.ConfirmationsNeuronKey) : null;
    private IConnectionRequests? ConnectionCatalog => Context.ClassOf("integrations.accounts") is not null ? Brain.Get<IConnectionRequests>("main") : null;
    private bool Exists => State.Manifest is not null;
    private string Key => Id.FullKey();
    private ComponentId AppComponentId => new("app." + Name());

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
        IsOwnerInPerson, CapturePublisher, () => Marketplace, () => Edge, () => Confirmations, Check,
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
            await Context.Wires.Ensure<ConfirmationResolved>(IConfirmationRequests.Of(Id.Brain)).ConfigureAwait(true);
        }
        if (State.Manifest is null || State.Refused is not null) { return; }
        await MigrateLegacyConnections(cancellationToken).ConfigureAwait(true);
        if (AppInstallationCollaborator.HasProgram(State)) { Defer(Installer.RestoreAsync); }
    }

    public Task<AppSnapshot> Read() => Snapshot();
    public Task<AppSnapshot> Create(AppManifest manifest, string spec) => Lifecycle.CreateAsync(manifest, spec);
    internal Task<AppSnapshot> SaveSpec(string spec, Guid operationId) => Lifecycle.SaveSpecAsync(spec, operationId);
    internal Task<AppSnapshot> SaveManifest(AppManifest manifest, Guid operationId) => Lifecycle.SaveManifestAsync(manifest, operationId);
    public Task<AppSnapshot> Configure(Dictionary<string, string> settings, Dictionary<string, string> connections) => Lifecycle.ConfigureAsync(settings, connections);

    [DigitalBrain.Neurons.On]
    public Task OnConfirmationResolved(ConfirmationResolved resolved)
    {
        ArgumentNullException.ThrowIfNull(resolved);
        return Lifecycle.OnConfirmationResolvedAsync(resolved);
    }

    public Task<AppSnapshot> Rollback(string version) => Lifecycle.RollbackAsync(version);
    public Task<AppSnapshot> BeginBuild(string? instruction) => Lifecycle.BeginBuildAsync(instruction);
    public Task<Guid> CurrentBuildAttempt() => Task.FromResult(State.BuildAttempt);
    internal string BuildFlowKey(Guid attempt) => $"{Name()}-{attempt:N}";
    internal Task<string?> BuildFlow() => Task.FromResult(State.BuildFlowId);
    internal Task Progress(string state, string detail) => Lifecycle.ProgressAsync(state, detail);
    public Task<AppSnapshot> CompleteUnitBuild(Guid attempt, string hash, InstallStatus status, string sentence) => Lifecycle.CompleteUnitBuildAsync(attempt, hash, status, sentence);
    internal Task<AppSnapshot> CompleteBuild(Guid attempt, Dictionary<string, string>? files, string? error, AppManifest? manifest = null) => Lifecycle.CompleteBuildAsync(attempt, files, error, manifest);

    public async Task Delete()
    {
        if (State.Manifest is null) { return; }
        await Installs.Uninstall(AppComponentId.Value).ConfigureAwait(true);
        await Lifecycle.DeleteAsync().ConfigureAwait(true);
    }

    public Task<Guid> Emit(string signal, string args) => Request(signal, args);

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
        await Save(next, new AppRequested(operation, input, id)).ConfigureAwait(true);
        return id;
    }

    internal static bool IsParameterlessOpen(string operation, string input)
        => string.Equals(operation, OpenOperation, StringComparison.Ordinal) && input.Trim() is "" or "{}" or "null" or "\"\"";

    public Task<AppSnapshot> Import(AppBundle bundle, AppOrigin? origin = null, AppInstallReceipt? installation = null) => Installer.ImportAsync(bundle, origin, installation);
    public Task<AppSnapshot> Replace(AppBundle bundle, AppOrigin? origin = null) => Installer.ReplaceAsync(bundle, origin);
    public Task<AppBundle> Export() => Publisher.ExportAsync();
    public Task<AppSnapshot> Publish() => Publisher.PublishAsync();
    public Task<AppBundle> ExportPublished() => Publisher.ExportPublishedAsync();
    public Task<AppBundle> ExportRelease(string version, string digest) => Publisher.ExportReleaseAsync(version, digest);

    private bool IsOwnerInPerson() => Context.Caller is { } caller && caller.IsPersonInPerson(Id.Brain) && caller.IsOwnerPresent;
    private AppPublisher? CapturePublisher() => Context.Caller is { For: { } person } caller && CallerRules.ActsFor(caller) is not null ? new AppPublisher(person.Account, caller.Brain.Value) : null;
    private string Name() => IntoChat.OS.Host.Primitives.AppRef.TryParse(Id.Brain, Key, out var app) ? app.Name : IntoChat.OS.Host.Primitives.AppRef.TryParse(Id.Brain, Id.Key, out var alt) ? alt.Name : Id.Key;
    private string BrainId() => Id.Brain.Value;
    private async Task Reopen() { foreach (var hook in storageHooks) { await hook.OnCreated(BrainId(), Key, CancellationToken.None).ConfigureAwait(true); } }
    private static void AdvanceProgram(AppState next) { next.ProgramRevision = checked(next.ProgramRevision + 1); next.Presentation = null; }
    private void Record(AppState next) => next.History = [.. next.History.Where(h => h.Version != next.Version).TakeLast(MaxHistory - 1), new AppVersionRecord(next.Version, clock.GetUtcNow(), next.Manifest!, next.Spec, next.Files)];
    private Task Persist(AppState next) => next.ProgramRevision == State.ProgramRevision ? Save(next, new AppChanged(Name(), next.Version, next.Status)) : Save(next, new AppChanged(Name(), next.Version, next.Status), new PresentationChanged(Key, next.ProgramRevision, 0));
    private async Task<AppSnapshot> Snapshot() => Describe(State, await Connections(CancellationToken.None).ConfigureAwait(true));
    private AppSnapshot Describe(AppState state, Dictionary<string, string> connections) => new(Name(), state.Manifest ?? new("", "", [], [], []), state.Spec, new(state.Files, StringComparer.Ordinal), new(state.Settings, StringComparer.Ordinal), connections, state.Version, state.Status, [.. state.Activity], [.. state.History.Select(r => new AppVersionSummary(r.Version, r.SavedAt))], state.PublishedVersion, state.Origin, state.Edited, state.Installation, state.Presentation, state.ProgramRevision);
    private async Task ClearAndDeleteAsync() { await Store(Cleared).ConfigureAwait(true); await Publish(new AppChanged(Name(), Cleared.Version, Cleared.Status)).ConfigureAwait(true); }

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
        var record = await Installs.Describe(AppComponentId.Value, ct).ConfigureAwait(true);
        foreach (var binding in record?.Typed ?? [])
        {
            if (binding.Target is BindingTarget.Connection { ConnectionKey: { Length: > 0 } key }) { connections[binding.Slot] = key; }
        }
        return connections;
    }

    private async Task BindConnections(IReadOnlyDictionary<string, string> connections, CancellationToken ct)
    {
        if (connections.Count == 0) { return; }
        var record = await Installs.Describe(AppComponentId.Value, ct).ConfigureAwait(true);
        Binding[] bindings = [.. (record?.Typed ?? []).Where(b => !connections.ContainsKey(b.Slot)), .. connections.Select(p => new Binding(p.Key, new BindingTarget.Connection(p.Value)))];
        await Installs.BindComponent(AppComponentId, bindings, ct).ConfigureAwait(true);
    }

    private async Task ForgetConnections(CancellationToken ct)
    {
        if (await Installs.Describe(AppComponentId.Value, ct).ConfigureAwait(true) is not { Typed: { Length: > 0 } typed }) { return; }
        var kept = typed.Where(static b => b.Target is not BindingTarget.Connection).ToArray();
        if (kept.Length != typed.Length) { await Installs.BindComponent(AppComponentId, kept, ct).ConfigureAwait(true); }
    }
}
