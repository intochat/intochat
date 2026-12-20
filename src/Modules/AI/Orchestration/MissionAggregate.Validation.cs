using IntoChat.OS.Modules.AI.Memory;

namespace IntoChat.OS.Modules.AI.Orchestration;

internal static partial class MissionAggregate
{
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
            snapshot.MissionId,
            snapshot.Owner,
            snapshot.Key,
            snapshot.Title,
            snapshot.ConversationKey,
            phase,
            done,
            snapshot.Stages.Length,
            done,
            snapshot.Error,
            snapshot.StartedAt,
            snapshot.FinishedAt);
    }

    private static void EnforceVerificationGate(MissionStageSnapshot stage, MissionStageOutcome outcome)
    {
        if (stage.Verification != VerificationPolicy.None && outcome.Receipt is not { Passed: true, ErrorCount: 0 })
        {
            throw new InvalidOperationException(
                $"Stage '{stage.StageId}' requires passing verification policy '{stage.Verification}' (Passed=true, ErrorCount=0) before completion.");
        }
    }

    private static MissionStageReady ToReadySignal(string missionId, MissionStageSnapshot stage, string convKey)
        => new(missionId, stage.StageId, stage.SpecialistId, stage.Title, stage.Objective, convKey);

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

    private static void ValidateAcyclicDag(MissionStageSpec[] stages)
    {
        var ids = new HashSet<string>(StringComparer.Ordinal);
        foreach (var s in stages)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(s.StageId);
            if (!ids.Add(s.StageId.Trim()))
            {
                throw new ArgumentException($"Duplicate stage id '{s.StageId}'.", nameof(stages));
            }
        }

        var adj = stages.ToDictionary(static s => s.StageId.Trim(), static s => NormalizeDeps(s.DependsOn), StringComparer.Ordinal);
        foreach (var (id, deps) in adj)
        {
            foreach (var dep in deps)
            {
                if (!ids.Contains(dep))
                {
                    throw new ArgumentException($"Stage '{id}' depends on unknown stage '{dep}'.", nameof(stages));
                }
            }
        }

        var state = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var id in ids)
        {
            if (HasCycle(id, adj, state))
            {
                throw new ArgumentException($"Mission stage graph contains a dependency cycle involving '{id}'.", nameof(stages));
            }
        }
    }

    private static bool HasCycle(string node, Dictionary<string, string[]> adj, Dictionary<string, int> state)
    {
        if (state.TryGetValue(node, out var mark))
        {
            return mark == 1;
        }

        state[node] = 1;
        foreach (var dep in adj[node])
        {
            if (HasCycle(dep, adj, state))
            {
                return true;
            }
        }

        state[node] = 2;
        return false;
    }
}
