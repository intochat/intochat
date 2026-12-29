using IntoChat.Sdk.Sandbox.Apps;
using IntoChat.Sdk.Sandbox.Host;
using IntoChat.Sdk.Sandbox.Install;
using IntoChat.Sdk.Tools.Confirmation;
using IntoChat.Sdk.UI.Screens;
using IntoChat.Sdk.UI.Signals;
using IntoChat.Software.Marketplace.Runtime.Workspace.Apps;
using IntoChat.Software.Marketplace.Runtime.Workspace.Marketplace;

namespace IntoChat.Software.Marketplace.Runtime.Workspace.Apps;

internal sealed partial class App
{
    public async Task<AppSnapshot> Create(SoftwareScreenSpec manifest, string spec)
    {
        ArgumentNullException.ThrowIfNull(manifest);
        await this.Check("Create", new AppNameIsFree(Name(), State.Manifest)).ConfigureAwait(true);
        var validated = manifest.Validated();
        await CheckAgentHandleUniqueAsync(validated.Agent?.Handle).ConfigureAwait(true);
        var next = State.Clone();
        next.Manifest = validated;
        next.BrainScopeId = BrainId();
        next.PublisherSource = CapturePublisher();
        next.Spec = spec ?? string.Empty;
        next.Settings = validated.Settings.ToDictionary(s => s.Name, s => s.Default ?? string.Empty, StringComparer.Ordinal);
        next.Version = "0.1.0";
        next.Status = validated.Agent is not null && next.FileEntries.Length == 0 ? AppStatus.Live : AppStatus.Drafted;
        await ForgetConnections(CancellationToken.None).ConfigureAwait(true);
        foreach (var hook in storageHooks) { await hook.OnCreated(BrainId(), Key, CancellationToken.None).ConfigureAwait(true); }
        Record(next);
        await Persist(next).ConfigureAwait(true);
        await DeployAsync().ConfigureAwait(true);
        return await Snapshot().ConfigureAwait(true);
    }

    internal async Task<AppSnapshot> SaveSpec(string spec, Guid operationId)
    {
        await this.Check("SaveSpec", new AppExists(Name(), State.Manifest)).ConfigureAwait(true);
        ArgumentException.ThrowIfNullOrWhiteSpace(spec);
        if (State.HasReceipt(operationId)) { return await Snapshot().ConfigureAwait(true); }
        var next = State.Clone();
        next.Edited = true;
        next.Spec = spec;
        next.Version = Bump(next.Version, minor: true);
        Record(next);
        AddReceipt(next, operationId);
        await Persist(next).ConfigureAwait(true);
        return await Snapshot().ConfigureAwait(true);
    }

    internal async Task<AppSnapshot> SaveManifest(SoftwareScreenSpec manifest, Guid operationId)
    {
        await this.Check("SaveManifest", new AppExists(Name(), State.Manifest)).ConfigureAwait(true);
        ArgumentNullException.ThrowIfNull(manifest);
        if (State.HasReceipt(operationId)) { return await Snapshot().ConfigureAwait(true); }
        var validated = manifest.Validated();
        await CheckAgentHandleUniqueAsync(validated.Agent?.Handle).ConfigureAwait(true);
        var next = State.Clone();
        next.Edited = true;
        next.Manifest = validated;
        foreach (var s in validated.Settings) { if (!next.Settings.ContainsKey(s.Name)) { next.PutSetting(s.Name, s.Default ?? string.Empty); } }
        next.Version = Bump(next.Version, minor: false);
        Record(next);
        AddReceipt(next, operationId);
        await Persist(next).ConfigureAwait(true);
        return await Snapshot().ConfigureAwait(true);
    }

    public async Task<AppSnapshot> Configure(Dictionary<string, string> settings, Dictionary<string, string> connections)
    {
        await this.Check("Configure",
            new AppExists(Name(), State.Manifest),
            new AppRecordIsUsable(Name(), State.Refused),
            new SettingsAreNotReserved(settings?.Keys ?? (IReadOnlyCollection<string>)[])).ConfigureAwait(true);
        var canonical = await ResolveChangedConnectionsAsync(State.Manifest!, connections).ConfigureAwait(true);
        if (canonical is not null) { await BindConnections(canonical, CancellationToken.None).ConfigureAwait(true); }
        var next = State.Clone();
        foreach (var (name, value) in settings ?? []) { next.PutSetting(name, value); }
        AdvanceProgram(next);
        await Persist(next).ConfigureAwait(true);
        await DeployAsync().ConfigureAwait(true);
        return await Snapshot().ConfigureAwait(true);
    }

