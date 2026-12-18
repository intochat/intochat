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

internal sealed partial class AppNeuron
{
    private IMarketplace Marketplace => marketplace ?? services?.GetService<Orleans.IGrainFactory>()?.GetGrain<IMarketplace>(IMarketplace.Key) ?? throw new InvalidOperationException("No IGrainFactory");
    private const int MaxHistory = 3;
    private const int MaxActivity = 50;
    private const int MaxPayloadLength = 64 * 1024;
    private const int MaxReceipts = 64;
    private const int RetainedCapacity = 64;
    internal const int MaxFocus = 16;
    internal const int MaxFocusKeyLength = 512;

    private EdgeAuthority? Edge => services?.GetService<EdgeAuthority>();

    // The account and brain of the person the stamped caller acts for; none for the kernel, a module or the scheduler.
    private AppPublisher? CapturePublisher()
        => Context.Caller is { For: { } person } caller && CallerRules.ActsFor(caller) is not null
            ? new AppPublisher(person.Account, caller.Brain.Value)
            : null;

    public Task<AppSnapshot> Read() => Snapshot();

    public async Task<AppSnapshot> Create(AppManifest manifest, string spec)
    {
        ArgumentNullException.ThrowIfNull(manifest);
        await Check("Create", new AppNameIsFree(Name(), State.Manifest));
        var validated = manifest.Validated();
        await EnsureAgentHandleUniqueAsync(validated.Agent?.Handle);
        var next = State.Clone();
        next.Manifest = validated;
        next.BrainScopeId = BrainId();
        next.PublisherSource = CapturePublisher();
        next.Spec = spec ?? "";
        next.Settings = validated.Settings.ToDictionary(setting => setting.Name, setting => setting.Default ?? string.Empty, StringComparer.Ordinal);
        next.Version = "0.1.0";
        // Pure-data Rung 1 agent apps require no code build and transition directly to Live.
        next.Status = validated.Agent is not null && next.FileEntries.Length == 0 ? AppStatus.Live : AppStatus.Drafted;
        await ForgetConnections(CancellationToken.None);
        await Reopen();
        Record(next);
        await Persist(next);
        await Installer.EnsureAppPrincipalAsync();
        return await Snapshot();
    }

    internal async Task<AppSnapshot> SaveSpec(string spec, Guid operationId)
    {
        await RequireCreated("SaveSpec");
        ArgumentException.ThrowIfNullOrWhiteSpace(spec);
        if (Replayed(operationId)) { return await Snapshot(); }
        var next = State.Clone();
        next.Edited = true;
        next.Spec = spec;
        next.Version = Bump(next.Version, minor: true);
        Record(next);
        Receipt(next, operationId);
        await Persist(next);
        return await Snapshot();
    }

    internal async Task<AppSnapshot> SaveManifest(AppManifest manifest, Guid operationId)
    {
        await RequireCreated("SaveManifest");
        ArgumentNullException.ThrowIfNull(manifest);
        if (Replayed(operationId)) { return await Snapshot(); }
        var validated = manifest.Validated();
        await EnsureAgentHandleUniqueAsync(validated.Agent?.Handle);
        var next = State.Clone();
        next.Edited = true;
        next.Manifest = validated;
        // Newly declared settings get their defaults; chosen values survive.
        foreach (var setting in validated.Settings)
        { if (!next.Settings.ContainsKey(setting.Name)) { next.PutSetting(setting.Name, setting.Default ?? string.Empty); } }
        next.Version = Bump(next.Version, minor: false);
        Record(next);
        Receipt(next, operationId);
        await Persist(next);
        return await Snapshot();
    }

    private async Task EnsureAgentHandleUniqueAsync(string? handle)
    {
        if (string.IsNullOrWhiteSpace(handle))
        {
            return;
        }

        var proxies = services?.GetService<DigitalBrain.Neurons.INeuronProxies>();
        var observer = services?.GetService<DigitalBrain.Kernel.IBrainObserver>();
        if (proxies is null || observer is null)
        {
            return;
        }

        var normalized = AppAgentHandle.Normalize(handle);
        var selfName = Name();
        var skip = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { selfName };
        var others = await InstalledApps.Read(proxies, observer, BrainId(), CancellationToken.None, skipNames: skip);
        foreach (var (otherName, snapshot) in others)
        {
            if (snapshot.Manifest?.Agent?.Handle is { Length: > 0 } existingHandle
                && AppAgentHandle.TryNormalize(existingHandle, out var otherNormalized, out _)
                && string.Equals(otherNormalized, normalized, StringComparison.Ordinal))
            {
                throw new InvalidDataException(
                    $"Handle '{normalized}' is already assigned to specialist '{otherName}'. Choose a unique handle.");
            }
        }
    }

