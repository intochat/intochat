using DigitalBrain;
using DigitalBrain.Access;
using DigitalBrain.Confirmation;
using DigitalBrain.Rules;
using DigitalBrain.Runtime.Orleans.Hosting;
using DigitalBrain.Units;
using IntoChat.OS.Host.Kernel;
using IntoChat.OS.Modules.Apps.Rules;
using IntoChat.OS.Modules.Apps.Signals;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using PresentationCollaborator = IntoChat.OS.Modules.Apps.Presentations.AppPresentation;

namespace IntoChat.OS.Modules.Apps;

internal sealed class AppLifecycleService(
    TimeProvider clock,
    IOptions<AppsOptions> options,
    IEnumerable<IAppStorageHook> storageHooks,
    IServiceProvider? services,
    AppSlotBindingService slots,
    AppInstallationCollaborator installer,
    Func<AppState> readState,
    Func<string> appName,
    Func<string> brainId,
    Func<string> fullKey,
    Func<bool> isOwnerInPerson,
    Func<AppPublisher?> capturePublisher,
    Func<IMarketplace> marketplace,
    Func<EdgeAuthority?> edge,
    Func<IConfirmationRequests?> confirmations,
    Func<string, Rule[], Task> checkRules,
    Func<AppState, Task> persist,
    Func<AppState, Task> store,
    Func<AppState, Signal, Task> saveOne,
    Func<AppState, Signal, Signal, Task> saveTwo,
    Func<Signal, Task> publishEphemeral,
    Func<CancellationToken, Task<Dictionary<string, string>>> readConnections,
    Func<IReadOnlyDictionary<string, string>, CancellationToken, Task> bindConnections,
    Func<CancellationToken, Task> forgetConnections,
    Func<Task> clearAndRetire,
    Func<Task<AppSnapshot>> snapshot,
    Action<AppState> advanceProgram,
    Action<AppState> recordVersion)
{
    private readonly AppBuildService _builds = new(
        clock, options, readState, appName, fullKey, checkRules, persist, store, saveOne, saveTwo, publishEphemeral, snapshot);

    public async Task<AppSnapshot> CreateAsync(AppManifest manifest, string spec)
    {
        ArgumentNullException.ThrowIfNull(manifest);
        await checkRules("Create", [new AppNameIsFree(appName(), readState().Manifest)]).ConfigureAwait(true);
        var validated = manifest.Validated();
        await CheckAgentHandleUniqueAsync(validated.Agent?.Handle).ConfigureAwait(true);
        var next = readState().Clone();
        next.Manifest = validated;
        next.BrainScopeId = brainId();
        next.PublisherSource = capturePublisher();
        next.Spec = spec ?? string.Empty;
        next.Settings = validated.Settings.ToDictionary(s => s.Name, s => s.Default ?? string.Empty, StringComparer.Ordinal);
        next.Version = "0.1.0";
        next.Status = validated.Agent is not null && next.FileEntries.Length == 0 ? AppStatus.Live : AppStatus.Drafted;
        await forgetConnections(CancellationToken.None).ConfigureAwait(true);
        foreach (var hook in storageHooks) { await hook.OnCreated(brainId(), fullKey(), CancellationToken.None).ConfigureAwait(true); }
        recordVersion(next);
        await persist(next).ConfigureAwait(true);
        await installer.DeployAsync().ConfigureAwait(true);
        return await snapshot().ConfigureAwait(true);
    }

    public async Task<AppSnapshot> SaveSpecAsync(string spec, Guid operationId)
    {
        await checkRules("SaveSpec", [new AppExists(appName(), readState().Manifest)]).ConfigureAwait(true);
        ArgumentException.ThrowIfNullOrWhiteSpace(spec);
        if (readState().HasReceipt(operationId)) { return await snapshot().ConfigureAwait(true); }
        var next = readState().Clone();
        next.Edited = true;
        next.Spec = spec;
        next.Version = Bump(next.Version, minor: true);
        recordVersion(next);
        AddReceipt(next, operationId);
        await persist(next).ConfigureAwait(true);
        return await snapshot().ConfigureAwait(true);
    }

    public async Task<AppSnapshot> SaveManifestAsync(AppManifest manifest, Guid operationId)
    {
        await checkRules("SaveManifest", [new AppExists(appName(), readState().Manifest)]).ConfigureAwait(true);
        ArgumentNullException.ThrowIfNull(manifest);
        if (readState().HasReceipt(operationId)) { return await snapshot().ConfigureAwait(true); }
        var validated = manifest.Validated();
        await CheckAgentHandleUniqueAsync(validated.Agent?.Handle).ConfigureAwait(true);
        var next = readState().Clone();
        next.Edited = true;
        next.Manifest = validated;
        foreach (var s in validated.Settings) { if (!next.Settings.ContainsKey(s.Name)) { next.PutSetting(s.Name, s.Default ?? string.Empty); } }
        next.Version = Bump(next.Version, minor: false);
        recordVersion(next);
        AddReceipt(next, operationId);
        await persist(next).ConfigureAwait(true);
        return await snapshot().ConfigureAwait(true);
    }

    public async Task<AppSnapshot> ConfigureAsync(Dictionary<string, string> settings, Dictionary<string, string> connections)
    {
        var state = readState();
        await checkRules("Configure",
        [
            new AppExists(appName(), state.Manifest),
            new AppRecordIsUsable(appName(), state.Refused),
            new SettingsAreNotReserved(settings?.Keys ?? (IReadOnlyCollection<string>)[]),
        ]).ConfigureAwait(true);
        var canonical = await ResolveChangedConnectionsAsync(state.Manifest!, connections).ConfigureAwait(true);
        if (canonical is not null) { await bindConnections(canonical, CancellationToken.None).ConfigureAwait(true); }
        var next = state.Clone();
        foreach (var (name, value) in settings ?? []) { next.PutSetting(name, value); }
        advanceProgram(next);
        await persist(next).ConfigureAwait(true);
        await installer.DeployAsync().ConfigureAwait(true);
        return await snapshot().ConfigureAwait(true);
    }

    private async Task<Dictionary<string, string>?> ResolveChangedConnectionsAsync(
        AppManifest manifest, Dictionary<string, string> connections)
    {
        if (connections is not { Count: > 0 }) { return null; }
        var bound = await readConnections(CancellationToken.None).ConfigureAwait(true);
        var changed = connections.Any(p => !bound.TryGetValue(p.Key, out var existing) || !string.Equals(existing, p.Value, StringComparison.Ordinal));
        if (changed && !isOwnerInPerson())
        {
            throw new UnauthorizedAccessException("Only the brain's owner, in person, can change app connection bindings.");
        }
        var (resolved, refusal) = await slots.ResolveAsync(manifest, connections, CancellationToken.None).ConfigureAwait(true);
        if (refusal is not null) { throw new InvalidOperationException(refusal); }
        await slots.RequireRebindableAsync(resolved!, CancellationToken.None).ConfigureAwait(true);
        return resolved;
    }

    public async Task OnConfirmationResolvedAsync(ConfirmationResolved resolved)
    {
        var state = readState();
        var pending = state.PendingSlotBindings.FirstOrDefault(p => string.Equals(p.PlanId, resolved.PlanId, StringComparison.Ordinal));
        if (pending is null) { return; }
        var authoritative = confirmations() is { } c ? await c.Outcome(resolved.PlanId).ConfigureAwait(true) : null;
        if (authoritative is { Approved: true, Skipped: false, Approver.IsHuman: true } && state.Manifest is not null && state.Refused is null)
        {
            var bindings = StringEntry.ToMap(pending.Bindings);
            await slots.RequireRebindableAsync(bindings, CancellationToken.None).ConfigureAwait(true);
            await bindConnections(bindings, CancellationToken.None).ConfigureAwait(true);
            var next = ClearPending(state.Clone(), resolved.PlanId);
            advanceProgram(next);
            await persist(next).ConfigureAwait(true);
            await installer.DeployAsync().ConfigureAwait(true);
            return;
        }
        await store(ClearPending(state.Clone(), resolved.PlanId)).ConfigureAwait(true);
    }

    public async Task<AppSnapshot> RollbackAsync(string version)
    {
        var state = readState();
        string[] known = [.. state.History.Select(static item => item.Version)];
        await checkRules("Rollback", [new AppExists(appName(), state.Manifest), new AppRecordIsUsable(appName(), state.Refused), new VersionExists(version, known)]).ConfigureAwait(true);
        var record = state.History.First(item => item.Version == version);
        var next = state.Clone();
        next.Edited = true;
        next.Manifest = record.Manifest;
        next.Spec = record.Spec;
        next.Files = record.Files;
        next.Version = Bump(next.Version, minor: false);
        recordVersion(next);
        advanceProgram(next);
        await persist(next).ConfigureAwait(true);
        await installer.DeployAsync().ConfigureAwait(true);
        return await snapshot().ConfigureAwait(true);
    }

    public Task<AppSnapshot> BeginBuildAsync(string? instruction) => _builds.BeginBuildAsync(instruction);
    public Task InterruptAsync() => _builds.InterruptAsync();
    public Task ProgressAsync(string state, string detail) => _builds.ProgressAsync(state, detail);
    public Task<AppSnapshot> CompleteUnitBuildAsync(Guid attempt, string hash, InstallStatus status, string sentence) => _builds.CompleteUnitBuildAsync(attempt, hash, status, sentence);
    public Task<AppSnapshot> CompleteBuildAsync(Guid attempt, Dictionary<string, string>? files, string? error, AppManifest? manifest) => _builds.CompleteBuildAsync(attempt, files, error, manifest);

    public async Task DeleteAsync()
    {
        var state = readState();
        if (state.Manifest is null) { return; }
        await UnpublishFromMarketplaceAsync(state.Publisher).ConfigureAwait(true);
        if (services?.GetService<ISandboxRuntimeBridge>() is { } bridge)
        {
            await bridge.UnloadAsync(brainId(), appName(), CancellationToken.None).ConfigureAwait(true);
        }
        if (services?.GetService<IKernel>() is { } kernel) { await kernel.UnloadFeature(brainId(), appName()).ConfigureAwait(true); }
        foreach (var hook in storageHooks) { await hook.OnRetired(state.BrainScopeId ?? string.Empty, fullKey(), CancellationToken.None).ConfigureAwait(true); }
        await installer.RemoveAppPrincipalAsync().ConfigureAwait(true);
        await clearAndRetire().ConfigureAwait(true);
    }

    private async Task UnpublishFromMarketplaceAsync(string? publisher)
    {
        if (publisher is null) { return; }
        using (edge()?.Enter(edge()!.Module("apps.catalog", DigitalBrain.BrainId.System("system"))))
        {
            if (await marketplace().Read(publisher, appName()).ConfigureAwait(true) is { } listed && listed.Source.Scope() == brainId())
            {
                await marketplace().Remove(publisher, appName()).ConfigureAwait(true);
            }
        }
    }

    internal async Task CheckAgentHandleUniqueAsync(string? handle)
    {
        var conflict = await AppSlotBindingService.EnsureUniqueAgentHandleAsync(services, brainId(), appName(), handle).ConfigureAwait(true);
        if (conflict is not null) { throw new InvalidDataException(conflict); }
    }

    private static AppState ClearPending(AppState state, string planId)
    {
        state.PendingSlotBindings = [.. state.PendingSlotBindings.Where(p => !string.Equals(p.PlanId, planId, StringComparison.Ordinal))];
        return state;
    }

    private static void AddReceipt(AppState next, Guid operationId)
        => next.Receipts = [.. next.Receipts.Append(new OperationReceipt(operationId)).TakeLast(AppNeuron.MaxReceipts)];

    private static string Bump(string version, bool minor)
    {
        var parts = version.Split('.');
        return minor ? $"{parts[0]}.{int.Parse(parts[1]) + 1}.0" : $"{parts[0]}.{parts[1]}.{int.Parse(parts[2]) + 1}";
    }
}
