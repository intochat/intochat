using IntoChat.OS.Modules.AI.Memory;

namespace IntoChat.OS.Modules.AI.Orchestration;

internal static partial class MissionAggregate
{
    public static (MissionSnapshot Next, MissionStageReady[] RetrySignals, WorkspaceLease[] LeasesToCleanup, bool Changed) SweepStalled(
        MissionSnapshot mission,
        DateTimeOffset now,
        bool forceResumeOnActivation = false)
    {
        if (mission.Status is MissionStatus.Succeeded or MissionStatus.Failed or MissionStatus.Cancelled)
        {
            return (mission, [], [], false);
        }

        var stages = (MissionStageSnapshot[])mission.Stages.Clone();
        var retries = new List<MissionStageReady>();
        var changed = false;

        for (var i = 0; i < stages.Length; i++)
        {
            var s = stages[i];
            if (s.Status is not (MissionStageStatus.Running or MissionStageStatus.Ready))
            {
                continue;
            }

            var anchor = s.LastHeartbeatAt ?? s.StartedAt ?? mission.StartedAt;
            var timeoutSec = Math.Max(10, s.StageTimeoutSeconds);
            var stalled = (forceResumeOnActivation && s.Status == MissionStageStatus.Running)
                || (now - anchor).TotalSeconds >= timeoutSec;
            if (!stalled)
            {
                continue;
            }

            if (s.AttemptCount <= s.MaxRetries)
            {
                var nextAttempt = s.AttemptCount + 1;
                stages[i] = s with
                {
                    Status = MissionStageStatus.Ready,
                    LastHeartbeatAt = now,
                    Error = $"Retry #{nextAttempt} after stage stall/restart.",
                };
                retries.Add(ToReadySignal(mission.MissionId, stages[i], stages, mission.ConversationKey, nextAttempt));
                changed = true;
            }
            else
            {
                var (failed, leases) = FailOrCancel(
                    mission with { Stages = stages },
                    s.StageId,
                    $"Stage '{s.StageId}' stalled after {s.AttemptCount} attempt(s) (timeout {timeoutSec}s).",
                    cancelled: false,
                    now);
                return (failed, [], leases, true);
            }
        }

        return changed ? (mission with { Stages = stages }, [.. retries], [], true) : (mission, [], [], false);
    }

    public static MissionChanged ToChangedSignal(MissionSnapshot snapshot)
        => new(
            snapshot.MissionId,
            snapshot.Owner,
            snapshot.Title,
            snapshot.ConversationKey,
            snapshot.Status,
            snapshot.Stages.Count(static s => s.Status == MissionStageStatus.Succeeded),
            snapshot.Stages.Length,
            snapshot.Error);

    public static WorkSnapshot ToWorkProjection(MissionSnapshot snapshot)
    {
        var done = snapshot.Stages.Count(static s => s.Status == MissionStageStatus.Succeeded);
        var phase = snapshot.Status switch
        {
            MissionStatus.Succeeded => "completed",
            MissionStatus.Failed => "failed",
            MissionStatus.Cancelled => "cancelled",
            MissionStatus.WaitingOnStages => "blocked",
            _ => "running",
        };
        return new WorkSnapshot(
            snapshot.MissionId, snapshot.Owner, snapshot.Key, snapshot.Title, snapshot.ConversationKey,
            phase, done, snapshot.Stages.Length, done, snapshot.Error, snapshot.StartedAt, snapshot.FinishedAt);
    }

    private static void EnforceVerificationGate(MissionStageSnapshot stage, MissionStageOutcome outcome)
    {
        if (stage.Verification != VerificationPolicy.None && outcome.Receipt is not { Passed: true, ErrorCount: 0 })
        {
            throw new InvalidOperationException(
                $"Stage '{stage.StageId}' requires passing verification policy '{stage.Verification}' (Passed=true, ErrorCount=0) before completion.");
        }
    }

    private static MissionStageReady ToReadySignal(
        string missionId,
        MissionStageSnapshot stage,
        MissionStageSnapshot[] allStages,
        string convKey,
        int attempt)
    {
        var upstream = stage.DependsOn.Length == 0
            ? null
            : allStages
                .Where(s => s is not null && stage.DependsOn.Contains(s.StageId, StringComparer.Ordinal) && !string.IsNullOrWhiteSpace(s.Summary))
                .Select(static s => $"[{s.StageId}]: {s.Summary}")
                .ToArray();
        return new MissionStageReady(
            missionId, stage.StageId, stage.SpecialistId, stage.Title, stage.Objective, convKey,
            stage.OwnedPaths, upstream is { Length: > 0 } ? upstream : null, attempt);
    }