    public async Task<AppSnapshot> Configure(Dictionary<string, string> settings, Dictionary<string, string> connections)
    {
        await Check("Configure",
            new AppExists(Name(), State.Manifest),
            new AppRecordIsUsable(Name(), State.Refused),
            new SettingsAreNotReserved(settings?.Keys ?? (IReadOnlyCollection<string>)[]));

        Dictionary<string, string>? canonicalConnections = null;
        if (connections is { Count: > 0 })
        {
            var bound = await Connections(CancellationToken.None);
            var changesConnections = connections.Any(pair =>
                !bound.TryGetValue(pair.Key, out var existing)
                || !string.Equals(existing, pair.Value, StringComparison.Ordinal));
            if (changesConnections && !IsOwnerInPerson())
            {
                throw new UnauthorizedAccessException("Only the brain's owner, in person, can change app connection bindings.");
            }

            var (resolved, refusal) = await ResolveSlotBindingsAsync(State.Manifest!, connections, CancellationToken.None);
            if (refusal is not null)
            {
                throw new InvalidOperationException(refusal);
            }
            canonicalConnections = resolved;
            await RequireRebindable(canonicalConnections!, CancellationToken.None);
        }

        if (canonicalConnections is not null) { await BindConnections(canonicalConnections, CancellationToken.None); }
        var next = State.Clone();
        foreach (var (name, value) in settings ?? []) { next.PutSetting(name, value); }
        AdvanceProgram(next);
        await Persist(next);
        // The running program reads its settings from the deployment configuration, so a
        // configure hands it the whole thing again.
        await Installer.DeployAsync();
        return await Snapshot();
    }

    [DigitalBrain.Neurons.On]
    public async Task OnConfirmationResolved(ConfirmationResolved resolved)
    {
        ArgumentNullException.ThrowIfNull(resolved);
        var pending = State.PendingSlotBindings.FirstOrDefault(p => string.Equals(p.PlanId, resolved.PlanId, StringComparison.Ordinal));
        if (pending is null) { return; }

        ConfirmationResult? authoritative = null;
        if (Confirmations is not null)
        {
            authoritative = await Confirmations.Outcome(resolved.PlanId);
        }

        if (authoritative is { Approved: true, Skipped: false, Approver.IsHuman: true }
            && State.Manifest is not null
            && State.Refused is null)
        {
            var bindings = StringEntry.ToMap(pending.Bindings);
            await RequireRebindable(bindings, CancellationToken.None);
            await ApplySlotBindingsAsync(bindings, pendingPlanIdToClear: resolved.PlanId, CancellationToken.None);
            return;
        }

        var cleared = State.Clone();
        cleared.PendingSlotBindings = [.. cleared.PendingSlotBindings.Where(p => !string.Equals(p.PlanId, resolved.PlanId, StringComparison.Ordinal))];
        await Store(cleared);
    }

    private async Task ApplySlotBindingsAsync(
        IReadOnlyDictionary<string, string> canonicalBindings,
        string? pendingPlanIdToClear,
        CancellationToken ct)
    {
        await BindConnections(canonicalBindings, ct);
        var next = State.Clone();
        if (pendingPlanIdToClear is not null)
        {
            next.PendingSlotBindings = [.. next.PendingSlotBindings.Where(p => !string.Equals(p.PlanId, pendingPlanIdToClear, StringComparison.Ordinal))];
        }
        AdvanceProgram(next);
        await Persist(next);
        await Installer.DeployAsync();
    }