    [IntoChat.Neurons.On]
    public async Task OnConfirmationAnswered(ConfirmationAnswered answered)
    {
        ArgumentNullException.ThrowIfNull(answered);
        var planId = answered.Answer.Id;
        var pending = State.PendingSlotBindings.FirstOrDefault(p => string.Equals(p.PlanId, planId, StringComparison.Ordinal));
        if (pending is null) { return; }
        if (answered.Answer.Approved && State.Manifest is not null && State.Refused is null)
        {
            var bindings = StringEntry.ToMap(pending.Bindings);
            await RequireSlotsRebindableAsync(bindings, CancellationToken.None).ConfigureAwait(true);
            await BindConnections(bindings, CancellationToken.None).ConfigureAwait(true);
            var next = ClearPending(State.Clone(), planId);
            AdvanceProgram(next);
            await Persist(next).ConfigureAwait(true);
            await DeployAsync().ConfigureAwait(true);
            return;
        }
        await Store(ClearPending(State.Clone(), planId)).ConfigureAwait(true);
    }

    public async Task<AppSnapshot> Rollback(string version)
    {
        string[] known = [.. State.History.Select(static item => item.Version)];
        await this.Check("Rollback",
            new AppExists(Name(), State.Manifest),
            new AppRecordIsUsable(Name(), State.Refused),
            new VersionExists(version, known)).ConfigureAwait(true);
        var record = State.History.First(item => item.Version == version);
        var next = State.Clone();
        next.Edited = true;
        next.Manifest = record.Manifest;
        next.Spec = record.Spec;
        next.Files = record.Files;
        next.Version = Bump(next.Version, minor: false);
        Record(next);
        AdvanceProgram(next);
        await Persist(next).ConfigureAwait(true);
        await DeployAsync().ConfigureAwait(true);
        return await Snapshot().ConfigureAwait(true);
    }

    public async Task Delete()
    {
        if (State.Manifest is null) { return; }
        await Installs.Uninstall(AppComponentId).ConfigureAwait(true);
        await UnpublishFromMarketplaceAsync(State.Publisher).ConfigureAwait(true);
        if (ports?.SandboxBridge is { } bridge)
        {
            await bridge.UnloadAsync(BrainId(), Name(), CancellationToken.None).ConfigureAwait(true);
        }
        if (ports?.Kernel is { } kernel) { await kernel.UnloadFeature(BrainId(), Name()).ConfigureAwait(true); }
        foreach (var hook in storageHooks) { await hook.OnRetired(State.BrainScopeId ?? string.Empty, Key, CancellationToken.None).ConfigureAwait(true); }
        await RemoveAppPrincipalAsync().ConfigureAwait(true);
        await ClearAndDeleteAsync().ConfigureAwait(true);
    }

    private async Task<Dictionary<string, string>?> ResolveChangedConnectionsAsync(
        SoftwareScreenSpec manifest, Dictionary<string, string> connections)
    {
        if (connections is not { Count: > 0 }) { return null; }
        var bound = await Connections(CancellationToken.None).ConfigureAwait(true);
        var changed = connections.Any(p => !bound.TryGetValue(p.Key, out var existing) || !string.Equals(existing, p.Value, StringComparison.Ordinal));
        if (changed && !IsOwnerInPerson())
        {
            throw new UnauthorizedAccessException("Only the brain's owner, in person, can change app connection bindings.");
        }
        var (resolved, refusal) = await ResolveSlotsAsync(manifest, connections, CancellationToken.None).ConfigureAwait(true);
        if (refusal is not null) { throw new InvalidOperationException(refusal); }
        await RequireSlotsRebindableAsync(resolved!, CancellationToken.None).ConfigureAwait(true);
        return resolved;
    }

    private async Task UnpublishFromMarketplaceAsync(string? publisher)
    {
        if (publisher is null) { return; }
        using (Edge?.Enter(Edge.Module("apps.catalog", DigitalBrain.BrainId.System("system"))))
        {
            if (await Marketplace.Read(publisher, Name()).ConfigureAwait(true) is { } listed && listed.Source.Scope() == BrainId())
            {
                await Marketplace.Remove(publisher, Name()).ConfigureAwait(true);
            }
        }
    }

    private async Task CheckAgentHandleUniqueAsync(string? handle)
    {
        var conflict = await EnsureUniqueAgentHandleAsync(handle).ConfigureAwait(true);
        if (conflict is not null) { throw new InvalidDataException(conflict); }
    }

    private static AppState ClearPending(AppState state, string planId)
    {
        state.PendingSlotBindings = [.. state.PendingSlotBindings.Where(p => !string.Equals(p.PlanId, planId, StringComparison.Ordinal))];
        return state;
    }

    private static void AddReceipt(AppState next, Guid operationId)
        => next.Receipts = [.. next.Receipts.Append(new OperationReceipt(operationId)).TakeLast(MaxReceipts)];

    private static string Bump(string version, bool minor)
    {
        var parts = version.Split('.');
        return minor ? $"{parts[0]}.{int.Parse(parts[1]) + 1}.0" : $"{parts[0]}.{parts[1]}.{int.Parse(parts[2]) + 1}";
    }
}
