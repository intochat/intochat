using System.ComponentModel;
using System.Text.Json.Serialization;
using DigitalBrain;
using DigitalBrain.Contracts;
using IntoChat.OS.Modules.AI.Decisions;
using IntoChat.OS.Modules.AI.Resonance;

namespace IntoChat.OS.Modules.Apps.Session;

/// <summary>What a <see cref="CodebaseSelection"/> points at: a file, a symbol inside one, a diagnostic, a diff hunk, or a task.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<CodebaseSelectionKind>))]
public enum CodebaseSelectionKind
{
    /// <summary>No selection.</summary>
    None = 0,

    /// <summary>A source file.</summary>
    [JsonStringEnumMemberName("file")]
    File = 1,

    /// <summary>A symbol inside a source file.</summary>
    [JsonStringEnumMemberName("symbol")]
    Symbol = 2,

    /// <summary>A diagnostic at a file and line.</summary>
    [JsonStringEnumMemberName("diagnostic")]
    Diagnostic = 3,

    /// <summary>A hunk of a code diff.</summary>
    [JsonStringEnumMemberName("diff-hunk")]
    DiffHunk = 4,

    /// <summary>A durable work task.</summary>
    [JsonStringEnumMemberName("task")]
    Task = 5,
}

/// <summary>
/// The one thing the person is pointing at in a codebase session. It is context for the one Mind: Ino reads it as a structured
/// pointer for its turn, the screen's tree, diff and task views project it, and tools read it through <see cref="ICodebaseSessionView"/>.
/// </summary>
[GenerateSerializer, Alias("codebase.selection")]
public sealed record CodebaseSelection(
    [property: Id(0)] CodebaseSelectionKind Kind = CodebaseSelectionKind.None,
    [property: Id(1)] string? Repository = null,
    [property: Id(2)] string? Path = null,
    [property: Id(3)] int? Line = null,
    [property: Id(4)] int? Column = null,
    [property: Id(5)] string? SymbolId = null,
    [property: Id(6)] string? Symbol = null,
    [property: Id(7)] string? Detail = null)
{
    /// <summary>No selection is stored in a session yet.</summary>
    public static CodebaseSelection None { get; } = new();

    /// <summary>A file selection.</summary>
    public static CodebaseSelection FileAt(string repository, string path) => new(CodebaseSelectionKind.File, repository, path);

    /// <summary>A symbol selection inside a file.</summary>
    public static CodebaseSelection SymbolAt(string repository, string path, string symbolId, string? symbol = null, int? line = null)
        => new(CodebaseSelectionKind.Symbol, repository, path, line, SymbolId: symbolId, Symbol: symbol);

    /// <summary>A one-line description for context entries and prompts: <c>User is pointing at: path:line (symbol)</c>.</summary>
    public string Describe()
    {
        var where = Path ?? "(no path)";
        if (Line is { } line)
        {
            where += ":" + line.ToString(System.Globalization.CultureInfo.InvariantCulture);
            if (Column is { } column)
            {
                where += ":" + column.ToString(System.Globalization.CultureInfo.InvariantCulture);
            }
        }
        var symbol = Symbol ?? SymbolId;
        return string.IsNullOrWhiteSpace(symbol)
            ? $"User is pointing at: {where}"
            : $"User is pointing at: {where} ({symbol})";
    }

    /// <summary>The tree node id this selection draws as selected, or null when the session has no selection.</summary>
    public string? TreeNodeId => Kind switch
    {
        CodebaseSelectionKind.None => null,
        CodebaseSelectionKind.File => "file:" + Path,
        CodebaseSelectionKind.Symbol => "symbol:" + (string.IsNullOrWhiteSpace(SymbolId) ? Path + "#" + Symbol : SymbolId),
        CodebaseSelectionKind.Diagnostic => "diag:" + (string.IsNullOrWhiteSpace(Detail) ? Path : Detail) + ":" + Line,
        CodebaseSelectionKind.DiffHunk => "hunk:" + Path,
        CodebaseSelectionKind.Task => "task:" + (Path ?? Detail ?? SymbolId),
        _ => null,
    };
}

