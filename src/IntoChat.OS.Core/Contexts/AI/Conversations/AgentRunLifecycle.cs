using IntoChat.OS.Modules.AI.Agents;
using IntoChat.OS.Modules.Flutter.Conversations;

namespace IntoChat.OS.Modules.AI.Conversations;

/// <summary>
/// DDD state-machine invariants for <see cref="AgentRun"/> transitions inside <see cref="ConversationState"/>.
/// Guarantees that terminal runs (<see cref="AgentRunStatus.Cancelled"/>, <see cref="AgentRunStatus.Failed"/>,
/// <see cref="AgentRunStatus.Completed"/>, <see cref="AgentRunStatus.Interrupted"/>) are never resurrected or
/// overwritten by out-of-order interleaved RPCs, that a late failure for an older run never cancels a newer
/// active run, and that <c>Stop()</c> arriving between <c>Say()</c> and <c>BeginReply()</c> tombstones the run.
/// </summary>
internal static class AgentRunLifecycle
{
    public const int MaxTombstones = 64;

    public static bool IsTerminal(AgentRunStatus status) =>
        status is AgentRunStatus.Completed
               or AgentRunStatus.Failed
               or AgentRunStatus.Cancelled
               or AgentRunStatus.Interrupted;

    public static bool IsTombstoned(ConversationState state, string runId)
    {
        if (string.IsNullOrWhiteSpace(runId))
        {
            return false;
        }

        return state.CancelledRunIds.Contains(runId, StringComparer.Ordinal)
            || state.Runs.Any(r => string.Equals(r.RunId, runId, StringComparison.Ordinal) && IsTerminal(r.Status));
    }

    public static (ConversationState Next, ReplyHandle Started, bool PreCancelled) Begin(
        ConversationState state,
        string runId,
        EntryId entryId,
        string agentHandle,
        DateTimeOffset now,
        string? traceId)
    {
        if (IsTombstoned(state, runId))
        {
            return (state, new ReplyHandle(runId, entryId, agentHandle, state.Revision), PreCancelled: true);
        }

        var activeRun = new AgentRun(runId, AgentRunStatus.Running, state.ActiveRun?.UserText ?? string.Empty, now)
        {
            TraceId = traceId,
        };
        var next = state with { PostureLocked = true, ActiveRun = activeRun };
        return (next, new ReplyHandle(runId, entryId, agentHandle, next.Revision), PreCancelled: false);
    }

    public static (ConversationState Next, bool Applied) TryFail(
        ConversationState state,
        string runId,
        string error,
        DateTimeOffset now)
    {
        if (IsTombstoned(state, runId))
        {
            return (state, Applied: false);
        }

        if (state.ActiveRun is not { } open || !string.Equals(open.RunId, runId, StringComparison.Ordinal))
        {
            return (state, Applied: false);
        }

        if (string.Equals(error?.Trim(), "Stopped by caller.", StringComparison.OrdinalIgnoreCase))
        {
            var cancelled = open with
            {
                Status = AgentRunStatus.Cancelled,
                EndedAt = now,
                Error = null,
            };
            var nextCancelled = state with
            {
                ActiveRun = null,
                Replacing = null,
                CancelledRunIds = RememberTombstone(state.CancelledRunIds, open.RunId),
                Runs = ConversationSupport.KeepRun(state.Runs, cancelled),
            };
            return (nextCancelled, Applied: true);
        }

        var closed = open with
        {
            Status = AgentRunStatus.Failed,
            EndedAt = now,
            Error = string.IsNullOrWhiteSpace(error) ? "Agent turn failed." : error.Trim(),
        };
        var next = state with
        {
            ActiveRun = null,
            Replacing = null,
            Runs = ConversationSupport.KeepRun(state.Runs, closed),
        };
        return (next, Applied: true);
    }

    public static (ConversationState Next, string? CancelledRunId, bool StateChanged) Stop(
        ConversationState state,
        string? pendingWatchdogRunId,
        string? partialReply,
        DateTimeOffset now)
    {
        if (state.ActiveRun is { } open)
        {
            var closed = open with
            {
                Status = AgentRunStatus.Cancelled,
                EndedAt = now,
                Error = null,
                Reply = partialReply,
            };
            var next = state with
            {
                ActiveRun = null,
                Replacing = null,
                CancelledRunIds = RememberTombstone(state.CancelledRunIds, open.RunId),
                Runs = ConversationSupport.KeepRun(state.Runs, closed),
            };
            return (next, open.RunId, StateChanged: true);
        }

        if (!string.IsNullOrWhiteSpace(pendingWatchdogRunId))
        {
            var cleanPending = pendingWatchdogRunId.Trim();
            if (!IsTombstoned(state, cleanPending))
            {
                var tombstoned = new AgentRun(cleanPending, AgentRunStatus.Cancelled, string.Empty, now)
                {
                    EndedAt = now,
                    Error = null,
                };
                var next = state with
                {
                    Replacing = null,
                    CancelledRunIds = RememberTombstone(state.CancelledRunIds, cleanPending),
                    Runs = ConversationSupport.KeepRun(state.Runs, tombstoned),
                };
                return (next, cleanPending, StateChanged: true);
            }
        }

        return (state, null, StateChanged: false);
    }

    public static string[] RememberTombstone(string[] existing, string runId)
    {
        if (string.IsNullOrWhiteSpace(runId))
        {
            return existing;
        }

        return [.. existing.Where(id => !string.Equals(id, runId, StringComparison.Ordinal)).TakeLast(MaxTombstones - 1), runId];
    }
}
