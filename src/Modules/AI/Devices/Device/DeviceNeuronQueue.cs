using IntoChat.OS.Modules.AI.Models;

namespace IntoChat.OS.Modules.Devices;

internal sealed partial class DeviceNeuron
{
    private async Task ApplyProgressReportAsync(int index, Install existing, InstallProgress progress)
    {
        var clampedPercent = Math.Clamp(progress.Percent, 0d, 100d);
        var isTerminal = progress.State is InstallState.Ready or InstallState.Failed or InstallState.Cancelled;
        if (progress.State == existing.State && Math.Floor(clampedPercent) == Math.Floor(existing.Percent) && !isTerminal)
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
        await PersistInstallProgressAsync(index, existing, updated, isTerminal).ConfigureAwait(true);
    }

    private async Task PersistInstallProgressAsync(int index, Install existing, Install updated, bool isTerminal)
    {
        if (!isTerminal)
        {
            var nextQueue = State.Queue.ToArray();
            nextQueue[index] = updated;
            await Save(State with { Queue = nextQueue }, new InstallChanged(updated.Model, updated.State, updated.Percent)).ConfigureAwait(true);
            return;
        }

        var signal = new InstallChanged(updated.Model, updated.State, updated.Percent);
        await Save(State with { Queue = [.. State.Queue.Where((_, i) => i != index)], Recent = PrependRecent(updated) }, signal).ConfigureAwait(true);
        worker?.NotifyInstallChanged(signal);
        if (updated.State == InstallState.Ready && existing.SwitchWhenReady is { } targetRole)
        {
            await SetRoleAsync(targetRole, existing.Model).ConfigureAwait(true);
        }
    }

    private async Task<InstallResult> EnqueueInstallAsync(ModelId model, ModelRole? switchWhenReady, ResolvedModel? preResolved = null)
    {
        EnsureThisMachine();
        ArgumentException.ThrowIfNullOrWhiteSpace(model.Value);

        var resolved = preResolved ?? await ResolveRuntimeAsync(model, CancellationToken.None).ConfigureAwait(true);
        if (resolved is null) { return new InstallResult.NoRuntimeAvailable(model); }
        if (resolved.IsInstalled)
        {
            if (switchWhenReady is { } role) { await SetRoleAsync(role, model).ConfigureAwait(true); }
            return new InstallResult.AlreadyInstalled();
        }

        var existingIndex = FindQueueIndex(model);
        if (existingIndex >= 0) { return await UpdateExistingQueuedAsync(existingIndex, model, resolved.Runtime, switchWhenReady).ConfigureAwait(true); }

        var activeNow = installer.Enqueue(Id, model, resolved.Runtime, SelfInstallReports);
        var initialState = activeNow ? InstallState.Downloading : InstallState.Queued;
        var entry = new Install(model, resolved.Runtime.Id, initialState, 0, 0, resolved.Card.Bytes ?? 0, null, switchWhenReady);
        await Save(State with { Queue = [.. State.Queue, entry] }, new InstallChanged(model, initialState, 0)).ConfigureAwait(true);
        return new InstallResult.Queued(entry);
    }

    private async Task<InstallResult> UpdateExistingQueuedAsync(int existingIndex, ModelId model, ILocalRuntime runtime, ModelRole? switchWhenReady)
    {
        if (switchWhenReady is { } role && State.Queue[existingIndex].SwitchWhenReady != role)
        {
            var updated = State.Queue.ToArray();
            updated[existingIndex] = updated[existingIndex] with { SwitchWhenReady = role };
            await Save(State with { Queue = updated }, new InstallChanged(model, updated[existingIndex].State, updated[existingIndex].Percent)).ConfigureAwait(true);
        }

        installer.Enqueue(Id, model, runtime, SelfInstallReports);
        return new InstallResult.Queued(State.Queue[existingIndex]);
    }

    internal abstract record InstallResult
    {
        public sealed record Queued(Install Entry) : InstallResult;
        public sealed record AlreadyInstalled : InstallResult;
        public sealed record NoRuntimeAvailable(ModelId Model) : InstallResult;
    }

    private async Task SetRoleAsync(ModelRole role, ModelId model)
    {
        using var scope = edge?.Enter(edge.Module(DevicesHosting.ManifestName, Id.Brain));
        await ModelCatalog.SetRole(role, model).ConfigureAwait(true);
    }

    internal sealed record ResolvedModel(ILocalRuntime Runtime, ModelCard Card, bool IsInstalled);

    private async Task<ResolvedModel?> ResolveRuntimeAsync(ModelId model, CancellationToken ct)
    {
        foreach (var runtime in _runtimes)
        {
            var installed = await LocalRuntimeSurvey.InstalledAsync(runtime, ct, _logger).ConfigureAwait(true);
            var hit = installed.FirstOrDefault(c => string.Equals(c.Id.Value, model.Value, StringComparison.OrdinalIgnoreCase));
            if (hit is not null) { return new ResolvedModel(runtime, hit, IsInstalled: true); }
        }

        if (DeviceNeuronHelpers.ResolveFromKnownModels(_runtimes, model) is { } staticHit) { return staticHit; }

        foreach (var runtime in _runtimes)
        {
            var catalog = await LocalRuntimeSurvey.CatalogAsync(runtime, ct, _logger).ConfigureAwait(true);
            var catalogHit = catalog.FirstOrDefault(c => string.Equals(c.Id.Value, model.Value, StringComparison.OrdinalIgnoreCase));
            if (catalogHit is not null) { return new ResolvedModel(runtime, catalogHit, IsInstalled: false); }
        }

        return null;
    }

    private int FindQueueIndex(ModelId model)
    {
        for (var i = 0; i < State.Queue.Length; i++)
        {
            if (string.Equals(State.Queue[i].Model.Value, model.Value, StringComparison.OrdinalIgnoreCase)) { return i; }
        }

        return -1;
    }
}