/// <summary>A task projected from <see cref="IntoChat.OS.Modules.AI.Memory.IWork"/> into a codebase session (read-only; the work store owns tasks).</summary>
[GenerateSerializer, Alias("codebase.task")]
public sealed record CodebaseTaskItem(
    [property: Id(0)] string WorkId,
    [property: Id(1)] string Title,
    [property: Id(2)] string Owner,
    [property: Id(3)] string Key,
    [property: Id(4)] string Phase,
    [property: Id(5)] int Done,
    [property: Id(6)] int Total,
    [property: Id(7)] string? Error = null,
    [property: Id(8)] string? BlockedPrompt = null,
    [property: Id(9)] string? ConversationKey = null)
{
    /// <summary>True when the work is queued, running or blocked.</summary>
    public bool IsActive => Phase is "queued" or "running" or "blocked";

    /// <summary>True when the work is blocked waiting for a person.</summary>
    public bool IsBlocked => Phase is "blocked";

    /// <summary>True when the work completed, failed or was cancelled.</summary>
    public bool IsTerminal => Phase is "completed" or "failed" or "cancelled";
}

/// <summary>A symbol or file hit for the session's search view, from Roslyn or CodeGraph.</summary>
[GenerateSerializer, Alias("codebase.symbol-hit")]
public sealed record CodebaseSymbolHit(
    [property: Id(0)] string Name,
    [property: Id(1)] string Kind,
    [property: Id(2)] string RelativePath,
    [property: Id(3)] int Line,
    [property: Id(4)] string? Container = null,
    [property: Id(5)] string? Signature = null);

/// <summary>A line of the file the selection points at, with its number, for the session's code view.</summary>
[GenerateSerializer, Alias("codebase.file-line")]
public sealed record CodebaseFileLine([property: Id(0)] int Number, [property: Id(1)] string Text);

/// <summary>Published when the session's selection changes, whoever changed it (tree, diff, task panel, tool or Ino).</summary>
[Signal("codebase.selection.changed")]
public sealed record CodebaseSelectionChanged(CodebaseSelection Selection, string By) : Signal;

/// <summary>Published when the session opens a repository or a task is pointed at (a task selection is a session change).</summary>
[Signal("codebase.session.opened")]
public sealed record CodebaseSessionOpened(string Repository, string? SolutionPath, string By) : Signal;

/// <summary>Published when the session's task projection changes: the work changed, or the session read it again.</summary>
[Signal("codebase.tasks.changed")]
public sealed record CodebaseTasksChanged(
    string WorkId,
    string Phase,
    int ActiveCount,
    int BlockedCount,
    int CompletedCount,
    string By) : Signal;

/// <summary>
/// Read-only view of a brain's codebase session for Ino tools, MCP and screen tools: the selection, the projected tasks, the file
/// tree and the selected file's excerpt. Writes go through <see cref="ICodebaseSession"/> or the screen's commands.
/// </summary>
[NeuronAlias("codebase.view"), DefaultNeuronType("codebase.view"), DefaultNeuronKey(DefaultKey)]
[Description("Read-only view of the brain's codebase session: current selection, IWork tasks, repository tree nodes and the pointed file excerpt.")]
public interface ICodebaseSessionView
{
    const string DefaultKey = "default";

    [ReadOnlyCall, Interleaves]
    Task<CodebaseSelection> Selection(CancellationToken cancellationToken = default);

    [ReadOnlyCall, Interleaves]
    Task<CodebaseTaskItem[]> Tasks(CancellationToken cancellationToken = default);

    [ReadOnlyCall, Interleaves]
    Task<CodebaseSymbolHit[]> Tree(string? repository = null, CancellationToken cancellationToken = default);

    [ReadOnlyCall, Interleaves]
    Task<CodebaseFileLine[]> Excerpt(int? aroundLine = null, int radius = 20, CancellationToken cancellationToken = default);

    [ReadOnlyCall, Interleaves]
    Task<string?> Repository(CancellationToken cancellationToken = default);
}

