using System.ComponentModel;
using System.Diagnostics;
using DigitalBrain;
using DigitalBrain.Neurons;
using DigitalBrain.Signals.Watch;
using IntoChat.OS.Modules.AI.Orchestration;
using Microsoft.Extensions.Logging;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

namespace IntoChat.OS.Kernel.Mcp.Tools;

public sealed partial record McpMissionAwaitResult(
    string MissionId,
    string Status,
    bool Settled,
    bool TimedOut,
    int CompletedStages,
    int TotalStages,
    string? Error,
    long ElapsedMs,
    MissionSnapshot? Snapshot);

internal sealed partial class ReactiveWaitTools
{
    public const string MissionAwaitName = "mission_await";

    [McpServerTool(Name = MissionAwaitName), Description("Reactively await an IMissionOrchestrator mission until it reaches a terminal status (Succeeded, Failed, Cancelled), using zero-polling ISignalWatch over MissionChanged.")]
    public Task<CallToolResult> AwaitMission(
        [Description("MissionId returned by IMissionOrchestrator.PlanMission or mission-planner skill.")] string missionId,
        [Description("Maximum seconds to wait before returning TimedOut=true with the latest MissionSnapshot (1..1800).")] int timeoutSeconds = 300,
        CancellationToken cancellationToken = default)
        => ExecuteAsync<ReactiveWaitTools>(async () =>
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(missionId);
            var stamp = Stamp(MissionAwaitName);
            var orch = brain.Get<IMissionOrchestrator>(new NeuronId(stamp.Brain, "ai.orchestration", IMissionOrchestrator.DefaultKey));
            var result = await AwaitMissionCoreAsync(orch, watch, missionId.Trim(), timeoutSeconds, Logger, cancellationToken).ConfigureAwait(false);
            return McpToolResults.Json(result, KernelMcpJsonContext.Default.McpMissionAwaitResult);
        });

    internal static async Task<McpMissionAwaitResult> AwaitMissionCoreAsync(
        IMissionOrchestrator orch,
        ISignalWatch watch,
        string missionId,
        int timeoutSeconds,
        ILogger logger,
        CancellationToken ct)
    {
        var sw = Stopwatch.StartNew();
        return await ReactiveWaitCore.AwaitSignalStreamAsync<MissionChanged, McpMissionAwaitResult>(
            orch,
            watch,
            timeoutSeconds,
            sig => string.Equals(sig.MissionId, missionId, StringComparison.Ordinal),
            _ => Task.FromResult<McpMissionAwaitResult?>(null),
            async waitCt =>
            {
                var snap = await orch.InspectMission(missionId, waitCt).ConfigureAwait(false)
                    ?? throw new KeyNotFoundException($"Mission '{missionId}' was not found.");
                return IsMissionTerminal(snap) ? ToMissionResult(snap, settled: true, timedOut: false, sw.ElapsedMilliseconds) : null;
            },
            async (elapsed, token) => BuildMissionFallback(await orch.InspectMission(missionId, token).ConfigureAwait(false), missionId, timedOut: true, elapsed, "Timed out waiting for mission."),
            async (elapsed, token) => BuildMissionFallback(await orch.InspectMission(missionId, token).ConfigureAwait(false), missionId, timedOut: false, elapsed, "Signal stream ended."),
            ex => WarnWatchingMissionChanged(logger, ex),
            ct).ConfigureAwait(false);
    }

    private static bool IsMissionTerminal(MissionSnapshot snap)
        => snap.Status is MissionStatus.Succeeded or MissionStatus.Failed or MissionStatus.Cancelled;

    private static McpMissionAwaitResult BuildMissionFallback(
        MissionSnapshot? latest,
        string missionId,
        bool timedOut,
        long elapsedMs,
        string missingReason)
    {
        if (latest is not null && IsMissionTerminal(latest))
        {
            return ToMissionResult(latest, settled: true, timedOut: false, elapsedMs);
        }

        return latest is not null
            ? ToMissionResult(latest, settled: false, timedOut: timedOut, elapsedMs)
            : new McpMissionAwaitResult(missionId, "unknown", false, timedOut, 0, 0, missingReason, elapsedMs, null);
    }

    private static McpMissionAwaitResult ToMissionResult(MissionSnapshot snap, bool settled, bool timedOut, long elapsedMs)
        => new(
            snap.MissionId,
            snap.Status.ToString(),
            settled,
            timedOut,
            snap.Stages.Count(static s => s.Status == MissionStageStatus.Succeeded),
            snap.Stages.Length,
            snap.Error,
            elapsedMs,
            snap);

    [LoggerMessage(Level = LogLevel.Warning, Message = "watching MissionChanged signals in mission_await")]
    private static partial void WarnWatchingMissionChanged(ILogger logger, Exception exception);
}
