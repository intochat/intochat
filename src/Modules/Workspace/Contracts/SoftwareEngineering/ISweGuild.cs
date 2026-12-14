using System.ComponentModel;
using DigitalBrain.Contracts;

namespace IntoChat.SoftwareEngineering.Contracts;

/// <summary>One bounded, non-overlapping slice in a parallel Software Engineering Guild mission.</summary>
[GenerateSerializer, Alias("swe.guild.slice-plan")]
public sealed record SweGuildSlicePlan(
    [property: Id(0)] string SliceId,
    [property: Id(1)] string Title,
    [property: Id(2)] string Summary,
    [property: Id(3)] string[] OwnedPaths,
    [property: Id(4)] string[] DependsOnSliceIds,
    [property: Id(5)] bool TouchesUiOrDesign,
    [property: Id(6)] string? TargetTestFilter,
    [property: Id(7)] string[] AcceptanceCriteria)
{
    public SweGuildSlicePlan() : this("", "", "", [], [], false, null, []) { }
}

/// <summary>Architectural audit, framework-idiom verification, and zero-overlap parallel slice DAG produced by <c>@architect</c>.</summary>
[GenerateSerializer, Alias("swe.guild.architecture-blueprint")]
public sealed record SweArchitectureBlueprint(
    [property: Id(0)] string MissionId,
    [property: Id(1)] string EpicSlug,
    [property: Id(2)] string TargetArea,
    [property: Id(3)] string RootComplexityDiagnosis,
    [property: Id(4)] string ChosenDddOptionSummary,
    [property: Id(5)] string[] FrameworkIdiomsVerified,
    [property: Id(6)] string[] InvariantsAndLaws,
    [property: Id(7)] string MermaidDiagram,
    [property: Id(8)] SweGuildSlicePlan[] Slices)
{
    public SweArchitectureBlueprint() : this("", "", "", "", "", [], [], "", []) { }
}

/// <summary>Execution request sent to a single parallel <see cref="ISweWorkerLane"/> grain (<c>lane-1..lane-20</c>).</summary>
[GenerateSerializer, Alias("swe.guild.lane-request")]
public sealed record SweWorkerLaneRequest(
    [property: Id(0)] string MissionId,
    [property: Id(1)] int LaneNumber,
    [property: Id(2)] string RepositoryPath,
    [property: Id(3)] string BaseBranch,
    [property: Id(4)] SweGuildSlicePlan Slice,
    [property: Id(5)] string ArchitectureContextBlock,
    [property: Id(6)] int MaxReviewRounds = 3,
    [property: Id(7)] string? ModelId = null)
{
    public SweWorkerLaneRequest() : this("", 1, "", "sovereign", new SweGuildSlicePlan(), "", 3, null) { }
}

/// <summary>Verified delivery outcome returned by one parallel <see cref="ISweWorkerLane"/> grain.</summary>
[GenerateSerializer, Alias("swe.guild.lane-outcome")]
public sealed record SweWorkerLaneOutcome(
    [property: Id(0)] string SliceId,
    [property: Id(1)] int LaneNumber,
    [property: Id(2)] bool Succeeded,
    [property: Id(3)] string WorktreeId,
    [property: Id(4)] string BranchName,
    [property: Id(5)] string CommitSha,
    [property: Id(6)] string[] ChangedFiles,
    [property: Id(7)] int ReviewRoundsUsed,
    [property: Id(8)] string ReviewerVerdictSummary,
    [property: Id(9)] string? DesignAuditSummary,
    [property: Id(10)] string? LearnedPlaybookId,
    [property: Id(11)] double ElapsedSeconds,
    [property: Id(12)] string? Error = null)
{
    public SweWorkerLaneOutcome() : this("", 1, false, "", "", "", [], 0, "", null, null, 0, null) { }
}

/// <summary>Request to launch or run a parallel multi-role Software Engineering Guild refactoring/feature mission.</summary>
[GenerateSerializer, Alias("swe.guild.mission-request")]
public sealed record SweGuildMissionRequest(
    [property: Id(0)] string Goal,
    [property: Id(1)] string? TargetArea = null,
    [property: Id(2)] string BaseBranch = "sovereign",
    [property: Id(3)] int MaxParallelLanes = 20,
    [property: Id(4)] bool OpenGitHubPullRequest = true,
    [property: Id(5)] bool RunArchitectureTests = true,
    [property: Id(6)] string? RepositoryPath = null,
    [property: Id(7)] string? ModelId = null)
{
    public SweGuildMissionRequest() : this("", null, "sovereign", 20, true, true, null, null) { }
}

