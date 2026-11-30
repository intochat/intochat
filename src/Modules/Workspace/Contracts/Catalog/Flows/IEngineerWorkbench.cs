using System.ComponentModel;
using DigitalBrain.Contracts;

namespace IntoChat.OS.Modules.Apps.Flows;

// The Engineer specialist's tools on one engineering run (flow.engineer). The run neuron implements them and checks every gate
// as a rule on its own state, so the model chooses the order but cannot skip a gate: edits wait for a ratified plan, approval
// waits for a passing build, live check and self-review bound to the candidate's head commit, and publishing waits for a
// person's confirmation bound to that same commit. Only the run's own seated conversations may call them.
[NeuronAlias("engineer.workbench"), DefaultNeuronType(IEngineerRuns.EngineerFlow)]
[Description("Work on one engineering run: draft the plan, commit, build, live-verify, self-review and ask a person to approve a candidate.")]
public interface IEngineerWorkbench
{
    const string KeyPattern = "{engineering run id}";

    [ReadOnlyCall, Interleaves]
    [Description("Read the run: goal, plan and whether a person ratified it, and each candidate's worktree, head commit and gate results.")]
    Task<WorkbenchView> Read(CancellationToken ct = default);

    [Description("Draft the run's plan as disjoint slices of owned files (no file in two slices) plus optional dead-code cleanup targets. A run that requires ratification waits for a person before any edit.")]
    Task<WorkbenchView> DraftPlan(string architectureSummary, EngineerTaskSlice[] slices, string[]? cleanupTargets = null, CancellationToken ct = default);

    [Description("Commit the candidate's worktree edits and render its change card. A new commit voids earlier build, live and approval results for that candidate.")]
    Task<WorkbenchView> Commit(int candidate, string summary, CancellationToken ct = default);

    [Description("Build and test the candidate's head commit in the workspace sandbox.")]
    Task<WorkbenchView> Build(int candidate, CancellationToken ct = default);

    [Description("Verify the candidate's head commit live against the configured live environment.")]
    Task<WorkbenchView> VerifyLive(int candidate, CancellationToken ct = default);

    [Description("Run the deterministic local self-review of the candidate's head diff.")]
    Task<WorkbenchView> SelfReview(int candidate, CancellationToken ct = default);

    [Description("Hand one ratified slice of the candidate to the configured external coding CLI (claude or codex). Its edits pass the same commit, build, live and approval gates.")]
    Task<WorkbenchView> RunExternalHarness(int candidate, string sliceId, CancellationToken ct = default);

    [Description("Ask a person to approve publishing the candidate's head commit. Refused until that commit passed build, live verification and self-review (or a person switched a gate off when starting the run).")]
    Task<WorkbenchView> RequestApproval(int candidate, CancellationToken ct = default);
}

// Confined file and Roslyn edits inside one candidate's worktree of an engineering run. Writes stay inside the slice's owned paths
// and the repository's change policy; nothing is written before a person ratified the plan when the run requires it.
[NeuronAlias("engineer.worktree"), DefaultNeuronType(IEngineerRuns.EngineerFlow)]
[Description("Read and edit files inside one candidate worktree of an engineering run, confined to the ratified slice and the change policy.")]
public interface IWorktreeEdits
{
    const string KeyPattern = "{engineering run id}";

    [ReadOnlyCall, Interleaves]
    [Description("List files in the candidate worktree, optionally under a directory and matching a filter.")]
    Task<string> ListFiles(int candidate, string? directory = null, string? filter = null, CancellationToken ct = default);

    [ReadOnlyCall, Interleaves]
    [Description("Read one file of the candidate worktree.")]
    Task<string> ReadFile(int candidate, string path, CancellationToken ct = default);

    [Description("Write a whole file inside the candidate worktree.")]
    Task<string> WriteFile(int candidate, string path, string content, CancellationToken ct = default);

    [Description("Replace one exact occurrence of text in a file of the candidate worktree.")]
    Task<string> ReplaceInFile(int candidate, string path, string oldText, string newText, CancellationToken ct = default);

    [ReadOnlyCall, Interleaves]
    [Description("List C# symbols in the candidate worktree matching a filter.")]
    Task<string> RoslynSymbols(int candidate, string? filter = null, CancellationToken ct = default);

    [ReadOnlyCall, Interleaves]
    [Description("Read Roslyn diagnostics for one file (or the whole worktree) of the candidate.")]
    Task<string> RoslynDiagnostics(int candidate, string? path = null, CancellationToken ct = default);

    [Description("Apply AST-safe C# edits (add_using, add_or_replace_member, remove_member, create_type_file) in the candidate worktree.")]
    Task<string> RoslynBatchEdit(int candidate, WorkbenchCSharpEdit[] edits, CancellationToken ct = default);
}

// One AST-safe C# edit the Engineer specialist asks for.
public sealed record WorkbenchCSharpEdit(
    string Kind,
    string Path,
    string? TypeName = null,
    string? MemberName = null,
    string? NamespaceName = null,
    string? Source = null,
    string? TypeKind = null,
    string? BaseTypes = null);

// What the Engineer specialist reads back after each workbench call.
public sealed record WorkbenchView(
    string RunId,
    string Goal,
    string Stage,
    bool PlanRatified,
    bool RequiresRatification,
    EngineerTaskSlice[] Slices,
    WorkbenchCandidate[] Candidates,
    string[] SkippedGates,
    string? ApprovalPlanId = null,
    string? Note = null);

// One candidate worktree as the specialist sees it: its head commit and which gates passed for that commit.
public sealed record WorkbenchCandidate(
    int Index,
    string? Branch,
    string? HeadSha,
    string[] ChangedFiles,
    bool? BuildPassed,
    bool? LivePassed,
    bool? SelfReviewClean,
    string? Detail = null);
