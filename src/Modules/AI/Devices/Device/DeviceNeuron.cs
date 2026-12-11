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
internal sealed class DeviceNeuron(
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
        if (!string.Equals(KeyMachineId, thisMachine.Value, StringComparison.Ordinal))
        {
            return;
        }

        // Resume any downloads that were persisted before the host stopped.
        foreach (var entry in State.Queue)
        {
            if (!IsActiveState(entry.State))
            {
                continue;
            }

            var runtime = _runtimes.FirstOrDefault(r => r.Id == entry.Runtime)
                ?? (await ResolveRuntimeAsync(entry.Model, cancellationToken).ConfigureAwait(true))?.Runtime;
            if (runtime is not null)
            {
                installer.Enqueue(Id, entry.Model, runtime, SelfInstallReports);
            }
        }
    }

    protected override Task OnDeactivate(DeactivationCause cause, CancellationToken cancellationToken)
    {
        if (cause == DeactivationCause.Shutdown)
        {
            installer.DetachOnShutdown(Id);
        }
        return Task.CompletedTask;
    }

    public async Task<DeviceView> Read()
    {
        EnsureThisMachine();

        var results = _runtimes.Length == 0
            ? []
            : await Task.WhenAll(_runtimes.Select(ReadRuntimeAsync)).ConfigureAwait(true);
        var probes = results.Select(static r => r.Probe).ToArray();
        var installedByRuntime = results
            .Select(static r => (r.Runtime, r.Installed, r.Loaded, r.Catalog))
            .ToList();

        var hw = hardware.Read();
        var activeByModel = State.Queue
            .Where(static e => IsActiveState(e.State))
            .ToDictionary(static e => e.Model.Value, StringComparer.OrdinalIgnoreCase);

        var models = new List<DeviceModel>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var (runtime, installed, loaded, catalog) in installedByRuntime)
        {
            foreach (var card in installed)
            {
                if (!seen.Add(card.Id.Value))
                {
                    continue;
                }
                var state = activeByModel.TryGetValue(card.Id.Value, out var queued)
                    ? queued.State
                    : loaded.Contains(card.Id) ? InstallState.Loaded : InstallState.Ready;
                models.Add(new DeviceModel(card, runtime.Id, state, FitRule.Of(card, hw)));
            }

            foreach (var card in catalog)
            {
                if (!seen.Add(card.Id.Value))
                {
                    continue;
                }
                var state = activeByModel.TryGetValue(card.Id.Value, out var queued)
                    ? queued.State
                    : InstallState.Available;
                models.Add(new DeviceModel(card, runtime.Id, state, FitRule.Of(card, hw)));
            }
        }

        // Surface any queued entry whose runtime did not return it in Installed or Catalog.
        foreach (var entry in State.Queue)
        {
            if (!IsActiveState(entry.State) || !seen.Add(entry.Model.Value))
            {
                continue;
            }
            var card = KnownModels.Find(entry.Model.Value)
                ?? new ModelCard(entry.Model, AiProvider.Ollama, entry.Runtime.Value, entry.Model.Value, Where.Device, Abilities.Text, Tier.Balanced, Bytes: entry.TotalBytes > 0 ? entry.TotalBytes : null);
            models.Add(new DeviceModel(card, entry.Runtime, entry.State, FitRule.Of(card, hw)));
        }

        return new DeviceView(thisMachine.Value, hw, probes, [.. models], [.. State.Queue, .. State.Recent]);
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
        if (index < 0)
        {
            return;
        }

        var existing = State.Queue[index];
        var wasRunning = installer.Cancel(Id, model);
        if (!wasRunning && existing.State == InstallState.Queued)
        {
            var cancelled = existing with { State = InstallState.Cancelled };
            var nextQueue = State.Queue.Where((_, i) => i != index).ToArray();
            var nextRecent = PrependRecent(cancelled);
            await Save(
                State with { Queue = nextQueue, Recent = nextRecent },
                new InstallChanged(model, InstallState.Cancelled, existing.Percent)).ConfigureAwait(true);
        }
    }

    public async Task Remove(ModelId model)
    {
        EnsureThisMachine();
        ArgumentException.ThrowIfNullOrWhiteSpace(model.Value);

        var roles = await ReadCatalogRolesAsync().ConfigureAwait(true);
        if (FindAssignedRole(roles, model) is { } assignedRole)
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
        if (index < 0)
        {
            return;
        }

        var existing = State.Queue[index];
        var clampedPercent = Math.Clamp(progress.Percent, 0d, 100d);
        var isTerminal = progress.State is InstallState.Ready or InstallState.Failed or InstallState.Cancelled;
        var stateChanged = progress.State != existing.State;
        var wholePercentChanged = Math.Floor(clampedPercent) != Math.Floor(existing.Percent);

        if (!stateChanged && !wholePercentChanged && !isTerminal)
        {
            return;
        }

        var updated = existing with
        {
            State = progress.State,
            Percent = clampedPercent,
            Bytes = progress.Bytes > 0 ? progress.Bytes : existing.Bytes,
            TotalBytes = progress.TotalBytes > 0 ? progress.TotalBytes : existing.TotalBytes,
            Error = progress.Error,
        };

        if (!isTerminal)
        {
            var nextQueue = State.Queue.ToArray();
            nextQueue[index] = updated;
            await Save(
                State with { Queue = nextQueue },
                new InstallChanged(updated.Model, updated.State, updated.Percent)).ConfigureAwait(true);
            return;
        }

        var remaining = State.Queue.Where((_, i) => i != index).ToArray();
        var recent = PrependRecent(updated);
        var completedSignal = new InstallChanged(updated.Model, updated.State, updated.Percent);
        await Save(
            State with { Queue = remaining, Recent = recent },
            completedSignal).ConfigureAwait(true);
        worker?.NotifyInstallChanged(completedSignal);

        if (progress.State == InstallState.Ready && existing.SwitchWhenReady is { } targetRole)
        {
            await SetRoleAsync(targetRole, existing.Model).ConfigureAwait(true);
        }
    }

    private async Task<InstallResult> EnqueueInstallAsync(ModelId model, ModelRole? switchWhenReady, ResolvedModel? preResolved = null)
    {
        EnsureThisMachine();
        ArgumentException.ThrowIfNullOrWhiteSpace(model.Value);

        var resolved = preResolved ?? await ResolveRuntimeAsync(model, CancellationToken.None).ConfigureAwait(true);
        if (resolved is null)
        {
            return new InstallResult.NoRuntimeAvailable(model);
        }

        if (resolved.IsInstalled)
        {
            if (switchWhenReady is { } role)
            {
                await SetRoleAsync(role, model).ConfigureAwait(true);
            }
            return new InstallResult.AlreadyInstalled();
        }

        var existingIndex = FindQueueIndex(model);
        if (existingIndex >= 0)
        {
            if (switchWhenReady is { } role && State.Queue[existingIndex].SwitchWhenReady != role)
            {
                var updated = State.Queue.ToArray();
                updated[existingIndex] = updated[existingIndex] with { SwitchWhenReady = role };
                await Save(
                    State with { Queue = updated },
                    new InstallChanged(model, updated[existingIndex].State, updated[existingIndex].Percent)).ConfigureAwait(true);
            }
            installer.Enqueue(Id, model, resolved.Runtime, SelfInstallReports);
            return new InstallResult.Queued(State.Queue[existingIndex]);
        }

        var activeNow = installer.Enqueue(Id, model, resolved.Runtime, SelfInstallReports);
        var initialState = activeNow ? InstallState.Downloading : InstallState.Queued;
        var entry = new Install(
            Model: model,
            Runtime: resolved.Runtime.Id,
            State: initialState,
            Percent: 0,
            Bytes: 0,
            TotalBytes: resolved.Card.Bytes ?? 0,
            Error: null,
            SwitchWhenReady: switchWhenReady);

        await Save(
            State with { Queue = [.. State.Queue, entry] },
            new InstallChanged(model, initialState, 0)).ConfigureAwait(true);
        return new InstallResult.Queued(entry);
    }

    internal abstract record InstallResult
    {
        public sealed record Queued(Install Entry) : InstallResult;
        public sealed record AlreadyInstalled : InstallResult;
        public sealed record NoRuntimeAvailable(ModelId Model) : InstallResult;
    }

    private async Task SetRoleAsync(ModelRole role, ModelId model)
    {
        using var scope = edge?.Enter(edge.Module(DevicesModule.ManifestName, Id.Brain));
        await ModelCatalog.SetRole(role, model).ConfigureAwait(true);
    }

    private Task<RoleMap> ReadCatalogRolesAsync()
        => ModelCatalog.Roles();

    private static ModelRole? FindAssignedRole(RoleMap roles, ModelId model)
    {
        foreach (var (role, assigned) in roles.Device)
        {
            if (string.Equals(assigned.Value, model.Value, StringComparison.OrdinalIgnoreCase))
            {
                return role;
            }
        }
        foreach (var (role, assigned) in roles.Cloud)
        {
            if (string.Equals(assigned.Value, model.Value, StringComparison.OrdinalIgnoreCase))
            {
                return role;
            }
        }
        return null;
    }

    private sealed record ResolvedModel(ILocalRuntime Runtime, ModelCard Card, bool IsInstalled);

    private async Task<ResolvedModel?> ResolveRuntimeAsync(ModelId model, CancellationToken ct)
    {
        // 1. Check installed models across all runtimes first.
        foreach (var runtime in _runtimes)
        {
            var installed = await LocalRuntimeSurvey.InstalledAsync(runtime, ct, _logger).ConfigureAwait(true);
            var hit = installed.FirstOrDefault(c => string.Equals(c.Id.Value, model.Value, StringComparison.OrdinalIgnoreCase));
            if (hit is not null)
            {
                return new ResolvedModel(runtime, hit, IsInstalled: true);
            }
        }

        // 2. Direct static provider ownership from KnownModels (avoids failing when a remote SDK catalog is slow/offline).
        if (KnownModels.Find(model.Value) is { } known)
        {
            var expectedRuntimeId = known.Provider switch
            {
                AiProvider.FoundryLocal => "foundry-local",
                AiProvider.Ollama => "ollama",
                AiProvider.SherpaOnnx => "sherpa-onnx",
                AiProvider.LlamaCpp => "llama-cpp",
                _ => null,
            };
            var owner = expectedRuntimeId is null
                ? null
                : _runtimes.FirstOrDefault(r => string.Equals(r.Id.Value, expectedRuntimeId, StringComparison.OrdinalIgnoreCase));
            if (owner is not null)
            {
                return new ResolvedModel(owner, known, IsInstalled: false);
            }
        }

        // 3. Fallback to dynamic catalog survey for attached/custom runtimes (e.g. Ollama, LM Studio).
        foreach (var runtime in _runtimes)
        {
            var catalog = await LocalRuntimeSurvey.CatalogAsync(runtime, ct, _logger).ConfigureAwait(true);
            var catalogHit = catalog.FirstOrDefault(c => string.Equals(c.Id.Value, model.Value, StringComparison.OrdinalIgnoreCase));
            if (catalogHit is not null)
            {
                return new ResolvedModel(runtime, catalogHit, IsInstalled: false);
            }
        }

        return null;
    }

    private int FindQueueIndex(ModelId model)
    {
        for (var i = 0; i < State.Queue.Length; i++)
        {
            if (string.Equals(State.Queue[i].Model.Value, model.Value, StringComparison.OrdinalIgnoreCase))
            {
                return i;
            }
        }
        return -1;
    }

    private Install[] PrependRecent(Install finished)
        => [finished, .. State.Recent.Take(MaxRecent - 1)];

    private void EnsureThisMachine()
    {
        if (!string.Equals(KeyMachineId, thisMachine.Value, StringComparison.Ordinal))
        {
            throw new ServiceUnavailableException("This device is not this silo's machine.");
        }
    }

    private static bool IsActiveState(InstallState state)
        => state is InstallState.Queued or InstallState.Downloading or InstallState.Verifying;

    private async Task<(ILocalRuntime Runtime, RuntimeStatus Probe, ModelCard[] Installed, HashSet<ModelId> Loaded, ModelCard[] Catalog)> ReadRuntimeAsync(ILocalRuntime runtime)
    {
        var ct = CancellationToken.None;
        var probe = await LocalRuntimeSurvey.ProbeAsync(runtime, ct, _logger).ConfigureAwait(true);
        var installed = await LocalRuntimeSurvey.InstalledAsync(runtime, ct, _logger).ConfigureAwait(true);
        var loaded = await LocalRuntimeSurvey.LoadedAsync(runtime, ct, _logger).ConfigureAwait(true);
        var catalog = await LocalRuntimeSurvey.CatalogAsync(runtime, ct, _logger).ConfigureAwait(true);
        return (runtime, probe, installed, loaded, catalog);
    }
}
