using DigitalBrain;

namespace IntoChat.OS.Modules.Microsoft.Roslyn;

public enum EditKind
{
    ReplaceMember = 0,
    InsertMember = 1,
    AddUsing = 2,
    ReplaceRange = 3,
    Rename = 4,
    ApplyCodeFix = 5,
}

public sealed record EditRequest(
    EditKind Kind,
    string? SymbolId = null,
    string? Path = null,
    string? Source = null,
    string? NewName = null,
    int? StartLine = null,
    int? EndLine = null,
    string? Namespace = null,
    string? DiagnosticId = null,
    string? FixTitle = null);

public sealed record EditCheck(
    IReadOnlyList<DiagnosticHit> Diagnostics,
    string Diff,
    int? FailingEdit,
    string? Detail,
    bool HasErrors);

public sealed record EditCommit(
    IReadOnlyList<DiagnosticHit> Diagnostics,
    string Diff,
    IReadOnlyList<string> WrittenPaths,
    long SnapshotVersion,
    string? Detail,
    bool HasErrors);

[Signal("coding.workspace-changed")]
public sealed record CodingWorkspaceChanged(
    string Key,
    long Generation,
    WorkspacePhase Phase) : DigitalBrain.Signal;

public sealed record CodeIndexStatus(
    string Repository,
    int FileCount,
    int SymbolCount,
    bool Refreshed);

public sealed record CodeSymbolNode(
    string Name,
    string Kind,
    string Container,
    string Signature,
    string RelativePath,
    int Line,
    int EndLine);

public sealed record CodeSymbolSearchResult(
    string Repository,
    IReadOnlyList<CodeSymbolNode> Symbols,
    int TotalCount,
    bool Truncated);

public sealed record CodeOutlineMember(
    string Name,
    string Kind,
    string Signature,
    int Line,
    int EndLine,
    int Depth);

public sealed record CodeFileOutline(
    string Repository,
    string RelativePath,
    string? Namespace,
    IReadOnlyList<CodeOutlineMember> Members);

public sealed record CodeCallerNode(
    string CallerSymbol,
    string CallerKind,
    string CallerSignature,
    string CalleeExpression,
    string RelativePath,
    int Line);

public sealed record CodeCallersResult(
    string Repository,
    string SymbolName,
    IReadOnlyList<CodeCallerNode> Callers,
    int TotalCount,
    bool Truncated);

public sealed record SyntaxReview(IReadOnlyList<SyntaxSource> Sources);

public sealed record SyntaxSource(string Path, string Text);

public enum SyntaxFindingKind
{
    Analyzer,
    ArchitectureFact,
}

public sealed record SyntaxFinding(
    string RuleId,
    SyntaxFindingKind Kind,
    string Path,
    int Line,
    bool Blocking,
    string Message);

public sealed record SyntaxReviewResult(IReadOnlyList<SyntaxFinding> Findings);
