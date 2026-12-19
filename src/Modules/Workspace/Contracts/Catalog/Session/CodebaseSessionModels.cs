using System.Text.Json.Serialization;
using DigitalBrain.Contracts;
using IntoChat.OS.Modules.AI.Decisions;
using IntoChat.OS.Modules.AI.Resonance;

namespace IntoChat.OS.Modules.Apps.Session;

[JsonConverter(typeof(JsonStringEnumConverter<CodebaseSelectionKind>))]
public enum CodebaseSelectionKind
{
    None = 0,
    [JsonStringEnumMemberName("file")] File = 1,
    [JsonStringEnumMemberName("symbol")] Symbol = 2,
    [JsonStringEnumMemberName("diagnostic")] Diagnostic = 3,
    [JsonStringEnumMemberName("diff-hunk")] DiffHunk = 4,
    [JsonStringEnumMemberName("task")] Task = 5,
}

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
    public static CodebaseSelection None { get; } = new();

    public static CodebaseSelection FileAt(string repository, string path) => new(CodebaseSelectionKind.File, repository, path);

    public static CodebaseSelection SymbolAt(string repository, string path, string symbolId, string? symbol = null, int? line = null)
        => new(CodebaseSelectionKind.Symbol, repository, path, line, SymbolId: symbolId, Symbol: symbol);

    public string Describe()
    {
        var where = Path ?? "(no path)";
        if (Line is { } line)
        {
            where += ":" + line.ToString(System.Globalization.CultureInfo.InvariantCulture);
            if (Column is { } column) { where += ":" + column.ToString(System.Globalization.CultureInfo.InvariantCulture); }
        }
        var symbol = Symbol ?? SymbolId;
        return string.IsNullOrWhiteSpace(symbol) ? $"User is pointing at: {where}" : $"User is pointing at: {where} ({symbol})";
    }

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
    public bool IsActive => Phase is "queued" or "running" or "blocked";
    public bool IsBlocked => Phase is "blocked";
    public bool IsTerminal => Phase is "completed" or "failed" or "cancelled";
}

[GenerateSerializer, Alias("codebase.symbol-hit")]
public sealed record CodebaseSymbolHit(
    [property: Id(0)] string Name,
    [property: Id(1)] string Kind,
    [property: Id(2)] string RelativePath,
    [property: Id(3)] int Line,
    [property: Id(4)] string? Container = null,
    [property: Id(5)] string? Signature = null);

[GenerateSerializer, Alias("codebase.file-line")]
public sealed record CodebaseFileLine([property: Id(0)] int Number, [property: Id(1)] string Text);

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
    public CodebaseAtlasNode() : this("", "", "", 0, "module", "", "", 0, 0, 0, 0, 0, false, [], []) { }
}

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
    public CodebaseAtlasEdge() : this("", "", "", "depends", "", 1, false) { }
}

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
    public CodebaseAtlasSnapshot() : this("", null, 0, 0, 0, 0, [], [], [], []) { }
}

[GenerateSerializer, Alias("codebase.build-oracle-report")]
public sealed record CodebaseBuildOracleReport(
    [property: Id(0)] bool Succeeded = false,
    [property: Id(1)] int ExitCode = 0,
    [property: Id(2)] string[] DiagnosticCodes = null!,
    [property: Id(3)] string DiffSummary = "",
    [property: Id(4)] string OutputExcerpt = "",
    [property: Id(5)] DecisionOutcomeResult? RecordedOutcome = null)
{
    public CodebaseBuildOracleReport() : this(false, 0, [], string.Empty, string.Empty, null) { }
}

[GenerateSerializer, Alias("codebase.pending-trash")]
public sealed record CodebasePendingTrash([property: Id(0)] string PlanId = null!, [property: Id(1)] string Path = null!);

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
    public CodebaseSessionInfo() : this(null, null, null, CodebaseSelection.None, [], [], null, null, [], 0, null) { }

    [property: Id(11)] public CodebasePendingTrash[] PendingTrash { get; init; } = null!;

    [property: Id(12), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public GiTurnReceipt[] RecentGiReceipts { get; init; } = [];
}

[GenerateSerializer, Alias("codebase.trash-result")]
public sealed record CodebaseTrashResult(
    [property: Id(0)] string? Path = null,
    [property: Id(1)] string? PlanId = null,
    [property: Id(2)] bool Approved = false,
    [property: Id(3)] bool Removed = false,
    [property: Id(4)] string? Reason = null,
    [property: Id(5)] string? Message = null)
{
    public CodebaseTrashResult() : this(null, null, false, false, null, null) { }
}
