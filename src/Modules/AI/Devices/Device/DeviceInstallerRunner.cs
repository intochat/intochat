using DigitalBrain;
using IntoChat.OS.Modules.AI.Models;
using Microsoft.Extensions.Logging;

namespace IntoChat.OS.Modules.Devices;

internal sealed partial class DeviceInstaller
{
    private void EnsureWorkerStarted()
    {
        lock (_gate) { EnsureWorkerStartedLocked(); }
    }

    private void EnsureWorkerStartedLocked() => _worker ??= Task.Run(RunLoopAsync, CancellationToken.None);

    private async Task RunLoopAsync()
    {
        try
        {
            await foreach (var job in _channel.Reader.ReadAllAsync(_shutdown.Token).ConfigureAwait(false))
            {
                await ExecuteJobAsync(job).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException) when (_shutdown.IsCancellationRequested)
        {
            return;
        }
        catch (Exception error)
        {
            Warn_device_installer_worker_loop_termina(_logger, error);
        }
    }

    private async Task ExecuteJobAsync(Job job)
    {
        if (!TryClaimJobSlot(job)) { return; }

        await BroadcastAsync(job, new InstallProgress(job.Model, InstallState.Downloading, 0, 0, 0)).ConfigureAwait(false);
        try
        {
            await RunJobInstallAsync(job).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (job.CancelledByShutdown || _shutdown.IsCancellationRequested)
        {
            return;
        }
        catch (OperationCanceledException) when (job.CancelledByUser)
        {
            await BroadcastAsync(job, TerminalFromLast(job, InstallState.Cancelled, error: null)).ConfigureAwait(false);
        }
        catch (Exception error)
        {
            if (!job.CancelledByShutdown && !_shutdown.IsCancellationRequested)
            {
                LogModelInstallFailed(_logger, error, job.Model.Value, job.Runtime.Id.Value);
                await BroadcastAsync(job, TerminalFromLast(job, InstallState.Failed, error.Message)).ConfigureAwait(false);
            }
        }
        finally { ReleaseJobSlot(job); }
    }

    private bool TryClaimJobSlot(Job job)
    {
        lock (_gate)
        {
            if (job.CancelledByShutdown || job.CancelledByUser)
            {
                job.Completed = true;
                _active.Remove(job.Model);
                if (ReferenceEquals(_current, job)) { _current = null; }
                if (job.CancelledByUser) { _ = DeliverAsync([.. job.Targets], new InstallProgress(job.Model, InstallState.Cancelled, 0, 0, 0)); }
                return false;
            }

            job.Running = true;
            _current = job;
            return true;
        }
    }

    private async Task RunJobInstallAsync(Job job)
    {
        InstallProgress? terminal = null;
        var progressReporter = new OrderedProgress(progress =>
        {
            if (job.CancelledByShutdown || _shutdown.IsCancellationRequested || terminal is not null) { return Task.CompletedTask; }
            if (progress.State is InstallState.Ready or InstallState.Failed or InstallState.Cancelled) { terminal = progress; }
            return BroadcastAsync(job, progress);
        });

        await job.Runtime.InstallAsync(job.Model, progressReporter, job.Cts.Token).ConfigureAwait(false);
        await progressReporter.DrainAsync().ConfigureAwait(false);

        if (terminal is null && !job.CancelledByShutdown && !_shutdown.IsCancellationRequested)
        {
            var synthetic = job.CancelledByUser
                ? TerminalFromLast(job, InstallState.Cancelled, null)
                : TerminalFromLast(job, InstallState.Failed, "Install stream ended without reporting completion.");
            await BroadcastAsync(job, synthetic).ConfigureAwait(false);
        }
    }

    private void ReleaseJobSlot(Job job)
    {
        lock (_gate)
        {
            job.Running = false;
            job.Completed = true;
            if (_active.TryGetValue(job.Model, out var current) && ReferenceEquals(current, job)) { _active.Remove(job.Model); }
            if (ReferenceEquals(_current, job)) { _current = null; }
        }

        job.Cts.Dispose();
    }

    private static InstallProgress TerminalFromLast(Job job, InstallState state, string? error)
        => new(job.Model, state, job.LastProgress?.Percent ?? 0, job.LastProgress?.Bytes ?? 0, job.LastProgress?.TotalBytes ?? 0, error);

    private Task BroadcastAsync(Job job, InstallProgress progress)
    {
        Target[] targets;
        lock (_gate)
        {
            if (job.CancelledByShutdown) { return Task.CompletedTask; }
            job.LastProgress = progress;
            targets = [.. job.Targets];
        }

        return DeliverAsync(targets, progress);
    }

    private async Task DeliverAsync(Target[] targets, InstallProgress progress)
    {
        foreach (var target in targets)
        {
            try
            {
                using var scope = edge?.Enter(edge.Module(DevicesModule.ManifestName, target.DeviceId.Brain));
                await target.Reports.Report(progress).ConfigureAwait(false);
            }
            catch (Exception error) when (error is not OperationCanceledException)
            {
                LogProgressReportFailed(_logger, error, progress.Model.Value, target.DeviceId);
            }
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Swallowed failure installing model '{ModelId}' on runtime '{RuntimeId}'")]
    private static partial void LogModelInstallFailed(ILogger logger, Exception exception, string modelId, string runtimeId);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Swallowed failure reporting install progress for '{ModelId}' to '{DeviceId}'")]
    private static partial void LogProgressReportFailed(ILogger logger, Exception exception, string modelId, NeuronId deviceId);

    [LoggerMessage(Level = LogLevel.Warning, Message = "device installer worker loop terminated unexpectedly")]
    private static partial void Warn_device_installer_worker_loop_termina(ILogger logger, Exception exception);
}
