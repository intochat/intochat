using IntoChat.OS.Modules.AI.Memory;

namespace IntoChat.OS.Modules.AI.Orchestration;

internal static partial class MissionAggregate
{
    public const int MaxMissions = 256;

    public static (MissionSnapshot Snapshot, MissionStageReady[] ReadySignals) Create(MissionPlanSpec spec, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(spec);
        ArgumentException.ThrowIfNullOrWhiteSpace(spec.Owner);
        ArgumentException.ThrowIfNullOrWhiteSpace(spec.Key);
        ArgumentException.ThrowIfNullOrWhiteSpace(spec.Title);
        ArgumentException.ThrowIfNullOrWhiteSpace(spec.ConversationKey);
        if (spec.Stages is not { Length: > 0 })
        {
            throw new ArgumentException("A mission plan requires at least one stage.", nameof(spec));
        }

        ValidateAcyclicDagAndDisjointPaths(spec.Stages);
        var missionId = WorkId.From(spec.Owner, spec.Key).Value;
        var stages = new MissionStageSnapshot[spec.Stages.Length];
        var ready = new List<MissionStageReady>(spec.Stages.Length);

        for (var i = 0; i < spec.Stages.Length; i++)
        {
            var s = spec.Stages[i];
            var deps = NormalizeDeps(s.DependsOn);
            var owned = NormalizePaths(s.OwnedPaths);
            var isReady = deps.Length == 0;
            stages[i] = new MissionStageSnapshot(
                s.StageId.Trim(),
                s.Title.Trim(),
                string.IsNullOrWhiteSpace(s.SpecialistId) ? "ino" : s.SpecialistId.Trim(),
                s.Objective?.Trim() ?? s.Title.Trim(),
                deps,
                isReady ? MissionStageStatus.Ready : MissionStageStatus.Pending,
                s.Isolation,
                s.Verification,
                StartedAt: isReady ? now : null,
                OwnedPaths: owned,
                AttemptCount: 0,
                MaxRetries: Math.Clamp(s.MaxRetries, 0, 5),
                StageTimeoutSeconds: Math.Clamp(s.StageTimeoutSeconds <= 0 ? 300 : s.StageTimeoutSeconds, 10, 3_600),
                LastHeartbeatAt: isReady ? now : null);

            if (isReady)
            {
                ready.Add(ToReadySignal(missionId, stages[i], stages, spec.ConversationKey.Trim(), attempt: 1));
            }
        }

        var snapshot = new MissionSnapshot(
            missionId, spec.Owner.Trim(), spec.Key.Trim(), spec.Title.Trim(), spec.ConversationKey.Trim(),
            MissionStatus.Running, stages, [], null, now, null);
        return (snapshot, [.. ready]);
    }

    public static MissionSnapshot AttachLease(MissionSnapshot mission, string stageId, WorkspaceLease lease)
    {
        EnsureMutable(mission);
        ArgumentNullException.ThrowIfNull(lease);
        ArgumentException.ThrowIfNullOrWhiteSpace(lease.WorktreeId);
        var idx = RequireStageIndex(mission, stageId);
        var stages = (MissionStageSnapshot[])mission.Stages.Clone();
        stages[idx] = stages[idx] with { Lease = lease };
        var leases = mission.ActiveLeases
            .Where(l => !string.Equals(l.WorktreeId, lease.WorktreeId, StringComparison.OrdinalIgnoreCase))
            .Append(lease)
            .ToArray();
        return mission with { Stages = stages, ActiveLeases = leases };
    }

    public static MissionSnapshot StartStage(MissionSnapshot mission, string stageId, DateTimeOffset now)
    {
        EnsureMutable(mission);
        var idx = RequireStageIndex(mission, stageId);
        var current = mission.Stages[idx];
        if (current.Status is MissionStageStatus.Pending)
        {
            throw new InvalidOperationException($"Stage '{stageId}' still has unfinished upstream dependencies.");
        }

        if (current.Status is MissionStageStatus.Succeeded or MissionStageStatus.Failed)
        {
            return mission;
        }

        var stages = (MissionStageSnapshot[])mission.Stages.Clone();
        stages[idx] = current with
        {
            Status = MissionStageStatus.Running,
            AttemptCount = Math.Max(1, current.AttemptCount + (current.Status == MissionStageStatus.Ready ? 1 : 0)),
            StartedAt = current.StartedAt ?? now,
            LastHeartbeatAt = now,
        };
        return mission with { Status = MissionStatus.Running, Stages = stages };
    }

