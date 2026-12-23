using System.ComponentModel;
using DigitalBrain;
using IntoChat.Contracts;
using IntoChat.Modules.AI.Decisions;
using IntoChat.Modules.AI.Resonance;

namespace IntoChat.Modules.Apps.Session;

[Signal("codebase.selection.changed")]
public sealed record CodebaseSelectionChanged(CodebaseSelection Selection, string By) : Signal;

[Signal("codebase.session.opened")]
public sealed record CodebaseSessionOpened(string Repository, string? SolutionPath, string By) : Signal;

[Signal("codebase.tasks.changed")]
public sealed record CodebaseTasksChanged(
    string WorkId,
    string Phase,
    int ActiveCount,
    int BlockedCount,
    int CompletedCount,
    string By) : Signal;

[NeuronAlias("codebase.view"), DefaultNeuronType("codebase.view"), DefaultNeuronKey(DefaultKey)]
[Description("Read-only view of the brain's codebase session: current selection, IOrchestrator tasks, repository tree nodes and the pointed file excerpt.")]
public interface ICodebaseSessionView
{
    const string DefaultKey = "default";

    [Orleans.Concurrency.ReadOnly, Orleans.Concurrency.AlwaysInterleave]
    Task<CodebaseSelection> Selection(CancellationToken cancellationToken = default);

    [Orleans.Concurrency.ReadOnly, Orleans.Concurrency.AlwaysInterleave]
    Task<CodebaseTaskItem[]> Tasks(CancellationToken cancellationToken = default);

    [Orleans.Concurrency.ReadOnly, Orleans.Concurrency.AlwaysInterleave]
    Task<CodebaseSymbolHit[]> Tree(string? repository = null, CancellationToken cancellationToken = default);

    [Orleans.Concurrency.ReadOnly, Orleans.Concurrency.AlwaysInterleave]
    Task<CodebaseFileLine[]> Excerpt(int? aroundLine = null, int radius = 20, CancellationToken cancellationToken = default);

    [Orleans.Concurrency.ReadOnly, Orleans.Concurrency.AlwaysInterleave]
    Task<string?> Repository(CancellationToken cancellationToken = default);
}

[NeuronAlias("codebase.session"), DefaultNeuronType("codebase.session"), DefaultNeuronKey(DefaultKey)]
[Description("The brain's codebase session: open a repository, select a file/symbol/diagnostic/diff-hunk/task, expand tree folders, search symbols, inspect work tasks and request person-confirmed trash.")]
public interface ICodebaseSession
{
    const string DefaultKey = "default";

    static NeuronId Key(BrainId brain) => new(brain, "codebase.session", DefaultKey);

    [Description("Open a repository the brain may read; connects Passenger IDE MCP, loads the worktree and solution path, and refreshes the task projection.")]
    Task<CodebaseSessionInfo> Open(string repository, string? solutionPath = null, CancellationToken cancellationToken = default);

    [Orleans.Concurrency.ReadOnly, Orleans.Concurrency.AlwaysInterleave, Description("Read the whole session: repository, solution, selection, expanded paths, snapshot references and projected tasks.")]
    Task<CodebaseSessionInfo> State(CancellationToken cancellationToken = default);

    [Description("Select a file in the session; kind is 'file', 'symbol', 'diagnostic', 'diff-hunk' or 'task'.")]
    Task<CodebaseSelection> Select(
        string kind,
        string? path = null,
        int? line = null,
        int? column = null,
        string? symbolId = null,
        string? symbol = null,
        string? detail = null,
        CancellationToken cancellationToken = default);

    [Description("Expand or collapse a folder path in the session tree.")]
    Task<CodebaseSessionInfo> Expand(string path, bool isExpanded, CancellationToken cancellationToken = default);

    [Orleans.Concurrency.ReadOnly, Orleans.Concurrency.AlwaysInterleave, Description("Search symbols and files in the open repository through Passenger IDE MCP.")]
    Task<CodebaseSymbolHit[]> Search(string query, int limit = 25, CancellationToken cancellationToken = default);

    [Orleans.Concurrency.ReadOnly, Orleans.Concurrency.AlwaysInterleave, Description("Refresh the read-only projection of IOrchestrator tasks.")]
    Task<CodebaseTaskItem[]> RefreshTasks(CancellationToken cancellationToken = default);

    [Orleans.Concurrency.ReadOnly, Orleans.Concurrency.AlwaysInterleave, Description("Read the lines around the selected line (or the requested line) of the selected file.")]
    Task<CodebaseFileLine[]> ReadLines(int? aroundLine = null, int radius = 20, CancellationToken cancellationToken = default);

    [Description("Cancel a durable orchestration task through IOrchestrator.Steer (gated by the orchestrator contract's caller rules).")]
    Task<CodebaseTaskItem> CancelTask(string workId, string? reason = null, CancellationToken cancellationToken = default);

    [Description("Complete a durable orchestration task through IOrchestrator.UpdateTask (gated by the orchestrator contract's caller rules).")]
    Task<CodebaseTaskItem> CompleteTask(string workId, CancellationToken cancellationToken = default);

    [Description("Ask a person to confirm trashing (removing) the selected or named worktree file. Never deletes without an approved person confirmation; returns a plan id and outcome.")]
    Task<CodebaseTrashResult> RequestTrash(string? path = null, CancellationToken cancellationToken = default);

    [Description("Attach an immutable GiTurnReceipt to the codebase session's recent GI telemetry feed.")]
    Task<CodebaseSessionInfo> AttachGiReceipt(GiTurnReceipt receipt, CancellationToken cancellationToken = default)
        => State(cancellationToken);

    [Description("Record closed-loop +1.0/-1.0 decision outcome feedback into DecisionGate and Graph B for a codebase turn or review.")]
    Task<DecisionOutcomeResult> RecordTurnOutcome(
        string domain,
        string contextText,
        string action,
        double outcomeScore,
        string? turnId = null,
        CancellationToken cancellationToken = default)
        => Task.FromResult(new DecisionOutcomeResult(domain, 0, 0, false, null, 0));

    [Description("Run the real dotnet build + Roslyn analyzer (DB0050/DB0053/IL2026/CS*) + git diff oracle on the open repository and automatically record +1.0/-1.0 feedback into DecisionGate and Graph B.")]
    Task<CodebaseBuildOracleReport> VerifyBuildOracle(
        string? targetProjectOrSolution = null,
        string? turnId = null,
        CancellationToken cancellationToken = default)
        => Task.FromResult(new CodebaseBuildOracleReport(false, -1, [], string.Empty, "Build oracle not implemented in this stub.", null));

    [Orleans.Concurrency.ReadOnly, Orleans.Concurrency.AlwaysInterleave, Description("Build a 3-tier Codebase Architecture Atlas (Bounded Contexts/Layers -> Modules/Aggregates -> Hotspot Files & Call Graph) enriched with active IOrchestrator tasks and Graph B Zettels/inhibitions.")]
    Task<CodebaseAtlasSnapshot> BuildAtlas(
        string? focusPath = null,
        CancellationToken cancellationToken = default)
        => Task.FromResult(new CodebaseAtlasSnapshot());
}