    // A storage hook vetoes a binding change its data depends on, before anything changes.
    private async Task RequireRebindable(IReadOnlyDictionary<string, string> requested, CancellationToken ct)
    {
        var bound = await Connections(ct);
        foreach (var (slot, id) in requested)
        {
            if (bound.TryGetValue(slot, out var current) && string.Equals(current, id, StringComparison.Ordinal)) { continue; }
            foreach (var hook in storageHooks)
            { await hook.RequireRebindable(State.BrainScopeId ?? "", Key, slot, ct); }
        }
    }

    private async Task<(Dictionary<string, string>? Canonical, string? Refusal)> ResolveSlotBindingsAsync(
        AppManifest manifest,
        IReadOnlyDictionary<string, string> requested,
        CancellationToken ct)
    {
        var brain = BrainId();
        var canonical = new Dictionary<string, string>(requested.Count, StringComparer.Ordinal);
        ConnectionSummary[]? catalogConnections = null;
        var catalogLoaded = false;

        async Task<ConnectionSummary[]?> LoadCatalogAsync()
        {
            if (catalogLoaded) { return catalogConnections; }
            catalogLoaded = true;
            if (ConnectionCatalog is null) { return null; }
            try
            {
                catalogConnections = await ConnectionCatalog.ListConnections().WaitAsync(ct);
            }
            catch (Exception error) when (error is InvalidOperationException or DigitalBrain.Invocation.BindingException)
            {
                logger.LogDebug(
                    error, "Connection catalog unavailable while validating slot bindings for app {App}.", Key);
            }
            return catalogConnections;
        }

        foreach (var (slotName, rawTarget) in requested)
        {
            if (string.IsNullOrWhiteSpace(slotName) || string.IsNullOrWhiteSpace(rawTarget))
            {
                return (null, "Every slot binding requires a slot name and connection key.");
            }

            var slot = manifest.Slots.FirstOrDefault(s => string.Equals(s.Name, slotName, StringComparison.Ordinal));
            if (slot is null)
            {
                return (null, $"This app has no connection named {slotName}.");
            }

            var target = rawTarget.Trim();
            if (ConnectionKeys.TryParse(target, out var parsed))
            {
                if (!string.Equals(parsed.BrainId, brain, StringComparison.Ordinal))
                {
                    return (null, $"Connection '{target}' does not belong to this brain.");
                }

                var connections = await LoadCatalogAsync();
                if (connections is not null)
                {
                    var matched = connections.FirstOrDefault(c => string.Equals(c.Neuron, target, StringComparison.Ordinal));
                    if (matched is not null)
                    {
                        var satisfies = slot.Capability is { Length: > 0 } cap
                            ? AppCapabilities.Satisfies(matched.Provides, cap)
                            : string.Equals(matched.Kind, slot.Connector, StringComparison.Ordinal);
                        if (!satisfies)
                        {
                            return (null, $"Connection '{target}' does not satisfy {slot.Binds} for slot '{slot.Name}'.");
                        }
                    }
                    else if (slot.Capability is null && !string.Equals(parsed.ConnectorId, slot.Connector, StringComparison.Ordinal))
                    {
                        return (null, $"Connection '{target}' does not match connector '{slot.Connector}' for slot '{slot.Name}'.");
                    }
                }
                else if (slot.Capability is null && !string.Equals(parsed.ConnectorId, slot.Connector, StringComparison.Ordinal))
                {
                    return (null, $"Connection '{target}' does not match connector '{slot.Connector}' for slot '{slot.Name}'.");
                }

                canonical[slot.Name] = target;
                continue;
            }

            // Short connection id: resolve through the live connection catalog first, then fall back to explicit connector slots.
            var listed = await LoadCatalogAsync();
            if (listed is not null)
            {
                var matched = listed
                    .Where(c => string.Equals(c.Id, target, StringComparison.Ordinal)
                        && (slot.Capability is { Length: > 0 } cap
                            ? AppCapabilities.Satisfies(c.Provides, cap)
                            : string.Equals(c.Kind, slot.Connector, StringComparison.Ordinal)))
                    .OrderByDescending(c => string.Equals(c.Status, "connected", StringComparison.Ordinal))
                    .FirstOrDefault();
                if (matched is not null)
                {
                    canonical[slot.Name] = matched.Neuron;
                    continue;
                }
            }

            if (!string.IsNullOrWhiteSpace(slot.Connector))
            {
                canonical[slot.Name] = ConnectionKeys.For(brain, slot.Connector, target);
                continue;
            }

            return (null, $"Choose a {slot.Binds} connection for {slot.Name} using its canonical connection key.");
        }

        return (canonical, null);
    }

