using DigitalBrain.Access;
using DigitalBrain.Caching;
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
        BoundedCache<string, DevBoxCommandResult> resultCache,
        ILogger? logger,
        string workId,
        string brainId,
        string workspaceRoot,
        string executable,
        string[] args,
        string? workingSubdir,
        int clampedTimeout)
        => Task.Run(async () =>
        {
            try
            {
                var resp = await localExecutor.ExecuteAsync(
                    new DevBoxAgentRequest(workId, brainId, "ino-wb", "exec", WorkspaceRoot: workspaceRoot,
                        Executable: executable, Args: args, WorkingSubdir: workingSubdir, TimeoutSeconds: clampedTimeout),
                    CancellationToken.None).ConfigureAwait(false);
                var res = resp.CommandResult ?? new DevBoxCommandResult(resp.Ok ? 0 : 1, string.Empty, resp.Error ?? string.Empty, 0);
                resultCache.Set(workId, res);
                await ReportOutcomeAsync(edge, capturedCaller, workProxy, workId, clampedTimeout, resp, res).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                logger?.LogDebug(ex, "Background StartCommandWork '{WorkId}' faulted.", workId);
                await SafeFailAsync(edge, capturedCaller, workProxy, workId, ex.Message, logger).ConfigureAwait(false);
            }
        }, CancellationToken.None);

    private static async Task ReportOutcomeAsync(
        EdgeAuthority? edge, Caller? capturedCaller, IWork workProxy, string workId, int timeout,
        DevBoxAgentResponse resp, DevBoxCommandResult res)
    {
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
}
