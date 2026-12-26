using IntoChat.Software.Marketplace.Contracts.Marketplace;
using IntoChat.Sdk.Sandbox.Apps;
using IntoChat.Access;
using IntoChat.Sdk.Identity;
using IntoChat.Sdk.Identity.Access;
using IntoChat.Sdk.Identity.Friends;
using IntoChat.Invocation;
using IntoChat.Sdk.Identity.Keys;
using IntoChat.Sdk.Identity.Relay;
using IntoChat.Neurons;
using Microsoft.Extensions.DependencyInjection;
using IntoChat.Sdk.Connectors.Connections;
using IntoChat.Sdk.Orleans;
using IntoChat.Host.Kernel;
using IntoChat.Sdk.Orleans.Runtime;
using IntoChat.Sdk.Sandbox.Hosting;
using IntoChat.Sdk.Sandbox.Primitives;
using IntoChat.Sdk.Storage;
using IntoChat.Software.Marketplace;
using IntoChat.Software.Marketplace.Runtime.Shell;
using IntoChat.Software.Marketplace.Runtime.Workspace.Apps;
using IntoChat.Software.Marketplace.Runtime.Workspace.Friends;
using IntoChat.Software.Marketplace.Runtime.Workspace.Marketplace;
using IntoChat.Sdk.Sandbox.Signals;
using IntoChat.Sdk.Sandbox.Host;
using IntoChat.Sdk.Sandbox.Install;
using IntoChat.Sdk.UI.Synapses;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Orleans;
using Orleans.Runtime;

namespace IntoChat.Software.Marketplace.Runtime.Workspace.Apps;