    public static MissionSnapshot RenewHeartbeat(MissionSnapshot mission, string stageId, string? progressNote, DateTimeOffset now)
    {
        EnsureMutable(mission);
        var idx = RequireStageIndex(mission, stageId);
        var current = mission.Stages[idx];
        if (current.Status is not (MissionStageStatus.Running or MissionStageStatus.Ready))
        {
            return mission;
        }

        var stages = (MissionStageSnapshot[])mission.Stages.Clone();
        stages[idx] = current with
        {
            LastHeartbeatAt = now,
            Summary = !string.IsNullOrWhiteSpace(progressNote) ? progressNote.Trim() : current.Summary,
        };
        return mission with { Stages = stages };
    }

    public static (MissionSnapshot Next, MissionStageReady[] NewlyReady, WorkspaceLease[] LeasesToFinalize) CompleteStage(
        MissionSnapshot mission,
        string stageId,
        MissionStageOutcome outcome,
        DateTimeOffset now)
    {
        EnsureMutable(mission);
        ArgumentNullException.ThrowIfNull(outcome);
        var idx = RequireStageIndex(mission, stageId);
        var current = mission.Stages[idx];
        if (current.Status == MissionStageStatus.Pending)
        {
            throw new InvalidOperationException($"Cannot complete pending stage '{stageId}' before upstream dependencies succeed.");
        }

        EnforceVerificationGate(current, outcome);
        var stages = (MissionStageSnapshot[])mission.Stages.Clone();
        var effectiveLease = outcome.Lease ?? current.Lease;
        stages[idx] = current with
        {
            Status = MissionStageStatus.Succeeded,
            Summary = outcome.Summary,
            Receipt = outcome.Receipt ?? current.Receipt,
            Lease = effectiveLease,
            Artifacts = outcome.Artifacts ?? current.Artifacts,
            AttemptCount = Math.Max(1, current.AttemptCount),
            StartedAt = current.StartedAt ?? now,
            LastHeartbeatAt = now,
            FinishedAt = now,
        };

        var activeLeases = effectiveLease is not null
            ? mission.ActiveLeases.Where(l => !string.Equals(l.WorktreeId, effectiveLease.WorktreeId, StringComparison.OrdinalIgnoreCase)).Append(effectiveLease).ToArray()
            : mission.ActiveLeases;

        var byId = stages.ToDictionary(static s => s.StageId, StringComparer.Ordinal);
        var newlyReady = new List<MissionStageReady>();
        for (var i = 0; i < stages.Length; i++)
        {
            var candidate = stages[i];
            if (candidate.Status == MissionStageStatus.Pending
                && candidate.DependsOn.All(dep => byId.TryGetValue(dep, out var parent) && parent.Status == MissionStageStatus.Succeeded))
            {
                stages[i] = candidate with { Status = MissionStageStatus.Ready, StartedAt = now, LastHeartbeatAt = now };
                byId[candidate.StageId] = stages[i];
                newlyReady.Add(ToReadySignal(mission.MissionId, stages[i], stages, mission.ConversationKey, attempt: 1));
            }
        }

        var allDone = stages.All(static s => s.Status == MissionStageStatus.Succeeded);
        var nextStatus = allDone
            ? MissionStatus.Succeeded
            : (newlyReady.Count > 0 || stages.Any(static s => s.Status is MissionStageStatus.Ready or MissionStageStatus.Running)
                ? MissionStatus.Running
                : MissionStatus.WaitingOnStages);
        var next = mission with
        {
            Status = nextStatus,
            Stages = stages,
            ActiveLeases = activeLeases,
            FinishedAt = allDone ? now : null,
        };
        return (next, [.. newlyReady], allDone ? activeLeases : []);
    }

    public static (MissionSnapshot Next, WorkspaceLease[] LeasesToCleanup) FailOrCancel(
        MissionSnapshot mission,
        string? stageId,
        string reason,
        bool cancelled,
        DateTimeOffset now)
    {
        if (mission.Status is MissionStatus.Succeeded or MissionStatus.Failed or MissionStatus.Cancelled)
        {
            return (mission, []);
        }

        var stages = (MissionStageSnapshot[])mission.Stages.Clone();
        for (var i = 0; i < stages.Length; i++)
        {
            if (stageId is not null && string.Equals(stages[i].StageId, stageId.Trim(), StringComparison.Ordinal))
            {
                stages[i] = stages[i] with { Status = MissionStageStatus.Failed, Error = reason, FinishedAt = now };
            }
            else if (stages[i].Status is MissionStageStatus.Pending or MissionStageStatus.Ready or MissionStageStatus.Running)
            {
                stages[i] = stages[i] with { Status = MissionStageStatus.Skipped, FinishedAt = now };
            }
        }

        var next = mission with
        {
            Status = cancelled ? MissionStatus.Cancelled : MissionStatus.Failed,
            Stages = stages,
            Error = reason,
            FinishedAt = now,
        };
        return (next, mission.ActiveLeases);
    }
}