    private static void EnsureMutable(MissionSnapshot mission)
    {
        if (mission.Status is MissionStatus.Succeeded or MissionStatus.Failed or MissionStatus.Cancelled)
        {
            throw new InvalidOperationException($"Mission '{mission.MissionId}' is already terminal ('{mission.Status}').");
        }
    }

    private static int RequireStageIndex(MissionSnapshot mission, string stageId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(stageId);
        var idx = Array.FindIndex(mission.Stages, s => string.Equals(s.StageId, stageId.Trim(), StringComparison.Ordinal));
        return idx >= 0 ? idx : throw new ArgumentException($"Stage '{stageId}' does not exist in mission '{mission.MissionId}'.", nameof(stageId));
    }

    private static string[] NormalizeDeps(string[]? deps)
        => deps is { Length: > 0 }
            ? [.. deps.Where(static d => !string.IsNullOrWhiteSpace(d)).Select(static d => d.Trim()).Distinct(StringComparer.Ordinal)]
            : [];

    private static string[]? NormalizePaths(string[]? paths)
        => paths is { Length: > 0 }
            ? [.. paths.Where(static p => !string.IsNullOrWhiteSpace(p)).Select(static p => p.Trim().Replace('\\', '/').Trim('/')).Distinct(StringComparer.OrdinalIgnoreCase)]
            : null;

    private static void ValidateAcyclicDagAndDisjointPaths(MissionStageSpec[] stages)
    {
        var ids = new HashSet<string>(StringComparer.Ordinal);
        foreach (var s in stages)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(s.StageId);
            if (!ids.Add(s.StageId.Trim())) { throw new ArgumentException($"Duplicate stage id '{s.StageId}'.", nameof(stages)); }
        }

        var adj = stages.ToDictionary(static s => s.StageId.Trim(), static s => NormalizeDeps(s.DependsOn), StringComparer.Ordinal);
        foreach (var (id, deps) in adj)
        {
            foreach (var dep in deps)
            {
                if (!ids.Contains(dep)) { throw new ArgumentException($"Stage '{id}' depends on unknown stage '{dep}'.", nameof(stages)); }
            }
        }

        var state = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var id in ids)
        {
            if (HasCycle(id, adj, state)) { throw new ArgumentException($"Mission stage graph contains a dependency cycle involving '{id}'.", nameof(stages)); }
        }

        ValidateConcurrentOwnedPathsDisjoint(stages, adj);
    }

    private static void ValidateConcurrentOwnedPathsDisjoint(MissionStageSpec[] stages, Dictionary<string, string[]> adj)
    {
        for (var i = 0; i < stages.Length; i++)
        {
            var aPaths = NormalizePaths(stages[i].OwnedPaths);
            if (aPaths is not { Length: > 0 }) { continue; }
            var aId = stages[i].StageId.Trim();

            for (var j = i + 1; j < stages.Length; j++)
            {
                var bPaths = NormalizePaths(stages[j].OwnedPaths);
                if (bPaths is not { Length: > 0 }) { continue; }
                var bId = stages[j].StageId.Trim();

                if (!IsOrdered(aId, bId, adj) && !IsOrdered(bId, aId, adj) && PathsOverlap(aPaths, bPaths))
                {
                    throw new ArgumentException($"Concurrent stages '{aId}' and '{bId}' declare overlapping OwnedPaths.", nameof(stages));
                }
            }
        }
    }

    private static bool IsOrdered(string targetDep, string fromNode, Dictionary<string, string[]> adj)
    {
        var visited = new HashSet<string>(StringComparer.Ordinal);
        var stack = new Stack<string>(adj[fromNode]);
        while (stack.Count > 0)
        {
            var cur = stack.Pop();
            if (string.Equals(cur, targetDep, StringComparison.Ordinal)) { return true; }
            if (visited.Add(cur) && adj.TryGetValue(cur, out var next))
            {
                foreach (var n in next) { stack.Push(n); }
            }
        }

        return false;
    }

    private static bool PathsOverlap(string[] a, string[] b)
        => a.Any(pa => b.Any(pb => pa == "*" || pb == "*"
            || string.Equals(pa, pb, StringComparison.OrdinalIgnoreCase)
            || pa.StartsWith(pb + "/", StringComparison.OrdinalIgnoreCase)
            || pb.StartsWith(pa + "/", StringComparison.OrdinalIgnoreCase)));

    private static bool HasCycle(string node, Dictionary<string, string[]> adj, Dictionary<string, int> state)
    {
        if (state.TryGetValue(node, out var mark)) { return mark == 1; }
        state[node] = 1;
        foreach (var dep in adj[node]) { if (HasCycle(dep, adj, state)) { return true; } }
        state[node] = 2;
        return false;
    }
}