[GrainType(AppGrainType.Name)]
internal sealed partial class App(
    [PersistentState("app2", "brain-state")] IPersistentState<AppState> state,
    TimeProvider clock,
    IOptions<AppsOptions> options,
    IEnumerable<IAppStorageHook> storageHooks,
    ILogger<App> logger,
    AppRuntimePorts? ports = null)
    : Neuron<AppState>(state), IApp
{
    private const int MaxHistory = 3;
    internal const int MaxActivity = 50;
    internal const int MaxReceipts = 64;
    private const int RetainedCapacity = 64;
    internal const int MaxFocus = 16;
    internal const int MaxFocusKeyLength = 512;
    internal const string OpenOperation = "open";
    private static readonly AppState Cleared = new();

    private IMarketplace Marketplace => ports?.Marketplace
        ?? ports?.GrainFactory?.GetGrain<IMarketplace>(IMarketplace.Key)
        ?? throw new InvalidOperationException("No IGrainFactory");

    private CallerAuthority? Edge => ports?.CallerAuthority;
    private IInstalls Installs => Services.GetRequiredService<INeuronProxies>().Get<IInstalls>(new NeuronId(Id.Brain, "synapse.installs", "default"));
    private IConnectionRequests? ConnectionCatalog => this.HasContract("integrations.accounts") ? Services.GetRequiredService<IGrainBrainResolver>().ResolveBrain(Id.Brain).Get<IConnectionRequests>("main") : null;
    private bool Exists => State.Manifest is not null;
    private string Key => Id.FullKey();
    private string AppComponentId => "app." + Name();

    public override async Task OnActivateAsync(CancellationToken cancellationToken)
    {
        await InterruptAsync().ConfigureAwait(true);
        if (State.Manifest is null || State.Refused is not null) { return; }
        await MigrateLegacyConnections(cancellationToken).ConfigureAwait(true);
        if (HasProgram(State)) { _ = RestoreAsync(); }
    }

    public Task<AppSnapshot> Read() => Snapshot();

    public async Task<Guid> Emit(string signal, string args)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(signal);
        ArgumentNullException.ThrowIfNull(args);
        await this.Check("Emit", new AppExists(Name(), State.Manifest), new RequestPayloadFits(args.Length)).ConfigureAwait(true);
        if (State.Status == AppStatus.Live
            && State.Files.Count > 0
            && ports?.SandboxBridge is { } bridge)
        {
            var brainId = BrainId();
            var appName = Name();
            var appRefKey = IntoChat.Sdk.Sandbox.Primitives.AppRef.TryParse(Id.Brain, Key, out var parsedApp)
                ? parsedApp.Key
                : IntoChat.Sdk.Sandbox.Primitives.AppRef.Of(Id.Brain, appName).Key;
            string[] operations = [.. State.Manifest!.Operations.Select(static c => c.Name)];
            var isDeclaredOperation = operations.Contains(signal, StringComparer.Ordinal)
                || (IsParameterlessOpen(signal, args) && !operations.Contains(OpenOperation, StringComparer.Ordinal));
            var extracted = TryExtractPackage(appName, State, logger);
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
        await this.Check("Request", new AppExists(Name(), State.Manifest)).ConfigureAwait(true);
        ArgumentException.ThrowIfNullOrWhiteSpace(operation);
        ArgumentNullException.ThrowIfNull(input);
        string[] operations = [.. State.Manifest!.Operations.Select(static c => c.Name)];
        if (IsParameterlessOpen(operation, input) && !operations.Contains(OpenOperation, StringComparer.Ordinal))
        {
            return Guid.NewGuid();
        }
        await this.Check("Request", new OperationIsDeclared(operation, operations, Name()), new RequestPayloadFits(input.Length)).ConfigureAwait(true);
        var id = Guid.NewGuid();
        var requested = new AppRequested(operation, input, id);
        var next = State.Clone();
        var retained = new RetainedRequest(next.RequestSequence + 1, requested);
        next.RequestSequence = retained.Sequence;
        next.RequestRetention = [.. next.RequestRetention.TakeLast(RetainedCapacity - 1), retained];
        await Save(next, requested).ConfigureAwait(true);
        await TryDispatchSandboxRequestAsync(operation, input, requested).ConfigureAwait(true);
        return id;
    }

    private async Task TryDispatchSandboxRequestAsync(string operation, string input, AppRequested requested)
    {
        if (State.Status != AppStatus.Live || State.Files.Count == 0 || ports?.SandboxBridge is not { } bridge) { return; }
        try
        {
            if (!string.Equals(operation, OpenOperation, StringComparison.Ordinal))
            {
                var signalDispatch = await bridge.DispatchSignalAsync(BrainId(), Name(), operation, input, CancellationToken.None).ConfigureAwait(true);
                if (signalDispatch.Handled)
                {
                    if (!string.IsNullOrWhiteSpace(signalDispatch.Error)) { throw new InvalidOperationException(signalDispatch.Error); }
                    return;
                }
            }

            var payloadJson = JsonSerializer.Serialize(requested, WorkspaceJsonContext.Default.AppRequested);
            var dispatch = await bridge.DispatchSignalAsync(BrainId(), Name(), "apps.app-requested", payloadJson, CancellationToken.None).ConfigureAwait(true);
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

    internal static bool IsParameterlessOpen(string operation, string input)
        => string.Equals(operation, OpenOperation, StringComparison.Ordinal) && input.Trim() is "" or "{}" or "null" or "\"\"";

    private bool IsOwnerInPerson() => this.Caller is { } caller && caller.IsPersonInPerson(Id.Brain) && caller.IsOwnerPresent;
    private AppPublisher? CapturePublisher() => this.Caller is { For: { } person } caller && CallerRules.ActsFor(caller) is not null ? new AppPublisher(person.Account, caller.Brain.Value) : null;
    private string Name() => IntoChat.Sdk.Sandbox.Primitives.AppRef.TryParse(Id.Brain, Key, out var app) ? app.Name : IntoChat.Sdk.Sandbox.Primitives.AppRef.TryParse(Id.Brain, Id.Key, out var alt) ? alt.Name : Id.Key;
    private string BrainId() => Id.Brain.Value;
    private async Task Reopen() { foreach (var hook in storageHooks) { await hook.OnCreated(BrainId(), Key, CancellationToken.None).ConfigureAwait(true); } }
    private static void AdvanceProgram(AppState next) { next.ProgramRevision = checked(next.ProgramRevision + 1); next.Presentation = null; }
    private void Record(AppState next) => next.History = [.. next.History.Where(h => h.Version != next.Version).TakeLast(MaxHistory - 1), new AppVersionRecord(next.Version, clock.GetUtcNow(), next.Manifest!, next.Spec, next.Files)];
    private Task Persist(AppState next) => next.ProgramRevision == State.ProgramRevision ? Save(next, new AppChanged(Name(), next.Version, next.Status)) : Save(next, new AppChanged(Name(), next.Version, next.Status), new PresentationChanged(Key, next.ProgramRevision, 0));
    private async Task<AppSnapshot> Snapshot() => Describe(State, await Connections(CancellationToken.None).ConfigureAwait(true));
    private AppSnapshot Describe(AppState state, Dictionary<string, string> connections) => new(Name(), state.Manifest ?? new("", "", [], [], []), state.Spec, new(state.Files, StringComparer.Ordinal), new(state.Settings, StringComparer.Ordinal), connections, state.Version, state.Status, [.. state.Activity], [.. state.History.Select(r => new AppVersionSummary(r.Version, r.SavedAt))], state.PublishedVersion, state.Origin, state.Edited, state.Installation, state.Presentation, state.ProgramRevision);

    private async Task ClearAndDeleteAsync()
    {
        if (IntoChat.Sdk.Sandbox.Primitives.AppRef.IsValidName(Name()))
        {
            AppSignalDispatchBarrier.ClearDeployedSignals(IntoChat.Sdk.Sandbox.Primitives.AppRef.Of(Id.Brain, Name()).Key);
        }
        await Store(Cleared).ConfigureAwait(true);
        await Emit(new AppChanged(Name(), Cleared.Version, Cleared.Status)).ConfigureAwait(true);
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