    public async Task<AppSnapshot> Rollback(string version)
    {
        string[] known = [.. State.History.Select(item => item.Version)];
        await Check("Rollback",
            new AppExists(Name(), State.Manifest),
            new AppRecordIsUsable(Name(), State.Refused),
            new VersionExists(version, known));
        var record = State.History.First(item => item.Version == version);
        var next = State.Clone();
        next.Edited = true;
        next.Manifest = record.Manifest;
        next.Spec = record.Spec;
        next.Files = record.Files;
        next.Version = Bump(next.Version, minor: false);
        Record(next);
        AdvanceProgram(next);
        await Persist(next);
        // Programs the target version lacks stop with the rest: one program, assigned whole.
        await Installer.DeployAsync();
        return await Snapshot();
    }

    public async Task<AppSnapshot> BeginBuild(string? instruction)
    {
        await Check("BeginBuild",
            new AppExists(Name(), State.Manifest),
            new BuilderIsIdle(State.Status, State.BuildStartedAt, TimeSpan.FromSeconds(options.Value.BuildFreshForSeconds), clock.GetUtcNow()));
        var next = State.Clone();
        next.Status = AppStatus.Building;
        next.BuildAttempt = Guid.NewGuid();
        next.BuildStartedAt = clock.GetUtcNow();
        next.BuildFlowId = BuildFlowKey(next.BuildAttempt);
        next.Activity = string.IsNullOrWhiteSpace(instruction) ? ["build started"] : ["build started: " + instruction.Trim()];
        await Persist(next);
        return await Snapshot();
    }

    private static readonly string[] LiveStates = ["working", "reading", "searching", "accepted"];

    // A turn-in-progress activity (not listening or waiting, which an idle app on a live synapse keeps) retained across a deactivation belongs to a turn that died with the process; a late
    // listener must not see it as current. Do not republish the activity; reconcile its reserved
    // presentation flags in the same durable write so the visible presence is not left running.
    // 06-08: a late listener is replayed the app's newest journalled AppActivity (the runtime's retention), so the reconciled
    // activity is journalled with the reconciled flags; live listeners hear the interruption too.
    internal Task Interrupt()
    {
        if (!Exists || State.LastActivity is not { State: var state } retained
            || !LiveStates.Contains(state, StringComparer.Ordinal))
        { return Task.CompletedTask; }
        var next = State.Clone();
        next.ActivitySequence++;
        var interrupted = retained with { State = "attention", Detail = "interrupted" };
        next.LastActivity = interrupted;
        var presentation = PresentationCollaborator.ApplyActivity(next, Key, "attention");
        return presentation is null ? Save(next, interrupted) : Save(next, interrupted, presentation);
    }

    public Task<Guid> CurrentBuildAttempt() => Task.FromResult(State.BuildAttempt);

    // The key of an attempt's build flow: the app's name and the attempt, unique per attempt and free of '/'.
    internal string BuildFlowKey(Guid attempt) => $"{Name()}-{attempt:N}";


    internal Task<string?> BuildFlow() => Task.FromResult(State.BuildFlowId);

    internal async Task Progress(string state, string detail)
    {
        // A background writer may report after deletion; activity must not recreate its app record.
        if (State.Manifest is null) { return; }
        await Check("Progress", new ActivityStateIsKnown(state ?? ""));
        detail = (detail ?? "").Trim();
        var next = State.Clone();
        var building = next.Status == AppStatus.Building && detail.Length > 0
            && next.Activity.LastOrDefault() != detail;
        if (building) { next.Activity = [.. next.Activity.TakeLast(MaxActivity - 1), detail]; }
        var activity = new AppActivity(Name(), state!, detail);
        next.ActivitySequence++;
        next.LastActivity = activity;
        var presentation = PresentationCollaborator.ApplyActivity(next, Key, state!);
        await Store(next);
        await PublishEphemeral(activity);
        if (presentation is not null)
        { await PublishEphemeral(presentation); }
    }

