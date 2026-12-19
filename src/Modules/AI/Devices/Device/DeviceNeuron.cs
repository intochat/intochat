using DigitalBrain;
using DigitalBrain.Access;
using DigitalBrain.Errors;
using DigitalBrain.Identity.Local.Machine;
using DigitalBrain.Neurons;
using IntoChat.OS.Host.Devices;
using IntoChat.OS.Modules.AI.Models;
using IntoChat.OS.Modules.Devices.Link;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace IntoChat.OS.Modules.Devices;

[Neuron("devices.device")]
internal sealed partial class DeviceNeuron(
    MachineId thisMachine,
    IHardwareProbe hardware,
    IEnumerable<ILocalRuntime> runtimes,
    DeviceInstaller installer,
    EdgeAuthority? edge = null,
    DeviceWorker? worker = null,
    ILogger<DeviceNeuron>? logger = null) : Neuron<DeviceState>, IDevice, IDeviceInstallReports
{
    private const int MaxRecent = 20;

    private IDeviceInstallReports SelfInstallReports => Brain.Get<IDeviceInstallReports>(Id);
    private IModelCatalog ModelCatalog => Brain.Get<IModelCatalog>("main");

    private readonly ILocalRuntime[] _runtimes = LocalRuntimeSurvey.Order(runtimes);
    private readonly ILogger _logger = (ILogger?)logger ?? NullLogger<DeviceNeuron>.Instance;

    private string KeyMachineId => Id.Key.StartsWith("devices/", StringComparison.Ordinal)
        ? Id.Key["devices/".Length..]
        : Id.Key;

    protected override async Task OnActivate(CancellationToken cancellationToken)
    {
        if (!string.Equals(KeyMachineId, thisMachine.Value, StringComparison.Ordinal)) { return; }

        foreach (var entry in State.Queue)
        {
            if (!IsActiveState(entry.State)) { continue; }
            var runtime = _runtimes.FirstOrDefault(r => r.Id == entry.Runtime)
                ?? (await ResolveRuntimeAsync(entry.Model, cancellationToken).ConfigureAwait(true))?.Runtime;
            if (runtime is not null) { installer.Enqueue(Id, entry.Model, runtime, SelfInstallReports); }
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
        var models = DeviceNeuronHelpers.BuildDeviceModels(results, State.Queue, hw);
        return new DeviceView(thisMachine.Value, hw, [.. results.Select(static r => r.Probe)], models, [.. State.Queue, .. State.Recent]);
    }

    public async Task Install(ModelId model) => _ = await EnqueueInstallAsync(model, switchWhenReady: null).ConfigureAwait(true);

    public async Task Use(ModelRole role, ModelId model)
    {
        EnsureThisMachine();
        ArgumentException.ThrowIfNullOrWhiteSpace(model.Value);

        var resolved = await ResolveRuntimeAsync(model, CancellationToken.None).ConfigureAwait(true)
            ?? throw new ArgumentException($"No runtime on this device offers '{model.Value}'.", nameof(model));

        var need = RoleNeeds.Of(role);
        if (!resolved.Card.Can.HasFlag(need))
        {
            throw new ArgumentException($"Model '{model.Value}' cannot serve the {role} role (requires {need}).", nameof(model));
        }

        if (resolved.IsInstalled)
        {
            await SetRoleAsync(role, model).ConfigureAwait(true);
            return;
        }

        await EnqueueInstallAsync(model, switchWhenReady: role, resolved).ConfigureAwait(true);
    }

    public async Task Cancel(ModelId model)
    {
        EnsureThisMachine();
        ArgumentException.ThrowIfNullOrWhiteSpace(model.Value);

        var index = FindQueueIndex(model);
        if (index < 0) { return; }

        var existing = State.Queue[index];
        var wasRunning = installer.Cancel(Id, model);
        if (!wasRunning && existing.State == InstallState.Queued)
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
            var displayName = KnownModels.Find(model.Value)?.Name ?? model.Value;
            throw new InvalidOperationException($"'{displayName}' is the {assignedRole} model; pick another first.");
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
        if (index < 0) { return; }
        await ApplyProgressReportAsync(index, State.Queue[index], progress).ConfigureAwait(true);
    }

    private Install[] PrependRecent(Install finished) => [finished, .. State.Recent.Take(MaxRecent - 1)];

    private void EnsureThisMachine()
    {
        if (!string.Equals(KeyMachineId, thisMachine.Value, StringComparison.Ordinal))
        {
            throw new ServiceUnavailableException("This device is not this silo's machine.");
        }
    }

    internal static bool IsActiveState(InstallState state) => state is InstallState.Queued or InstallState.Downloading or InstallState.Verifying;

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
