using DigitalBrain;
using DigitalBrain.Contracts;
using Orleans;

namespace IntoChat.OS.Modules.AI.Orchestration;

public enum MissionStatus
{
    Queued = 0,
    Running = 1,
    WaitingOnStages = 2,
    Verifying = 3,
    Succeeded = 4,
    Failed = 5,
    Cancelled = 6,
}

public enum MissionStageStatus
{
    Pending = 0,
    Ready = 1,
    Running = 2,
    Succeeded = 3,
    Failed = 4,
    Skipped = 5,
}

public enum WorkspaceIsolation
{
    None = 0,
    SharedWorktree = 1,
    IsolatedWorktree = 2,
}

public enum VerificationPolicy
{
    None = 0,
    BuildAndDiagnostics = 1,
    AspireOtlpZeroError = 2,
}

[GenerateSerializer, Alias("ai.orchestration.workspace-lease")]
public sealed record WorkspaceLease(
    [property: Id(0)] string WorktreeId,
    [property: Id(1)] string BranchName,
    [property: Id(2)] bool MergeOnSuccess = true,
    [property: Id(3)] bool CleanupOnTerminal = true,
    [property: Id(4)] bool Cleaned = false);

[GenerateSerializer, Alias("ai.orchestration.verification-receipt")]
public sealed record VerificationReceipt(
    [property: Id(0)] bool Passed,
    [property: Id(1)] string Verifier,
    [property: Id(2)] string Summary,
    [property: Id(3)] int ErrorCount = 0);

[GenerateSerializer, Alias("ai.orchestration.stage-spec")]
public sealed record MissionStageSpec(
    [property: Id(0)] string StageId,
    [property: Id(1)] string Title,
    [property: Id(2)] string SpecialistId,
    [property: Id(3)] string Objective,
    [property: Id(4)] string[] DependsOn,
    [property: Id(5)] WorkspaceIsolation Isolation = WorkspaceIsolation.None,
    [property: Id(6)] VerificationPolicy Verification = VerificationPolicy.None,
    [property: Id(7)] string[]? OwnedPaths = null,
    [property: Id(8)] int MaxRetries = 2,
    [property: Id(9)] int StageTimeoutSeconds = 300);

[GenerateSerializer, Alias("ai.orchestration.plan-spec")]
public sealed record MissionPlanSpec(
    [property: Id(0)] string Owner,
    [property: Id(1)] string Key,
    [property: Id(2)] string Title,
    [property: Id(3)] string ConversationKey,
    [property: Id(4)] MissionStageSpec[] Stages);

[GenerateSerializer, Alias("ai.orchestration.stage-outcome")]
public sealed record MissionStageOutcome(
    [property: Id(0)] string Summary,
    [property: Id(1)] VerificationReceipt? Receipt = null,
    [property: Id(2)] WorkspaceLease? Lease = null,
    [property: Id(3)] string[]? Artifacts = null);

[GenerateSerializer, Alias("ai.orchestration.stage-snapshot")]
public sealed record MissionStageSnapshot(
    [property: Id(0)] string StageId,
    [property: Id(1)] string Title,
    [property: Id(2)] string SpecialistId,
    [property: Id(3)] string Objective,
    [property: Id(4)] string[] DependsOn,
    [property: Id(5)] MissionStageStatus Status,
    [property: Id(6)] WorkspaceIsolation Isolation,
    [property: Id(7)] VerificationPolicy Verification,
    [property: Id(8)] string? Summary = null,
    [property: Id(9)] string? Error = null,
    [property: Id(10)] VerificationReceipt? Receipt = null,
    [property: Id(11)] WorkspaceLease? Lease = null,
    [property: Id(12)] DateTimeOffset? StartedAt = null,
    [property: Id(13)] DateTimeOffset? FinishedAt = null,
    [property: Id(14)] string[]? OwnedPaths = null,
    [property: Id(15)] int AttemptCount = 0,
    [property: Id(16)] int MaxRetries = 2,
    [property: Id(17)] int StageTimeoutSeconds = 300,
    [property: Id(18)] DateTimeOffset? LastHeartbeatAt = null,
    [property: Id(19)] string[]? Artifacts = null);

[GenerateSerializer, Alias("ai.orchestration.mission-snapshot")]
public sealed record MissionSnapshot(
    [property: Id(0)] string MissionId,
    [property: Id(1)] string Owner,
    [property: Id(2)] string Key,
    [property: Id(3)] string Title,
    [property: Id(4)] string ConversationKey,
    [property: Id(5)] MissionStatus Status,
    [property: Id(6)] MissionStageSnapshot[] Stages,
    [property: Id(7)] WorkspaceLease[] ActiveLeases,
    [property: Id(8)] string? Error,
    [property: Id(9)] DateTimeOffset StartedAt,
    [property: Id(10)] DateTimeOffset? FinishedAt);

[Signal("mission.stage.ready")]
public sealed record MissionStageReady(
    string MissionId,
    string StageId,
    string SpecialistId,
    string Title,
    string Objective,
    string ConversationKey,
    string[]? OwnedPaths = null,
    string[]? UpstreamSummaries = null,
    int Attempt = 1) : Signal;

[Signal("mission.changed")]
public sealed record MissionChanged(
    string MissionId,
    string Owner,
    string Title,
    string ConversationKey,
    MissionStatus Status,
    int CompletedStages,
    int TotalStages,
    string? Error = null) : Signal;

[NeuronAlias("ai.orchestration"), DefaultNeuronType("ai.orchestration"), DefaultNeuronKey(DefaultKey)]
public interface IMissionOrchestrator
{
    const string DefaultKey = "default";

    Task<MissionSnapshot> PlanMission(MissionPlanSpec spec, CancellationToken ct = default);
    Task<MissionSnapshot> AttachWorkspaceLease(string missionId, string stageId, WorkspaceLease lease, CancellationToken ct = default);
    Task<MissionSnapshot> StartStage(string missionId, string stageId, CancellationToken ct = default);
    Task<MissionSnapshot> RenewStageHeartbeat(string missionId, string stageId, string? progressNote = null, CancellationToken ct = default);
    Task<MissionSnapshot> CompleteStage(string missionId, string stageId, MissionStageOutcome outcome, CancellationToken ct = default);
    Task<MissionSnapshot> FailStage(string missionId, string stageId, string error, CancellationToken ct = default);
    Task<MissionSnapshot> CancelMission(string missionId, string? reason = null, CancellationToken ct = default);
    Task<int> SweepStalledMissions(CancellationToken ct = default);
    [ReadOnlyCall, Interleaves] Task<MissionSnapshot?> InspectMission(string missionId, CancellationToken ct = default);
    [ReadOnlyCall, Interleaves] Task<MissionSnapshot[]> ListMissions(bool activeOnly = false, CancellationToken ct = default);
}