    public async Task<AppSnapshot> CompleteUnitBuild(Guid attempt, string hash, DigitalBrain.Units.InstallStatus status, string sentence)
    {
        if (State.Status != AppStatus.Building || attempt != State.BuildAttempt) { return await Snapshot(); }
        var next = State.Clone();
        if (status is DigitalBrain.Units.InstallStatus.Installed or DigitalBrain.Units.InstallStatus.Updated or DigitalBrain.Units.InstallStatus.Unchanged)
        {
            next.Status = AppStatus.Live;
            // The unit build is how the Creator rebuilds a refused record: it lifts the refusal.
            next.Refused = null;
            next.Activity = [.. next.Activity.TakeLast(MaxActivity - 1), $"build finished: synapse unit {hash}"];
        }
        else
        {
            // Pending: the unit is deployed but its needs wait for the person; the app stays Building until they are installed.
            var line = $"waiting for approval: {sentence}";
            if (next.Activity.LastOrDefault() == line) { return await Snapshot(); }
            next.Activity = [.. next.Activity.TakeLast(MaxActivity - 1), line];
        }
        await Persist(next);
        return await Snapshot();
    }

    internal async Task<AppSnapshot> CompleteBuild(Guid attempt, Dictionary<string, string>? files, string? error, AppManifest? manifest = null)
    {
        _ = files;
        _ = manifest;
        if (State.Status != AppStatus.Building || attempt != State.BuildAttempt) { return await Snapshot(); }
        var next = State.Clone();
        next.Status = AppStatus.Failed;
        next.Activity = [.. next.Activity.TakeLast(MaxActivity - 1), "build failed: " + (error ?? "the legacy file builder is retired; units use CompleteUnitBuild")];
        await Persist(next);
        return await Snapshot();
    }

    public async Task Delete()
    {
        if (State.Manifest is null) { return; }
        var key = Key;
        // The bindings go first: a name taken again later starts with none, and a failure here leaves the app standing.
        await Installs.Uninstall(AppComponentId.Value);
        // Only this app's own listing comes down with it.
        if (State.Publisher is { } publisher)
        {
            using (Edge?.Enter(Edge.Module("apps.catalog", DigitalBrain.BrainId.System("system"))))
            {
                if (await Marketplace.Read(publisher, Name()) is { } listed
                    && listed.Source.Scope() == BrainId())
                { await Marketplace.Remove(publisher, Name()); }
            }
        }
        // Everything the app owns goes with it: its program, then its storage.
        if (ServiceProvider?.GetService<ISandboxRuntimeBridge>() is { } bridge)
        {
            await bridge.UnloadAsync(BrainId(), Name(), CancellationToken.None).ConfigureAwait(true);
        }
        if (ServiceProvider?.GetService<IKernel>() is { } kernel) { await kernel.UnloadFeature(BrainId(), Name()); }
        foreach (var hook in storageHooks) { await hook.OnRetired(State.BrainScopeId ?? "", key, CancellationToken.None); }
        await Installer.RemoveAppPrincipalAsync();
        // Clearing the record ends the app's existence: the kernel retires the instance.
        await Clear(new AppChanged(Name(), Cleared.Version, Cleared.Status));
    }

    private async Task Reopen()
    {
        foreach (var hook in storageHooks) { await hook.OnCreated(BrainId(), Key, CancellationToken.None); }
    }

    // A view's emit is a request by another name: the same rules, judge, retention and AppRequested.
    public Task<Guid> Emit(string signal, string args) => Request(signal, args);

    public async Task<Guid> Request(string operation, string input)
    {
        await RequireCreated("Request");
        ArgumentException.ThrowIfNullOrWhiteSpace(operation);
        ArgumentNullException.ThrowIfNull(input);
        string[] operations = [.. State.Manifest!.Operations.Select(candidate => candidate.Name)];
        // A shell opens every app with a parameterless open, declared or not. Opening is idempotent: an app that declares no
        // open has nothing to react to, so the call activates it and answers without publishing a request.
        if (IsParameterlessOpen(operation, input) && !operations.Contains(OpenOperation, StringComparer.Ordinal))
        {
            return Guid.NewGuid();
        }
        await Check("Request",
            new OperationIsDeclared(operation, operations, Name()),
            new RequestPayloadFits(input.Length));
        var id = Guid.NewGuid();
        var requested = new AppRequested(operation, input, id);
        // A request is a fact for the app's synapses; it is published for whoever is watching and kept
        // for whoever subscribes later, so a synapse that starts after the request still gets it.
        var next = State.Clone();
        var retained = new RetainedRequest(next.RequestSequence + 1, requested);
        next.RequestSequence = retained.Sequence;
        next.RequestRetention = [.. next.RequestRetention.TakeLast(RetainedCapacity - 1), retained];
        await Save(next, new AppRequested(operation, input, id));
        return id;
    }