/// <summary>
/// The one owner of a brain's codebase session: repository and worktree, solution path, the selection and expanded paths, the
/// Roslyn/CodeGraph snapshot references and the read-only projection of <see cref="IntoChat.OS.Modules.AI.Memory.IWork"/> tasks.
/// The aggregate is plain C#; this neuron is its Orleans host.
/// </summary>
[NeuronAlias("codebase.session"), DefaultNeuronType("codebase.session"), DefaultNeuronKey(DefaultKey)]
[Description("The brain's codebase session: open a repository, select a file/symbol/diagnostic/diff-hunk/task, expand tree folders, search symbols, inspect work tasks and request person-confirmed trash.")]
public interface ICodebaseSession
{
    const string DefaultKey = "default";

    static NeuronId Key(BrainId brain) => new(brain, "codebase.session", DefaultKey);

    [Description("Open a repository the brain may read (an allowlisted Roslyn repository or the configured checkout); loads the worktree and solution path and refreshes the task projection.")]
    Task<CodebaseSessionInfo> Open(string repository, string? solutionPath = null, CancellationToken cancellationToken = default);

    [ReadOnlyCall, Interleaves, Description("Read the whole session: repository, solution, selection, expanded paths, snapshot references and projected tasks.")]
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

    [ReadOnlyCall, Interleaves, Description("Search symbols and files in the open repository through Roslyn and CodeGraph.")]
    Task<CodebaseSymbolHit[]> Search(string query, int limit = 25, CancellationToken cancellationToken = default);

    [ReadOnlyCall, Interleaves, Description("Refresh the read-only projection of IWork tasks.")]
    Task<CodebaseTaskItem[]> RefreshTasks(CancellationToken cancellationToken = default);

    [ReadOnlyCall, Interleaves, Description("Read the lines around the selected line (or the requested line) of the selected file.")]
    Task<CodebaseFileLine[]> ReadLines(int? aroundLine = null, int radius = 20, CancellationToken cancellationToken = default);

    [Description("Cancel a durable work task through IWork.Cancel (requests the work item be cancelled; gated by the work contract's caller rules).")]
    Task<CodebaseTaskItem> CancelTask(string workId, string? reason = null, CancellationToken cancellationToken = default);

    [Description("Complete a durable work task through IWork.Complete (gated by the work contract's caller rules).")]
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

    [ReadOnlyCall, Interleaves, Description("Build a 3-tier Codebase Architecture Atlas (Bounded Contexts/Layers -> Modules/Aggregates -> Hotspot Files & Call Graph) enriched with active IWork tasks and Graph B Zettels/inhibitions.")]
    Task<CodebaseAtlasSnapshot> BuildAtlas(
        string? focusPath = null,
        CancellationToken cancellationToken = default)
        => Task.FromResult(new CodebaseAtlasSnapshot());
}

/// <summary>One node in the 3-tier Codebase Architecture Atlas (Tier 0 = Layer/Bounded Context, Tier 1 = Module/Slice, Tier 2 = Hotspot File/Symbol).</summary>
[GenerateSerializer, Alias("codebase.atlas-node")]
public sealed record CodebaseAtlasNode(
    [property: Id(0)] string Id = "",
    [property: Id(1)] string Label = "",
    [property: Id(2)] string Subtitle = "",
    [property: Id(3)] int Tier = 0,
    [property: Id(4)] string Kind = "module",
    [property: Id(5)] string ParentId = "",
    [property: Id(6)] string RelativePath = "",
    [property: Id(7)] int FileCount = 0,
    [property: Id(8)] int LineCount = 0,
    [property: Id(9)] int CallerCount = 0,
    [property: Id(10)] int ActiveTaskCount = 0,
    [property: Id(11)] int InhibitionCount = 0,
    [property: Id(12)] bool IsHotspot = false,
    [property: Id(13)] string[] RelatedTests = null!,
    [property: Id(14)] string[] ZettelSummaries = null!)
{
    public CodebaseAtlasNode()
        : this("", "", "", 0, "module", "", "", 0, 0, 0, 0, 0, false, [], [])
    {
    }
}

/// <summary>One dependency, containment, or call edge in the Codebase Architecture Atlas.</summary>
[GenerateSerializer, Alias("codebase.atlas-edge")]
public sealed record CodebaseAtlasEdge(
    [property: Id(0)] string Id = "",
    [property: Id(1)] string FromId = "",
    [property: Id(2)] string ToId = "",
    [property: Id(3)] string Kind = "depends",
    [property: Id(4)] string Label = "",
    [property: Id(5)] int Weight = 1,
    [property: Id(6)] bool IsViolation = false)
{
    public CodebaseAtlasEdge()
        : this("", "", "", "depends", "", 1, false)
    {
    }
}

