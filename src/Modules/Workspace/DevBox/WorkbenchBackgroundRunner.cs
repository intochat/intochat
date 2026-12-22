using System.Collections.Concurrent;
using IntoChat.OS.Access;
using IntoChat.OS.Modules.AI;
using IntoChat.OS.Modules.Apps.DevBox;
using Microsoft.Extensions.Logging;

namespace IntoChat.OS.Modules.Workspace.DevBox;

internal static class WorkbenchBackgroundRunner
{
    public static Task Launch(
        ILocalDevBoxExecutor localExecutor,
        EdgeAuthority? edge,
        Caller? capturedCaller,
        IOrchestrator orchProxy,
        IInoWorkbench selfProxy,
        ConcurrentDictionary<string, CancellationTokenSource> runningCts,
        ILogger? logger,
        string orchestrationId,
        string brainId,
        string workspaceRoot,
        string executable,
        string[] args,
        string? workingSubdir,
        int clampedTimeout)
    {
        var cts = new CancellationTokenSource(TimeSpan.FromSeconds(clampedTimeout + 10));
        runningCts[orchestrationId] = cts;

        return Task.Run(async () =>
        {
            try
            {
                var resp = await localExecutor.ExecuteAsync(
                    new DevBoxAgentRequest(orchestrationId, brainId, "ino-wb", "exec", WorkspaceRoot: workspaceRoot,
                        Executable: executable, Args: args, WorkingSubdir: workingSubdir, TimeoutSeconds: clampedTimeout),
                    cts.Token).ConfigureAwait(false);
                var res = resp.CommandResult ?? new DevBoxCommandResult(resp.Ok ? 0 : 1, string.Empty, resp.Error ?? string.Empty, 0);
                await PersistAndReportAsync(edge, capturedCaller, selfProxy, orchProxy, orchestrationId, clampedTimeout, resp, res, logger).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                var cancelledRes = new DevBoxCommandResult(130, string.Empty, "Cancelled by caller.", 0, TimedOut: false);
                await SafeRecordResultAsync(edge, capturedCaller, selfProxy, orchestrationId, cancelledRes, logger).ConfigureAwait(false);
                await SafeCancelAsync(edge, capturedCaller, orchProxy, orchestrationId, logger).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                logger?.LogDebug(ex, "Background StartCommandWork '{OrchestrationId}' faulted.", orchestrationId);
                var faultRes = new DevBoxCommandResult(1, string.Empty, ex.Message, 0);
                await SafeRecordResultAsync(edge, capturedCaller, selfProxy, orchestrationId, faultRes, logger).ConfigureAwait(false);
                await SafeFailAsync(edge, capturedCaller, orchProxy, orchestrationId, ex.Message, logger).ConfigureAwait(false);
            }
            finally
            {
                if (runningCts.TryRemove(orchestrationId, out var removed))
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
        IOrchestrator orchProxy,
        string orchestrationId,
        int timeout,
        DevBoxAgentResponse resp,
        DevBoxCommandResult res,
        ILogger? logger)
    {
        await SafeRecordResultAsync(edge, capturedCaller, selfProxy, orchestrationId, res, logger).ConfigureAwait(false);
        using var scope = edge is not null && capturedCaller is not null ? edge.Enter(capturedCaller) : null;
        if (resp.Ok && res.ExitCode == 0 && !res.TimedOut)
        {
            await orchProxy.UpdateTask(new OrchestrationTaskPatch(IOrchestrator.MainTaskId, TaskPhase.Completed, DoneSteps: 1), CancellationToken.None).ConfigureAwait(false);
            return;
        }

        var err = res.TimedOut
            ? $"Timed out after {timeout}s."
            : (!string.IsNullOrWhiteSpace(resp.Error) ? resp.Error : $"Command exited with code {res.ExitCode}.");
        await orchProxy.UpdateTask(new OrchestrationTaskPatch(IOrchestrator.MainTaskId, TaskPhase.Failed, Error: err), CancellationToken.None).ConfigureAwait(false);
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
        EdgeAuthority? edge, Caller? capturedCaller, IOrchestrator orchProxy, string orchestrationId, ILogger? logger)
    {
        try
        {
            using var scope = edge is not null && capturedCaller is not null ? edge.Enter(capturedCaller) : null;
            _ = await orchProxy.Steer(new OrchestrationSteer(SteerAction.Cancel, Input: "Cancelled via CancelCommandWork."), CancellationToken.None).ConfigureAwait(false);
        }
        catch (Exception inner)
        {
            logger?.LogDebug(inner, "Recording StartCommandWork cancellation skipped for '{OrchestrationId}'.", orchestrationId);
        }
    }

    private static async Task SafeFailAsync(
        EdgeAuthority? edge, Caller? capturedCaller, IOrchestrator orchProxy, string orchestrationId, string message, ILogger? logger)
    {
        try
        {
            using var scope = edge is not null && capturedCaller is not null ? edge.Enter(capturedCaller) : null;
            await orchProxy.UpdateTask(new OrchestrationTaskPatch(IOrchestrator.MainTaskId, TaskPhase.Failed, Error: message), CancellationToken.None).ConfigureAwait(false);
        }
        catch (Exception inner)
        {
            logger?.LogDebug(inner, "Recording StartCommandWork failure skipped for '{OrchestrationId}'.", orchestrationId);
        }
    }

    private static string Clip(string? text, int max)
        => string.IsNullOrEmpty(text) ? string.Empty : (text.Length <= max ? text : text[..max] + "\n...[truncated]...");
}
