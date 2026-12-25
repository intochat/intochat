using System.ComponentModel;
using IntoChat.Signals;
using IntoChat.Signals.Watch;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

namespace IntoChat.Kernel.Mcp.Tools;

internal sealed record SignalWaitResult(
    bool Received,
    bool TimedOut,
    long ElapsedMs,
    WorkUpdated? Signal = null);

[McpServerToolType]
internal sealed partial class SignalTools(
    ISignalWatch watch,
    McpCaller caller,
    ILogger<SignalTools> logger)
    : KernelToolBase(caller, logger)
{
    internal const string WaitName = "signals_wait";

    [McpServerTool(Name = WaitName), Description("Wait for a WorkUpdated signal on the authenticated brain's signal stream.")]
    public Task<CallToolResult> Wait(
        [Description("Optional work id to filter incoming WorkUpdated signals.")] string? workId = null,
        [Description("Maximum seconds to wait before timing out (1-1800).")] int timeoutSeconds = 30,
        CancellationToken cancellationToken = default)
        => ExecuteAsync<SignalTools>(async () =>
        {
            _ = StampNonGuest(WaitName);
            WorkUpdated? received = null;
            var result = await ReactiveWaitCore.AwaitSignalStreamAsync<WorkUpdated, SignalWaitResult>(
                NeuronTarget.All,
                watch,
                timeoutSeconds,
                sig => CaptureMatch(sig, workId, ref received),
                static _ => Task.FromResult<SignalWaitResult?>(null),
                _ => Task.FromResult(Volatile.Read(ref received) is { } matched
                    ? new SignalWaitResult(true, false, 0, matched)
                    : null),
                (elapsed, _) => Task.FromResult(new SignalWaitResult(false, true, elapsed)),
                (elapsed, _) => Task.FromResult(new SignalWaitResult(false, false, elapsed)),
                ex => Warn_Signal_watch_failed(Logger, ex),
                cancellationToken).ConfigureAwait(false);
            return McpToolResults.Json(result, KernelMcpJsonContext.Default.SignalWaitResult);
        });

    private static bool CaptureMatch(WorkUpdated signal, string? workId, ref WorkUpdated? received)
    {
        if (!string.IsNullOrWhiteSpace(workId) && !string.Equals(signal.WorkId, workId, StringComparison.Ordinal))
        {
            return false;
        }

        Volatile.Write(ref received, signal);
        return true;
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Signal watch stream failed.")]
    private static partial void Warn_Signal_watch_failed(ILogger logger, Exception exception);
}
