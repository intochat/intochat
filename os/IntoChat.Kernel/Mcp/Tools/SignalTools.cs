using System.ComponentModel;
using IntoChat.Sdk.Tools;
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
internal sealed class SignalTools(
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
            var outcome = await watch.WaitFirstAsync<WorkUpdated>(
                NeuronTarget.All,
                TimeSpan.FromSeconds(Math.Clamp(timeoutSeconds, 1, 1_800)),
                predicate: sig => string.IsNullOrWhiteSpace(workId) || string.Equals(sig.WorkId, workId, StringComparison.Ordinal),
                cancellationToken: cancellationToken).ConfigureAwait(false);
            var result = new SignalWaitResult(outcome.Received, outcome.TimedOut, outcome.ElapsedMs, outcome.Signal);
            return McpToolResults.Json(result, KernelMcpJsonContext.Default.SignalWaitResult);
        });
}