/// <summary>Complete 3-tier Codebase Architecture Atlas snapshot for the open repository.</summary>
[GenerateSerializer, Alias("codebase.atlas-snapshot")]
public sealed record CodebaseAtlasSnapshot(
    [property: Id(0)] string Repository = "",
    [property: Id(1)] string? SolutionPath = null,
    [property: Id(2)] int TotalFiles = 0,
    [property: Id(3)] int TotalLines = 0,
    [property: Id(4)] int TestFiles = 0,
    [property: Id(5)] int TestLines = 0,
    [property: Id(6)] CodebaseAtlasNode[] Nodes = null!,
    [property: Id(7)] CodebaseAtlasEdge[] Edges = null!,
    [property: Id(8)] CodebaseTaskItem[] ActiveTasks = null!,
    [property: Id(9)] GiTurnReceipt[] RecentGiReceipts = null!)
{
    public CodebaseAtlasSnapshot()
        : this("", null, 0, 0, 0, 0, [], [], [], [])
    {
    }
}

/// <summary>Result of running the real compiler/analyzer + git diff oracle against the open codebase session.</summary>
[GenerateSerializer, Alias("codebase.build-oracle-report")]
public sealed record CodebaseBuildOracleReport(
    [property: Id(0)] bool Succeeded = false,
    [property: Id(1)] int ExitCode = 0,
    [property: Id(2)] string[] DiagnosticCodes = null!,
    [property: Id(3)] string DiffSummary = "",
    [property: Id(4)] string OutputExcerpt = "",
    [property: Id(5)] DecisionOutcomeResult? RecordedOutcome = null)
{
    public CodebaseBuildOracleReport()
        : this(false, 0, [], string.Empty, string.Empty, null)
    {
    }
}

/// <summary>A trash plan the session raised for a path and is waiting for the person to answer.</summary>
[GenerateSerializer, Alias("codebase.pending-trash")]
public sealed record CodebasePendingTrash(
    [property: Id(0)] string PlanId = null!,
    [property: Id(1)] string Path = null!);

/// <summary>The persisted aggregate of a brain's codebase session.</summary>
[GenerateSerializer, Alias("codebase.session-info")]
public sealed record CodebaseSessionInfo(
    [property: Id(0)] string? Repository = null,
    [property: Id(1)] string? WorktreePath = null,
    [property: Id(2)] string? SolutionPath = null,
    [property: Id(3)] CodebaseSelection Selection = null!,
    [property: Id(4)] string[] ExpandedPaths = null!,
    [property: Id(5)] string[] TreeNodes = null!,
    [property: Id(6)] string? RoslynSnapshot = null,
    [property: Id(7)] string? CodeGraphSnapshot = null,
    [property: Id(8)] CodebaseTaskItem[] Tasks = null!,
    [property: Id(9)] long Revision = 0,
    [property: Id(10)] string? LastAction = null)
{
    public CodebaseSessionInfo()
        : this(null, null, null, CodebaseSelection.None, [], [], null, null, [], 0, null)
    {
    }

    /// <summary>Trash plans raised by the session and still waiting for the person's answer (added after the original record; absent in earlier state).</summary>
    [property: Id(11)] public CodebasePendingTrash[] PendingTrash { get; init; } = null!;

    /// <summary>Recent GI turn receipts observed in this codebase session.</summary>
    [property: Id(12), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public GiTurnReceipt[] RecentGiReceipts { get; init; } = [];
}

/// <summary>What a <see cref="ICodebaseSession.RequestTrash"/> asked and what the person answered; nothing is removed unless approved.</summary>
[GenerateSerializer, Alias("codebase.trash-result")]
public sealed record CodebaseTrashResult(
    [property: Id(0)] string? Path = null,
    [property: Id(1)] string? PlanId = null,
    [property: Id(2)] bool Approved = false,
    [property: Id(3)] bool Removed = false,
    [property: Id(4)] string? Reason = null,
    [property: Id(5)] string? Message = null)
{
    public CodebaseTrashResult()
        : this(null, null, false, false, null, null)
    {
    }
}
