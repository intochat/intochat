using System.Text.Json;
using System.Text.Json.Serialization;
using DigitalBrain;

namespace IntoChat.SoftwareEngineering.Contracts;

/// <summary>Canonical constants for the <c>into-chat/software-engineering</c> Experience Pack.</summary>
public static class SweExperienceDefaults
{
    public const string ExperienceId = "into-chat/software-engineering";
    public const string MemoryScope = "experience:software-engineering";
    public const string DefaultDevBoxKey = "main";
    public const string DefaultLinearTeam = "INT";
    public const string DefaultAreaName = "Engineering";
    public const int DefaultMaxParallelWorkers = 3;
    public const int MaxCodeReviewRounds = 3;

    public const string ArchitectAppKey = "swe-arch";
    public const string BoardAppKey = "swe-board";
    public const string DevAppKey = "swe-dev";
    public const string QaAppKey = "swe-qa";

    public const string StandaloneCanvasKey = "swe-arch-canvas";
    public const string StandaloneKanbanKey = "swe-board-kanban";
    public const string StandaloneDiffKey = "swe-dev-diff";
}

/// <summary>Published by <c>swe/intake.cs</c> when a small (&lt;=2 files), unambiguous change can bypass planning ceremony.</summary>
[Signal("swe.instant-delivery-requested")]
public sealed record InstantDeliveryRequested(
    string ConversationId,
    string DevBoxId,
    string Goal) : Signal;

/// <summary>Published by <c>swe/intake.cs</c> when a planned story is ready for <c>@architect</c> 5-Pillar refinement.</summary>
[Signal("swe.story-refinement-requested")]
public sealed record StoryRefinementRequested(
    string LinearIssueId,
    string DevBoxId,
    string Goal,
    string? MilestoneSlug = null,
    string? ProjectSlug = null,
    string? ConversationId = null) : Signal;

/// <summary>Published by <c>swe/architect.cs</c> once 5 Pillars, Markdraw diagram, disjoint <see cref="OwnedPaths"/>, and RelateDB graph edges are written.</summary>
[Signal("swe.issue-refined")]
public sealed record IssueRefined(
    string LinearIssueId,
    string MilestoneSlug,
    string[] OwnedPaths,
    string[] DependsOn,
    string? DevBoxId = null,
    string? MermaidDiagram = null,
    string? SpecMarkdown = null,
    string? FeatureSkeleton = null) : Signal;

/// <summary>Published by <c>swe/scrum-master.cs</c> when an unblocked, zero-overlap story is assigned to a parallel developer worker lane.</summary>
[Signal("swe.issue-dispatched-to-dev")]
public sealed record IssueDispatchedToDev(
    string LinearIssueId,
    string MilestoneBranch,
    string DevBoxId,
    string[] OwnedPaths,
    int WorkerSlot,
    string? MilestoneSlug = null,
    string? SpecSummary = null) : Signal;

/// <summary>Published by <c>swe/developer.cs</c> when a worker lane passes Build + Review (&lt;=3 loops) and opens/lands a story branch.</summary>
[Signal("swe.story-pr-opened")]
public sealed record StoryPrOpened(
    string LinearIssueId,
    string BranchName,
    string HeadSha,
    string MilestoneBranch,
    string? DevBoxId = null,
    int ReviewRound = 1,
    string? DiffSummary = null) : Signal;

/// <summary>Published by <c>swe/scrum-master.cs</c> when all stories in a milestone have merged into <c>milestone/{slug}</c>.</summary>
[Signal("swe.milestone-ready-for-release")]
public sealed record MilestoneReadyForRelease(
    string MilestoneSlug,
    string MilestoneBranch,
    string DevBoxId,
    string[] IssueIds,
    string? ConversationId = null) : Signal;

/// <summary>Published by <c>swe/qa-release.cs</c> after live Aspire OTel + Reqnroll verification succeeds with 0 error spans.</summary>
[Signal("swe.release-sign-off-requested")]
public sealed record ReleaseSignOffRequested(
    string MilestoneSlug,
    string ReleaseBranch,
    int PassedScenarios,
    int OTelErrorSpans,
    string? DevBoxId = null,
    string? ReleaseCommitSha = null,
    string? ConversationId = null) : Signal;

/// <summary>Published when the owner approves merging <c>release/{slug}</c> to <c>main</c>.</summary>
[Signal("swe.release-approved")]
public sealed record ReleaseApproved(
    string MilestoneSlug,
    string ReleaseBranch,
    string DevBoxId,
    string? ReleaseCommitSha = null,
    string TargetBranch = "main") : Signal;

/// <summary>Published by thin SWE role workbench screens when a user submits a 1:1 prompt to a role agent.</summary>
[Signal("swe.role-prompt-requested")]
public sealed record SweRolePromptRequested(
    string Role,
    string Prompt,
    string? MilestoneSlug = null,
    string? ContextId = null) : Signal;

[JsonSourceGenerationOptions(JsonSerializerDefaults.Web)]
[JsonSerializable(typeof(InstantDeliveryRequested))]
[JsonSerializable(typeof(StoryRefinementRequested))]
[JsonSerializable(typeof(IssueRefined))]
[JsonSerializable(typeof(IssueDispatchedToDev))]
[JsonSerializable(typeof(StoryPrOpened))]
[JsonSerializable(typeof(MilestoneReadyForRelease))]
[JsonSerializable(typeof(ReleaseSignOffRequested))]
[JsonSerializable(typeof(ReleaseApproved))]
[JsonSerializable(typeof(SweRolePromptRequested))]
[JsonSerializable(typeof(SweGuildSlicePlan))]
[JsonSerializable(typeof(SweGuildSlicePlan[]))]
[JsonSerializable(typeof(SweArchitectureBlueprint))]
[JsonSerializable(typeof(SweWorkerLaneRequest))]
[JsonSerializable(typeof(SweWorkerLaneOutcome))]
[JsonSerializable(typeof(SweWorkerLaneOutcome[]))]
[JsonSerializable(typeof(SweGuildMissionRequest))]
[JsonSerializable(typeof(SweGuildMissionStatus))]
[JsonSerializable(typeof(SweArchitectureAtlasReport))]
public sealed partial class SweSignalsJsonContext : JsonSerializerContext;
