using System.Text.Json;
using System.Text.Json.Serialization;
using DigitalBrain;

namespace IntoChat.SoftwareEngineering.Contracts;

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

[Signal("swe.instant-delivery-requested")]
public sealed record InstantDeliveryRequested(
    string ConversationId,
    string DevBoxId,
    string Goal) : Signal;

[Signal("swe.story-refinement-requested")]
public sealed record StoryRefinementRequested(
    string LinearIssueId,
    string DevBoxId,
    string Goal,
    string? MilestoneSlug = null,
    string? ProjectSlug = null,
    string? ConversationId = null) : Signal;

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

[Signal("swe.issue-dispatched-to-dev")]
public sealed record IssueDispatchedToDev(
    string LinearIssueId,
    string MilestoneBranch,
    string DevBoxId,
    string[] OwnedPaths,
    int WorkerSlot,
    string? MilestoneSlug = null,
    string? SpecSummary = null) : Signal;

[Signal("swe.story-pr-opened")]
public sealed record StoryPrOpened(
    string LinearIssueId,
    string BranchName,
    string HeadSha,
    string MilestoneBranch,
    string? DevBoxId = null,
    int ReviewRound = 1,
    string? DiffSummary = null) : Signal;

[Signal("swe.milestone-ready-for-release")]
public sealed record MilestoneReadyForRelease(
    string MilestoneSlug,
    string MilestoneBranch,
    string DevBoxId,
    string[] IssueIds,
    string? ConversationId = null) : Signal;

[Signal("swe.release-sign-off-requested")]
public sealed record ReleaseSignOffRequested(
    string MilestoneSlug,
    string ReleaseBranch,
    int PassedScenarios,
    int OTelErrorSpans,
    string? DevBoxId = null,
    string? ReleaseCommitSha = null,
    string? ConversationId = null) : Signal;

[Signal("swe.release-approved")]
public sealed record ReleaseApproved(
    string MilestoneSlug,
    string ReleaseBranch,
    string DevBoxId,
    string? ReleaseCommitSha = null,
    string TargetBranch = "main") : Signal;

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
public sealed partial class SweSignalsJsonContext : JsonSerializerContext;
