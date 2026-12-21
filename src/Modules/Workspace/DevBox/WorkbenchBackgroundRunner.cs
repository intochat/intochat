using System.Collections.Concurrent;
using DigitalBrain.Access;
using IntoChat.OS.Modules.AI.Memory;
using IntoChat.OS.Modules.Apps.DevBox;
using Microsoft.Extensions.Logging;

namespace IntoChat.OS.Modules.Workspace.DevBox;

internal static class WorkbenchBackgroundRunner
{
    public static Task Launch(
        ILocalDevBoxExecutor localExecutor,
        EdgeAuthority? edge,
        Caller? capturedCaller,
        IWork workProxy,
        IInoWorkbench selfProxy,
        ConcurrentDictionary<string, CancellationTokenSource> runningCts,
        ILogger? logger,
        string workId,
        string brainId,
        string workspaceRoot,
        string executable,
        string[] args,
        string? workingSubdir,
        int clampedTimeout)
    {
        var cts = new CancellationTokenSource(TimeSpan.FromSeconds(clampedTimeout + 10));
        runningCts[workId] = cts;

        return Task.Run(async () =>
        {
            try
            {
                var resp = await localExecutor.ExecuteAsync(
                    new DevBoxAgentRequest(workId, brainId, "ino-wb", "exec", WorkspaceRoot: workspaceRoot,
                        Executable: executable, Args: args, WorkingSubdir: workingSubdir, TimeoutSeconds: clampedTimeout),
                    cts.Token).ConfigureAwait(false);
                var res = resp.CommandResult ?? new DevBoxCommandResult(resp.Ok ? 0 : 1, string.Empty, resp.Error ?? string.Empty, 0);
                await PersistAndReportAsync(edge, capturedCaller, selfProxy, workProxy, workId, clampedTimeout, resp, res, logger).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                var cancelledRes = new DevBoxCommandResult(130, string.Empty, "Cancelled by caller.", 0, TimedOut: false);
                await SafeRecordResultAsync(edge, capturedCaller, selfProxy, workId, cancelledRes, logger).ConfigureAwait(false);
                await SafeCancelAsync(edge, capturedCaller, workProxy, workId, logger).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                logger?.LogDebug(ex, "Background StartCommandWork '{WorkId}' faulted.", workId);
                var faultRes = new DevBoxCommandResult(1, string.Empty, ex.Message, 0);
                await SafeRecordResultAsync(edge, capturedCaller, selfProxy, workId, faultRes, logger).ConfigureAwait(false);
                await SafeFailAsync(edge, capturedCaller, workProxy, workId, ex.Message, logger).ConfigureAwait(false);
            }
            finally
            {
                if (runningCts.TryRemove(workId, out var removed))
                {
                    removed.Dispose();
                }
            }
        }, CancellationToken.None);
    }

    private static async Task PersistAndReportAsync(
        EdgeAuthority? edge,
        Caller? capturedCaller,
        IInoWorkbench selfProxy,
        IWork workProxy,
        string workId,
        int timeout,
        DevBoxAgentResponse resp,
        DevBoxCommandResult res,
        ILogger? logger)
    {
        await SafeRecordResultAsync(edge, capturedCaller, selfProxy, workId, res, logger).ConfigureAwait(false);
        using var scope = edge is not null && capturedCaller is not null ? edge.Enter(capturedCaller) : null;
        if (resp.Ok && res.ExitCode == 0 && !res.TimedOut)
        {
            await workProxy.Advance(workId, 1, 1, CancellationToken.None).ConfigureAwait(false);
            await workProxy.Complete(workId, CancellationToken.None).ConfigureAwait(false);
            return;
        }

        var err = res.TimedOut
            ? $"Timed out after {timeout}s."
            : (!string.IsNullOrWhiteSpace(resp.Error) ? resp.Error : $"Command exited with code {res.ExitCode}.");
        await workProxy.Fail(workId, err, CancellationToken.None).ConfigureAwait(false);
    }

    private static async Task SafeRecordResultAsync(
        EdgeAuthority? edge, Caller? capturedCaller, IInoWorkbench selfProxy, string workId, DevBoxCommandResult res, ILogger? logger)
    {
        try
        {
            using var scope = edge is not null && capturedCaller is not null ? edge.Enter(capturedCaller) : null;
            var clipped = res with
            {
                Stdout = Clip(res.Stdout, 32_000),
                Stderr = Clip(res.Stderr, 16_000),
            };
            await selfProxy.RecordCommandWorkResult(workId, clipped, CancellationToken.None).ConfigureAwait(false);
        }
        catch (Exception inner)
        {
            logger?.LogDebug(inner, "Persisting StartCommandWork receipt skipped for '{WorkId}'.", workId);
        }
    }

    private static async Task SafeCancelAsync(
        EdgeAuthority? edge, Caller? capturedCaller, IWork workProxy, string workId, ILogger? logger)
    {
        try
        {
            using var scope = edge is not null && capturedCaller is not null ? edge.Enter(capturedCaller) : null;
            _ = await workProxy.Cancel(workId, "Cancelled via CancelCommandWork.", CancellationToken.None).ConfigureAwait(false);
        }
        catch (Exception inner)
        {
            logger?.LogDebug(inner, "Recording StartCommandWork cancellation skipped for '{WorkId}'.", workId);
        }
    }

    private static async Task SafeFailAsync(
        EdgeAuthority? edge, Caller? capturedCaller, IWork workProxy, string workId, string message, ILogger? logger)
    {
        try
        {
            using var scope = edge is not null && capturedCaller is not null ? edge.Enter(capturedCaller) : null;
            await workProxy.Fail(workId, message, CancellationToken.None).ConfigureAwait(false);
        }
        catch (Exception inner)
        {
            logger?.LogDebug(inner, "Recording StartCommandWork failure skipped for '{WorkId}'.", workId);
        }
    }

    private static string Clip(string? text, int max)
        => string.IsNullOrEmpty(text) ? string.Empty : (text.Length <= max ? text : text[..max] + "\n...[truncated]...");
}
