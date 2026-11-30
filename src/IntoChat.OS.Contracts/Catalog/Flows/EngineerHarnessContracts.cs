using System.Globalization;
using System.Text.Json.Serialization;
using DigitalBrain;
using DigitalBrain.Rules;

namespace IntoChat.OS.Modules.Apps.Flows;

[JsonConverter(typeof(JsonStringEnumConverter<EngineeringHarnessKind>))]
[GenerateSerializer, Alias("engineer.harness-kind")]
public enum EngineeringHarnessKind
{
    InoNative = 0,
    ClaudeCli = 1,
    CodexCli = 2,
}



public sealed record EngineeringHarnessRequest(
    string FlowId,
    string RunId,
    string RepositoryId,
    string Goal,
    string WorktreeId,
    string WorktreePath,
    int InstanceIndex,
    int TotalInstances,
    string Strategy,
    string StrategyLabel,
    string StrategyPromptLens,
    EngineeringHarnessKind Harness,
    RatifiedPlan RatifiedPlan,
    BrainId? Brain = null,
    string? BaseBranch = null,
    string? SourceRepositoryPath = null,
    string? BrainContext = null);

public sealed record EngineeringHarnessResult(
    bool Succeeded,
    EngineeringHarnessKind Harness,
    string Summary,
    string ModelId,
    string[] TouchedFiles,
    string[] DeletedFiles,
    EngineerTaskSlice[] CompletedSlices,
    OperationProgressed[] ProgressEvents,
    string? HydratedContextSummary = null,
    string? FailureDetail = null,
    int SelfRepairAttempts = 0);

// One coding seam: a harness edits the worktree and reports what it touched. The engineering pipeline, not the harness,
// gates the edit afterwards (Roslyn errors, UI state graphs), commits it and checks the change card, so every harness
// passes the same gates. A request that carries BrainContext was hydrated by the pipeline, which also keeps the journal.
public interface IEngineeringHarness
{
    EngineeringHarnessKind Kind { get; }

    Task<bool> IsAvailableAsync(CancellationToken ct = default);

    Task<EngineeringHarnessResult> ExecuteAsync(
        EngineeringHarnessRequest request,
        Func<OperationProgressed, Task>? onProgress = null,
        CancellationToken ct = default);
}

public interface IEngineerPlanner
{
    Task<EngineerTaskPlan> PlanAsync(
        string repositoryId,
        string goal,
        IReadOnlyList<string> allowedExtensions,
        int maxChangedFiles,
        CancellationToken ct = default);
}

// Live verification of a change: the one implementation probes either a candidate a workspace sandbox booted
// (IWorkspaceSandbox.Verify) or the installation's configured live endpoint.
public interface ILiveVerifier
{
    Task<EngineerLiveReport> VerifyLiveAsync(
        string worktreePath,
        string goal,
        IReadOnlyList<string> changedFiles,
        CancellationToken ct = default);

    // What a run knows beyond the change itself: its commit, brain, trace, trace reader and the screens to audit.
    Task<EngineerLiveReport> VerifyLiveAsync(LiveVerificationRequest request, CancellationToken ct = default)
        => VerifyLiveAsync(request.WorktreePath, request.Goal, request.ChangedFiles, ct);
}

public sealed record LiveVerificationRequest(
    string WorktreePath,
    string Goal,
    IReadOnlyList<string> ChangedFiles,
    string? CommitSha = null,
    string? BrainId = null,
    string? TraceId = null,
    IntoChat.OS.Modules.Apps.Trace.ITraceReader? TraceReader = null,
    IReadOnlyList<(string ScreenName, DigitalBrain.IScreen Screen)>? Screens = null);

// A booted candidate the live verifier probes: its UI and MCP base URLs and, when the location's telemetry can be read,
// a count of its spans by name.
public sealed record LiveTarget(
    string Name,
    string Sha,
    string UiUrl,
    string McpUrl,
    Func<string, CancellationToken, Task<int>>? Spans = null);

// Sent by the live verifier to IWorkspaceSandbox.Verify: the sandbox prepares (an uncommitted worktree only), boots the
// candidate, hands it to Probe, and tears it down whatever Probe answered. A boot that fails answers a fail-closed report.
public sealed record CandidateLiveVerificationRequest(
    string WorktreePath,
    string Goal,
    IReadOnlyList<string> ChangedFiles,
    Func<LiveTarget, CancellationToken, Task<EngineerLiveReport>> Probe,
    string? CommitSha = null,
    string? TraceId = null,
    string? BrainId = null);

// Whether this installation has a live environment that live-verify can check a change against. The registered ILiveVerifier
// answers by implementing it. A registered verifier that does not implement it is an environment someone wired, and counts as
// configured. Where none is configured, an engineering run records live-verify as not available and goes on to the approval;
// where one is configured but cannot be reached, the run records the candidate as waiting for one and rechecks on work.
public interface ILiveEnvironment
{
    bool Configured { get; }
}