    internal const string OpenOperation = "open";

    internal static bool IsParameterlessOpen(string operation, string input)
        => string.Equals(operation, OpenOperation, StringComparison.Ordinal)
            && input.Trim() is "" or "{}" or "null" or "\"\"";

    private void Record(AppState next)
    {
        var record = new AppVersionRecord(next.Version, clock.GetUtcNow(), next.Manifest!, next.Spec, next.Files);
        // One entry per version: a version saved again replaces its entry.
        next.History = [.. next.History.Where(held => held.Version != next.Version).TakeLast(MaxHistory - 1), record];
    }

    private bool Replayed(Guid operationId) => State.HasReceipt(operationId);

    private static void Receipt(AppState next, Guid operationId)
    {
        next.Receipts = [.. next.Receipts.Append(new OperationReceipt(operationId)).TakeLast(MaxReceipts)];
    }

    private Task RequireCreated(string operation)
        => Check(operation, new AppExists(Name(), State.Manifest));

    private string Name()
        => IntoChat.OS.Host.Primitives.AppRef.TryParse(Id.Brain, Key, out var app)
            ? app.Name
            : IntoChat.OS.Host.Primitives.AppRef.TryParse(Id.Brain, Id.Key, out var alt)
                ? alt.Name
                : Id.Key;

    // The key is {brain}/apps/{name}; the brain scope is ambient in the address.
    private string BrainId() => Id.Brain.Value;

    private static string Bump(string version, bool minor)
    {
        var parts = version.Split('.');
        return minor ? $"{parts[0]}.{int.Parse(parts[1]) + 1}.0"
                     : $"{parts[0]}.{parts[1]}.{int.Parse(parts[2]) + 1}";
    }

    private static void AdvanceProgram(AppState next)
    {
        next.ProgramRevision = checked(next.ProgramRevision + 1);
        next.Presentation = null;
    }

    private Task Persist(AppState next)
    {
        return next.ProgramRevision == State.ProgramRevision
            ? Save(next, new AppChanged(Name(), next.Version, next.Status))
            : Save(next, new AppChanged(Name(), next.Version, next.Status),
                new PresentationChanged(Key, next.ProgramRevision, 0));
    }

    private async Task<AppSnapshot> Snapshot() => Describe(State, await Connections(CancellationToken.None));

    private AppSnapshot Describe(AppState state, Dictionary<string, string> connections) => new(
        Name(),
        state.Manifest ?? new("", "", [], [], []),
        state.Spec,
        new(state.Files, StringComparer.Ordinal),
        new(state.Settings, StringComparer.Ordinal),
        connections,
        state.Version,
        state.Status,
        [.. state.Activity],
        [.. state.History.Select(record => new AppVersionSummary(record.Version, record.SavedAt))],
        state.PublishedVersion,
        state.Origin,
        state.Edited,
        state.Installation,
        state.Presentation,
        state.ProgramRevision);

    public Task<AppSnapshot> Import(AppBundle bundle, AppOrigin? origin = null, AppInstallReceipt? installation = null)
        => Installer.ImportAsync(bundle, origin, installation);

    public Task<AppSnapshot> Replace(AppBundle bundle, AppOrigin? origin = null)
        => Installer.ReplaceAsync(bundle, origin);

    Task IAppRestore.Restore()
        => Installer.RestoreAsync();

    public Task<AppBundle> Export()
        => Publisher.ExportAsync();

    public Task<AppSnapshot> Publish()
        => Publisher.PublishAsync();

    public Task<AppBundle> ExportPublished()
        => Publisher.ExportPublishedAsync();

    public Task<AppBundle> ExportRelease(string version, string digest)
        => Publisher.ExportReleaseAsync(version, digest);
}
