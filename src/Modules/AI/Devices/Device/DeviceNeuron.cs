using DigitalBrain;
using DigitalBrain.Access;
using DigitalBrain.Errors;
using DigitalBrain.Identity.Local.Machine;
using DigitalBrain.Neurons;
using IntoChat.OS.Host.Devices;
using IntoChat.OS.Modules.AI.Models;
using IntoChat.OS.Modules.Devices.Link;
using IntoChat.OS.Modules.Devices.Runtimes.LlamaCpp;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace IntoChat.OS.Modules.Devices;

[Neuron("devices.device")]
internal sealed partial class DeviceNeuron(
    MachineId thisMachine,
    IHardwareProbe hardware,
    IEnumerable<ILocalRuntime> runtimes,
    DeviceInstaller installer,
    EdgeAuthority? edge = null,
    DeviceWorker? worker = null,
    ILogger<DeviceNeuron>? logger = null,
    IOptionsMonitor<DevicesOptions>? devicesOptions = null,
    Func<string, long>? availableDiskSpaceReader = null) : Neuron<DeviceState>, IDevice, IDeviceInstallReports
{
    private const int MaxRecent = 20;
    private readonly ILocalRuntime[] _runtimes = LocalRuntimeSurvey.Order(runtimes);
    private readonly ILogger _logger = (ILogger?)logger ?? NullLogger<DeviceNeuron>.Instance;

    internal Func<string, long>? AvailableDiskSpaceReaderOverride { get; init; } = availableDiskSpaceReader;

    private IDeviceInstallReports SelfInstallReports => Brain.Get<IDeviceInstallReports>(Id);
    private IModelCatalog ModelCatalog => Brain.Get<IModelCatalog>("main");
    private string KeyMachineId => Id.Key.StartsWith("devices/", StringComparison.Ordinal) ? Id.Key["devices/".Length..] : Id.Key;

    protected override async Task OnActivate(CancellationToken cancellationToken)
    {
        if (!string.Equals(KeyMachineId, thisMachine.Value, StringComparison.Ordinal)) { return; }

        foreach (var entry in State.Queue)
        {
            if (!IsActiveState(entry.State)) { continue; }
            var runtime = _runtimes.FirstOrDefault(r => r.Id == entry.Runtime)
                ?? (await ResolveRuntimeAsync(entry.Model, cancellationToken).ConfigureAwait(true))?.Runtime;
            if (runtime is not null) { _ = installer.Enqueue(Id, entry.Model, runtime, SelfInstallReports); }
        }
    }

    protected override Task OnDeactivate(DeactivationCause cause, CancellationToken cancellationToken)
    {
        if (cause == DeactivationCause.Shutdown) { installer.DetachOnShutdown(Id); }
        return Task.CompletedTask;
    }

    public async Task<DeviceView> Read()
    {
        EnsureThisMachine();
        var results = _runtimes.Length == 0 ? [] : await Task.WhenAll(_runtimes.Select(ReadRuntimeAsync)).ConfigureAwait(true);
        var hw = hardware.Read();
        var models = OverlayPausedStates(DeviceNeuronHelpers.BuildDeviceModels(results, State.Queue, hw));
        return new DeviceView(thisMachine.Value, hw, [.. results.Select(static r => r.Probe)], models, [.. State.Queue, .. State.Recent]);
    }

    public async Task Install(ModelId model)
    {
        EnsureThisMachine();
        ArgumentException.ThrowIfNullOrWhiteSpace(model.Value);
        var resolved = await ResolveRuntimeAsync(model, CancellationToken.None).ConfigureAwait(true);
        if (resolved is null) { return; }
        if (!resolved.IsInstalled && !await CheckDiskSpaceOrRecordFailureAsync(model, resolved).ConfigureAwait(true)) { return; }
        _ = await EnqueueInstallAsync(model, switchWhenReady: null, resolved).ConfigureAwait(true);
    }

    public async Task Use(ModelRole role, ModelId model)
    {
        EnsureThisMachine();
        ArgumentException.ThrowIfNullOrWhiteSpace(model.Value);
        var resolved = await ResolveRuntimeAsync(model, CancellationToken.None).ConfigureAwait(true)
            ?? throw new ArgumentException($"No runtime on this device offers '{model.Value}'.", nameof(model));
        var need = RoleNeeds.Of(role);
        if (!resolved.Card.Can.HasFlag(need)) { throw new ArgumentException($"Model '{model.Value}' cannot serve the {role} role (requires {need}).", nameof(model)); }
        if (resolved.IsInstalled) { await SetRoleAsync(role, model).ConfigureAwait(true); return; }
        if (!await CheckDiskSpaceOrRecordFailureAsync(model, resolved).ConfigureAwait(true)) { return; }
        _ = await EnqueueInstallAsync(model, switchWhenReady: role, resolved).ConfigureAwait(true);
    }

    public async Task Pause(ModelId model)
    {
        EnsureThisMachine();
        ArgumentException.ThrowIfNullOrWhiteSpace(model.Value);
        var index = FindQueueIndex(model);
        if (index < 0 || State.Queue[index].State == InstallState.Paused) { return; }

        var existing = State.Queue[index];
        var wasRunning = installer.Pause(Id, model);
        if (!wasRunning && existing.State == InstallState.Queued)
        {
            var nextQueue = State.Queue.ToArray();
            nextQueue[index] = existing with { State = InstallState.Paused };
            await Save(State with { Queue = nextQueue }, new InstallChanged(model, InstallState.Paused, existing.Percent)).ConfigureAwait(true);
        }
    }

    public async Task Resume(ModelId model)
    {
        EnsureThisMachine();
        ArgumentException.ThrowIfNullOrWhiteSpace(model.Value);
        var index = FindQueueIndex(model);
        if (index < 0) { return; }

        var existing = State.Queue[index];
        if (existing.State is InstallState.Downloading or InstallState.Verifying) { return; }

        var resolved = await ResolveRuntimeAsync(model, CancellationToken.None).ConfigureAwait(true);
        if (resolved is null || !await CheckDiskSpaceOrRecordFailureAsync(model, resolved, index).ConfigureAwait(true)) { return; }

        var activeNow = installer.Enqueue(Id, model, resolved.Runtime, SelfInstallReports);
        var nextState = activeNow ? InstallState.Downloading : InstallState.Queued;
        var nextQueue = State.Queue.ToArray();
        nextQueue[index] = existing with { State = nextState, Error = null };
        await Save(State with { Queue = nextQueue }, new InstallChanged(model, nextState, existing.Percent)).ConfigureAwait(true);
    }

    public async Task Cancel(ModelId model)
    {
        EnsureThisMachine();
        ArgumentException.ThrowIfNullOrWhiteSpace(model.Value);
        var index = FindQueueIndex(model);
        if (index < 0) { return; }

        var existing = State.Queue[index];
        var wasRunning = installer.Cancel(Id, model);
        if (!wasRunning && existing.State is InstallState.Queued or InstallState.Paused)
        {
            var cancelled = existing with { State = InstallState.Cancelled };
            var nextQueue = State.Queue.Where((_, i) => i != index).ToArray();
            await Save(State with { Queue = nextQueue, Recent = PrependRecent(cancelled) }, new InstallChanged(model, InstallState.Cancelled, existing.Percent)).ConfigureAwait(true);
        }
    }

    public async Task Remove(ModelId model)
    {
        EnsureThisMachine();
        ArgumentException.ThrowIfNullOrWhiteSpace(model.Value);
        var roles = await ModelCatalog.Roles().ConfigureAwait(true);
        if (DeviceNeuronHelpers.FindAssignedRole(roles, model) is { } assignedRole)
        {
            throw new InvalidOperationException($"'{KnownModels.Find(model.Value)?.Name ?? model.Value}' is the {assignedRole} model; pick another first.");
        }

        var resolved = await ResolveRuntimeAsync(model, CancellationToken.None).ConfigureAwait(true)
            ?? throw new ArgumentException($"No runtime on this device offers '{model.Value}'.", nameof(model));
        await resolved.Runtime.Remove(model, CancellationToken.None).ConfigureAwait(true);
        worker?.NotifyModelsChanged();
    }

    public async Task Report(InstallProgress progress)
    {
        EnsureThisMachine();
        ArgumentNullException.ThrowIfNull(progress);
        if (Context.Caller is not { Actor: Actor.Kernel or Actor.Module { Id: DevicesModule.ManifestName } })
        {
            throw new UnauthorizedAccessException("Only the devices module installer may report install progress.");
        }

        var index = FindQueueIndex(progress.Model);
        if (index >= 0) { await ApplyProgressReportAsync(index, State.Queue[index], progress).ConfigureAwait(true); }
    }

    internal static bool IsActiveState(InstallState state) => state is InstallState.Queued or InstallState.Downloading or InstallState.Verifying;

    private Install[] PrependRecent(Install finished) => [finished, .. State.Recent.Take(MaxRecent - 1)];

    private void EnsureThisMachine()
    {
        if (!string.Equals(KeyMachineId, thisMachine.Value, StringComparison.Ordinal)) { throw new ServiceUnavailableException("This device is not this silo's machine."); }
    }

    private DeviceModel[] OverlayPausedStates(DeviceModel[] models)
    {
        var paused = State.Queue.Where(static q => q.State == InstallState.Paused).ToDictionary(static q => q.Model.Value, StringComparer.OrdinalIgnoreCase);
        return paused.Count == 0 ? models : [.. models.Select(m => paused.ContainsKey(m.Card.Id.Value) ? m with { State = InstallState.Paused } : m)];
    }

    private async Task<bool> CheckDiskSpaceOrRecordFailureAsync(ModelId model, ResolvedModel resolved, int existingQueueIndex = -1)
    {
        var requiredBytes = LlamaCppModels.Catalog.TryGetValue(model.Value, out var spec) ? spec.TotalBytes : (resolved.Card.Bytes ?? 0L);
        var check = DiskSpacePreflightCheck.Evaluate(ResolveModelStorageDirectory(resolved.Runtime), requiredBytes, AvailableDiskSpaceReaderOverride);
        if (check.Sufficient) { return true; }

        var failed = new Install(model, resolved.Runtime.Id, InstallState.Failed, 0, 0, requiredBytes, check.ErrorMessage, null);
        var nextQueue = existingQueueIndex >= 0 ? State.Queue.Where((_, i) => i != existingQueueIndex).ToArray() : State.Queue;
        var signal = new InstallChanged(model, InstallState.Failed, 0);
        await Save(State with { Queue = nextQueue, Recent = PrependRecent(failed) }, signal).ConfigureAwait(true);
        worker?.NotifyInstallChanged(signal);
        return false;
    }

    private string ResolveModelStorageDirectory(ILocalRuntime runtime)
    {
        var opts = devicesOptions?.CurrentValue;
        var configured = runtime.Id == RuntimeId.LlamaCpp ? opts?.LlamaCpp.ModelDirectory : opts?.SherpaOnnx.ModelDirectory;
        return !string.IsNullOrWhiteSpace(configured)
            ? configured.Trim()
            : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".intochat", "models", runtime.Id.Value);
    }

    private async Task<DeviceNeuronHelpers.RuntimeSnapshot> ReadRuntimeAsync(ILocalRuntime runtime)
    {
        var ct = CancellationToken.None;
        return new DeviceNeuronHelpers.RuntimeSnapshot(
            runtime,
            await LocalRuntimeSurvey.ProbeAsync(runtime, ct, _logger).ConfigureAwait(true),
            await LocalRuntimeSurvey.InstalledAsync(runtime, ct, _logger).ConfigureAwait(true),
            await LocalRuntimeSurvey.LoadedAsync(runtime, ct, _logger).ConfigureAwait(true),
            await LocalRuntimeSurvey.CatalogAsync(runtime, ct, _logger).ConfigureAwait(true));
    }
}