/// <summary>Live and final telemetry snapshot of a parallel Software Engineering Guild mission.</summary>
[GenerateSerializer, Alias("swe.guild.mission-status")]
public sealed record SweGuildMissionStatus(
    [property: Id(0)] string MissionId,
    [property: Id(1)] string State,
    [property: Id(2)] string ActivePhase,
    [property: Id(3)] string Goal,
    [property: Id(4)] string BaseBranch,
    [property: Id(5)] string IntegrationBranch,
    [property: Id(6)] int TotalSlices,
    [property: Id(7)] int CompletedSlices,
    [property: Id(8)] int FailedSlices,
    [property: Id(9)] int ActiveParallelLanes,
    [property: Id(10)] bool ArchitectureTestsPassed,
    [property: Id(11)] bool TargetUnitTestsPassed,
    [property: Id(12)] string? IntegrationCommitSha,
    [property: Id(13)] string? PullRequestUrl,
    [property: Id(14)] int? PullRequestNumber,
    [property: Id(15)] int DistilledPlaybooksCount,
    [property: Id(16)] int GraphBNodeCount,
    [property: Id(17)] int GraphBEdgeCount,
    [property: Id(18)] double ElapsedSeconds,
    [property: Id(19)] string Summary,
    [property: Id(20)] SweArchitectureBlueprint? Blueprint = null,
    [property: Id(21)] SweWorkerLaneOutcome[] LaneOutcomes = null!)
{
    public SweGuildMissionStatus()
        : this("", "idle", "idle", "", "sovereign", "", 0, 0, 0, 0, false, false, null, null, null, 0, 0, 0, 0, "No SWE Guild mission has run yet.", null, [])
    {
    }
}

/// <summary>Summary report after synchronizing the brain's Living Architecture Atlas from repository source files.</summary>
[GenerateSerializer, Alias("swe.guild.atlas-sync-report")]
public sealed record SweArchitectureAtlasReport(
    [property: Id(0)] int IndexedModules,
    [property: Id(1)] int HotspotFilesCount,
    [property: Id(2)] int UpsertedRelateNodes,
    [property: Id(3)] int UpsertedGraphBPlaybooks,
    [property: Id(4)] string[] TopHotspots,
    [property: Id(5)] string Summary)
{
    public SweArchitectureAtlasReport() : this(0, 0, 0, 0, [], "") { }
}

/// <summary>
/// Keyed parallel worker lane grain (<c>[Neuron("swe.worker-lane")]</c>, keyed <c>lane-1..lane-20</c>)
/// executing isolated worktree code refactoring with DeepSeek + <c>Graph B</c> Resonance + live Roslyn/Dart diagnostics
/// + <c>@designer</c> UI Kit checks + hostile <c>@reviewer</c> DDD critique loops.
/// </summary>
[NeuronAlias("swe.worker-lane"), DefaultNeuronType("swe.worker-lane")]
[Description("Parallel Software Engineering Guild worker lane executing isolated git worktree coding, Roslyn/Dart AST verification, FigCraft UI Kit checks, hostile DDD code review, and GI episode distillation.")]
public interface ISweWorkerLane
{
    [Description("Execute one fenced engineering slice inside an isolated git worktree with up to 3 hostile @reviewer + compiler/test self-repair rounds.")]
    Task<SweWorkerLaneOutcome> ExecuteSlice(SweWorkerLaneRequest request, CancellationToken ct = default);
}

/// <summary>
/// Autonomous Node-GI Software Engineering Guild (<c>[Neuron("swe.guild")]</c>):
/// coordinates <c>@architect</c> (Living Architecture Atlas + framework docs + disjoint <c>OwnedPaths</c> decomposition),
/// <c>@scrum-master</c> (up to 20 parallel non-overlapping worktree lanes), <c>@designer</c>, <c>@developer</c>,
/// hostile <c>@reviewer</c>, <c>@qa</c> (<c>211</c> Architecture tests + unit tests + GitHub PR against <c>sovereign</c>),
/// and continuous <c>Graph B</c> Sleep Consolidation.
/// </summary>
[NeuronAlias("swe.guild"), DefaultNeuronType("swe.guild"), DefaultNeuronKey(DefaultKey)]
[Description("Autonomous Node-GI Software Engineering Guild (@architect, @designer, @scrum-master, 20x parallel @developer worktree lanes, hostile @reviewer, and @qa GitHub PR delivery backed by Graph B GI).")]
public interface ISweGuild
{
    const string DefaultKey = "main";

    [Description("Refresh and synchronize IntoChat's Living Architecture Atlas (modules, bounded-context laws, LOC hotspots, framework idioms) into RelateDB (Graph A) and Graph B playbooks.")]
    Task<SweArchitectureAtlasReport> SyncArchitectureAtlas(string? targetArea = null, string? repositoryPath = null, CancellationToken ct = default);

    [Description("Run @architect only: audit a target area for root complexity, check official framework idioms, and return a DDD refactoring blueprint with non-overlapping parallel worktree slices.")]
    Task<SweArchitectureBlueprint> PlanBlueprint(string goal, string? targetArea = null, int maxSlices = 8, string? repositoryPath = null, CancellationToken ct = default);

    [Description("Start an asynchronous background SWE Guild mission (@architect -> @scrum-master -> up to 20 parallel DeepSeek @developer/@reviewer lanes -> @qa verification -> GitHub PR -> Graph B GI consolidation) and return immediately.")]
    Task<SweGuildMissionStatus> StartMission(SweGuildMissionRequest request, CancellationToken ct = default);

    [Description("Run a complete SWE Guild mission synchronously and wait for the verified integration branch, GitHub PR URL, and Graph B GI distillation report.")]
    Task<SweGuildMissionStatus> RunMission(SweGuildMissionRequest request, CancellationToken ct = default);

    [ReadOnlyCall, Description("Read live progress, active parallel lanes, slice verdicts, test results, and GitHub PR URL of the active or most recent SWE Guild mission.")]
    Task<SweGuildMissionStatus> Status(string? missionId = null, CancellationToken ct = default);
}
