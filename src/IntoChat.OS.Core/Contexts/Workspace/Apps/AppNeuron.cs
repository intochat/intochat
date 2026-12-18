using System.Security.Cryptography;
using System.Text;
using DigitalBrain;
using DigitalBrain.Access;
using DigitalBrain.Capabilities;
using DigitalBrain.Capabilities.Connections;
using DigitalBrain.Capabilities.Connections.Requests;
using DigitalBrain.Components;
using DigitalBrain.Confirmation;
using DigitalBrain.Rules;
using DigitalBrain.Runtime.Orleans.Capabilities;
using DigitalBrain.Runtime.Orleans.Hosting;
using DigitalBrain.Units;
using IntoChat.OS.Modules.Apps.Rules;
using IntoChat.OS.Modules.Apps.Signals;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using PresentationCollaborator = IntoChat.OS.Modules.Apps.Presentations.AppPresentation;
using IntoChat.OS.Host.Kernel;

namespace IntoChat.OS.Modules.Apps;

// The app: the only durable thing in the module. Manifest, spec, files, connections,
// semver history, status and activity all live here; the Builder is a cache that writes
// its results back in.
// A plain neuron (06-08) with the persisted AppState ("app2", clean break R4-24). Delete clears the record; until the next save
// the app then reads as never created (the DigitalBrain base keeps the last state in memory, so the cleared view is held here).
[DigitalBrain.Neurons.Neuron(IntoChat.OS.Host.Primitives.AppGrainType.Name, State = "app2")]
internal sealed partial class AppNeuron(
    TimeProvider clock, IOptions<AppsOptions> options,
    IEnumerable<IAppStorageHook> storageHooks,
    ILogger<AppNeuron> logger,
    IMarketplace? marketplace = null,
    IHostedAppTypes? hostedAppTypes = null,
    IServiceProvider? services = null)
    : DigitalBrain.Neurons.Neuron<AppState>, IApp, IAppRestore
{
    private AppInstallationCollaborator? _installer;
    private AppPublicationCollaborator? _publisher;

    private AppInstallationCollaborator Installer => _installer ??= new(
        services,
        hostedAppTypes,
        logger,
        clock,
        () => State,
        Name,
        BrainId,
        () => Key,
        () => Context.Caller,
        IsOwnerInPerson,
        CapturePublisher,
        Check,
        EnsureAgentHandleUniqueAsync,
        ForgetConnections,
        Reopen,
        AdvanceProgram,
        Record,
        Persist,
        Snapshot,
        Describe,
        MaxActivity);

    private AppPublicationCollaborator Publisher => _publisher ??= new(
        clock,
        Edge,
        () => Marketplace,
        () => State,
        Name,
        BrainId,
        () => Context.Caller,
        Check,
        (next, first, second) => Save(next, first, second),
        Snapshot);

    private bool IsOwnerInPerson()
        => Context.Caller is { } caller && caller.IsPersonInPerson(Id.Brain) && caller.IsOwnerPresent;
    private IConfirmationRequests? Confirmations => Context.ClassOf(IConfirmationRequests.Of(Id.Brain).Type) is not null
        ? Brain.Get<IConfirmationRequests>(IConfirmations.ConfirmationsNeuronKey)
        : null;

    private IConnectionRequests? ConnectionCatalog => Context.ClassOf("integrations.accounts") is not null
        ? Brain.Get<IConnectionRequests>("main")
        : null;

    private IServiceProvider? ServiceProvider => services;
    private static readonly AppState Cleared = new();
    // Whether the app has a record: created apps always carry a manifest.
    private bool Exists => State.Manifest is not null;
    // The os full key "{brain}/apps/{name}" the app was addressed by as a grain.
    private string Key => Id.FullKey();
    // The component id this app's typed bindings are recorded under in IInstalls.
    private ComponentId AppComponentId => new("app." + Name());

    // Every activation reconciles an interrupted turn, then queues the program's restore as its own turn.
    protected override async Task OnActivate(CancellationToken cancellationToken)
    {
        await MigrateLegacyPrincipal();
        await Interrupt();
        if (Confirmations is not null)
        {
            await Context.Wires.Ensure<ConfirmationResolved>(IConfirmationRequests.Of(Id.Brain));
        }
        if (State.Manifest is null || State.Refused is not null) { return; }
        if (await RefuseLegacy()) { return; }
        await MigrateLegacyConnections(cancellationToken);
        if (AppInstallationCollaborator.HasProgram(State)) { Defer(() => Get<IAppRestore>(Id).Restore()); }
    }

    // A record stored before 0.18 is read from its raw JSON (the typed state has already dropped the retired fields) and refused:
    // Failed, one activity line, nothing deployed. Whatever goes wrong here is logged, never thrown at the first caller.
    private async Task<bool> RefuseLegacy()
    {
        try
        {
            var markers = LegacyAppRecord.DetectMarkers(State);
            if (markers.Length == 0) { return false; }
            var next = State.Clone();
            LegacyAppRecord.Cleanse(next);
            // A shipped app the host loads (ino, desktop, creator...) is not rebuilt by the Creator: its program is the host's compiled
            // type, so the pre-0.18 leftovers are stripped and the record stays usable.
            var hosted = hostedAppTypes ?? services?.GetService<IHostedAppTypes>();
            if (hosted is not null && hosted.IsHostLoaded(Name()))
            {
                logger.LogInformation(
                    "App {App} carried pre-0.18 leftovers ({Markers}); stripped, the host-loaded program stands.", Key, string.Join(", ", markers));
                await Persist(next);
                return false;
            }
            logger.LogWarning(
                "App {App} is a pre-0.18 record ({Markers}); it is refused and must be rebuilt.", Key, string.Join(", ", markers));
            // The refusal is durable: the program files and settings are stripped (nothing deploys or retries) and Refused names why, so
            // the activity line below is written once, not once per activation. A rebuild (Import or CompleteBuild) clears Refused.
            next.Refused = string.Join(", ", markers);
            next.Status = AppStatus.Failed;
            next.Activity = [.. next.Activity.TakeLast(MaxActivity - 1), LegacyAppRecord.Refusal];
            await Persist(next);
            return true;
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            logger.LogError(error, "Could not check app {App} for a pre-0.18 record.", Key);
            return false;
        }
    }

    // The one-time v1 migration of the stored caller into the publisher source (owner decision 1, 17 Nov).
    private async Task MigrateLegacyPrincipal()
    {
        if (State.LegacyPrincipal is null) { return; }
        var next = State.Clone();
        if (next.MigrateLegacyPrincipal()) { await Store(next); }
    }

    // IInstalls is the one ledger of this app's slot bindings; the runtime resolves the app's slots from the same record.
    private IInstalls Installs => Get<IInstalls>(new DigitalBrain.NeuronId(Id.Brain, "synapse.installs", "default"));

    // The one-time import of the legacy AppState.Connections (kept only to be read here) while IInstalls holds no connection of the app.
    // A failure is logged, never thrown at the first caller; the field stays, so the next activation imports it.
    private async Task MigrateLegacyConnections(CancellationToken cancellationToken)
    {
        var legacy = LegacyConnections(State);
        if (legacy.Count == 0) { return; }
        try
        {
            if ((await Connections(cancellationToken)).Count > 0) { return; }
            await BindConnections(legacy, cancellationToken);
        }
        catch (InvalidOperationException error)
        {
            logger.LogWarning(
                error, "Could not import the legacy connections of app {App} into IInstalls.", Key);
        }
    }

    // The legacy map held either connection keys or short ids of the slot's declared connector.
    private Dictionary<string, string> LegacyConnections(AppState state)
    {
        var slots = state.Manifest?.Slots ?? [];
        var result = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var (slot, connectionId) in state.Connections)
        {
            if (string.IsNullOrWhiteSpace(slot) || string.IsNullOrWhiteSpace(connectionId)) { continue; }
            if (ConnectionKeys.Is(connectionId)) { result[slot] = connectionId; continue; }
            var declared = slots.FirstOrDefault(s => string.Equals(s.Name, slot, StringComparison.Ordinal));
            if (!string.IsNullOrWhiteSpace(declared?.Connector)) { result[slot] = ConnectionKeys.For(BrainId(), declared.Connector, connectionId); }
        }
        return result;
    }

    // The app's slot -> connection key bindings, as IInstalls records them.
    private async Task<Dictionary<string, string>> Connections(CancellationToken ct)
    {
        var connections = new Dictionary<string, string>(StringComparer.Ordinal);
        if (!Exists) { return connections; }
        var record = await Installs.Describe(AppComponentId.Value, ct);
        foreach (var binding in record?.Typed ?? [])
        {
            if (binding.Target is BindingTarget.Connection { ConnectionKey: { Length: > 0 } key }) { connections[binding.Slot] = key; }
        }
        return connections;
    }

    // Records connection bindings in IInstalls, replacing those slots and keeping every other typed binding of the app.
    // It runs before the app's own save, so a ledger failure refuses the call instead of leaving the two out of step.
    private async Task BindConnections(IReadOnlyDictionary<string, string> connections, CancellationToken ct)
    {
        if (connections.Count == 0) { return; }
        var record = await Installs.Describe(AppComponentId.Value, ct);
        Binding[] bindings =
        [
            .. (record?.Typed ?? []).Where(binding => !connections.ContainsKey(binding.Slot)),
            .. connections.Select(pair => new Binding(pair.Key, new BindingTarget.Connection(pair.Value))),
        ];
        await Installs.BindComponent(AppComponentId, bindings, ct);
    }

    // A name taken afresh starts with no connections: a record left by an app deleted before Delete cleared it loses its connection slots.
    private async Task ForgetConnections(CancellationToken ct)
    {
        if (await Installs.Describe(AppComponentId.Value, ct) is not { Typed: { Length: > 0 } typed }) { return; }
        var kept = typed.Where(binding => binding.Target is not BindingTarget.Connection).ToArray();
        if (kept.Length != typed.Length) { await Installs.BindComponent(AppComponentId, kept, ct); }
    }

    private Task Save(AppState next, DigitalBrain.Signal first, DigitalBrain.Signal second, DigitalBrain.Signal third) => base.Save(next, [first, second, third]);

    // Deleting the record ends the app's existence (the kernel retires the instance), then says so.
    private async Task Clear(DigitalBrain.Signal changed)
    {
        await Store(Cleared);
        _ = Cleared;
        await Publish(changed);
    }

    // The platform-wide Marketplace is a native Orleans grain outside every brain.
}
