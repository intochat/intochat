using System.Globalization;
using Microsoft.Extensions.Logging;

namespace IntoChat.Modules.Devices;

internal sealed record DiskSpacePreflightResult(bool Sufficient, long RequiredWithBufferBytes, long AvailableBytes, string? ErrorMessage);

internal static class DiskSpacePreflightCheck
{
    public const double SafetyMarginMultiplier = 1.15d;

    public static DiskSpacePreflightResult Evaluate(
        string targetDirectory,
        long totalBytes,
        Func<string, long>? availableSpaceReader = null)
    {
        if (totalBytes <= 0) { return new(true, 0L, 0L, null); }
        var requiredWithBuffer = (long)Math.Ceiling(totalBytes * SafetyMarginMultiplier);
        var resolvedDir = string.IsNullOrWhiteSpace(targetDirectory)
            ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".intochat", "models")
            : Path.GetFullPath(targetDirectory);
        var available = ReadAvailableBytes(resolvedDir, availableSpaceReader);
        if (available < 0 || available >= requiredWithBuffer) { return new(true, requiredWithBuffer, Math.Max(0L, available), null); }

        var msg = $"Insufficient disk space: {FormatGiB(requiredWithBuffer)} required (1.15x staging margin), only {FormatGiB(available)} available.";
        return new(false, requiredWithBuffer, available, msg);
    }

    private static long ReadAvailableBytes(string path, Func<string, long>? reader)
    {
        if (reader is not null) { return reader(path); }
        try
        {
            var root = Path.GetPathRoot(path);
            if (string.IsNullOrWhiteSpace(root)) { return -1L; }
            var drive = new DriveInfo(root);
            return drive.IsReady ? drive.AvailableFreeSpace : -1L;
        }
        catch (Exception ex) when (ex is ArgumentException or IOException or UnauthorizedAccessException or NotSupportedException)
        {
            return -1L;
        }
    }

    private static string FormatGiB(long bytes)
        => string.Create(CultureInfo.InvariantCulture, $"{bytes / (1024d * 1024d * 1024d):F2} GiB");
}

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
        catch (Exception error) when (error is InvalidOperationException or IOException or HttpRequestException or TimeoutException)
        {
            Warn_device_installer_worker_loop_termina(_logger, error);
        }
    }

    private async Task ExecuteJobAsync(Job job)
    {
        if (!TryClaimJobSlot(job)) { return; }
        await BroadcastAsync(job, new InstallProgress(job.Model, InstallState.Downloading, 0, 0, 0)).ConfigureAwait(false);
        try { await RunJobInstallAsync(job).ConfigureAwait(false); }
        catch (Exception error) when (error is OperationCanceledException or HttpRequestException or IOException or UnauthorizedAccessException or InvalidOperationException or TimeoutException or InvalidDataException) { await HandleJobFailureAsync(job, error).ConfigureAwait(false); }
        finally { ReleaseJobSlot(job); }
    }

    private async Task HandleJobFailureAsync(Job job, Exception error)
    {
        if (job.CancelledByShutdown || _shutdown.IsCancellationRequested) { return; }
        if (error is OperationCanceledException && job.PausedByUser)
        {
            job.LifecycleState = DownloadLifecycleState.Paused;
            await BroadcastAsync(job, TerminalFromLast(job, InstallState.Paused, error: null)).ConfigureAwait(false);
            return;
        }
        if (error is OperationCanceledException && job.CancelledByUser)
        {
            job.LifecycleState = DownloadLifecycleState.Cancelled;
            await BroadcastAsync(job, TerminalFromLast(job, InstallState.Cancelled, error: null)).ConfigureAwait(false);
            return;
        }

        LogModelInstallFailed(_logger, error, job.Model.Value, job.Runtime.Id.Value);
        await BroadcastAsync(job, TerminalFromLast(job, InstallState.Failed, error.Message)).ConfigureAwait(false);
    }

    private bool TryClaimJobSlot(Job job)
    {
        lock (_gate)
        {
            if (job.CancelledByShutdown || job.CancelledByUser || job.PausedByUser)
            {
                job.Completed = true;
                _active.Remove(job.Model);
                if (ReferenceEquals(_current, job)) { _current = null; }
                if (job.PausedByUser) { _ = DeliverAsync([.. job.Targets], TerminalFromLast(job, InstallState.Paused, error: null)); }
                else if (job.CancelledByUser) { _ = DeliverAsync([.. job.Targets], new InstallProgress(job.Model, InstallState.Cancelled, 0, 0, 0)); }
                return false;
            }

            job.Running = true;
            job.LifecycleState = DownloadLifecycleState.Downloading;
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
            if (progress.State is InstallState.Ready or InstallState.Failed or InstallState.Cancelled or InstallState.Paused) { terminal = progress; }
            job.LifecycleState = DownloadLifecycleStates.FromInstallState(progress.State);
            return BroadcastAsync(job, progress);
        });

        await job.Runtime.InstallAsync(job.Model, progressReporter, job.Cts.Token).ConfigureAwait(false);
        await progressReporter.DrainAsync().ConfigureAwait(false);

        if (terminal is null && !job.CancelledByShutdown && !_shutdown.IsCancellationRequested)
        {
            var synthetic = job.PausedByUser
                ? TerminalFromLast(job, InstallState.Paused, null)
                : job.CancelledByUser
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
                using var scope = edge?.Enter(edge.Module(DevicesHosting.ManifestName, target.DeviceId.Brain));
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
