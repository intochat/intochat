namespace IntoChat.OS.Modules.Microsoft.Roslyn;

public enum RoslynWorktreeEditKind
{
    ReplaceFileText = 0,
    AddOrReplaceMember = 1,
    RemoveMember = 2,
    AddUsing = 3,
    CreateTypeFile = 4,
    ReplaceLineRange = 5,
}

public sealed record RoslynWorktreeEdit(
    RoslynWorktreeEditKind Kind,
    string RelativePath,
    string? TypeName = null,
    string? MemberName = null,
    string? NamespaceName = null,
    string? Source = null,
    string? TypeKind = null,
    string? BaseTypes = null,
    int? StartLine = null,
    int? EndLine = null);

public sealed record RoslynSolutionStateSnapshot(
    string? SolutionOrProjectPath,
    bool Ready,
    int ProjectCount,
    int DocumentCount,
    int LoadedReferencesCount,
    int ErrorCount,
    int WarningCount,
    string? Detail);

public sealed record RoslynSymbolMatch(
    string SymbolId,
    string Kind,
    string Name,
    string DisplayName,
    string ProjectName,
    string RelativePath,
    int Line);

public sealed record RoslynOutlineNode(
    string SymbolId,
    string Kind,
    string Signature,
    int Line,
    int Depth);

public sealed record RoslynCallerMatch(
    string CallerSymbolId,
    string CallerDisplayName,
    string RelativePath,
    int Line,
    string ProjectName);

public sealed record RoslynDiagnosticEntry(
    string Id,
    string Severity,
    string Message,
    string RelativePath,
    int Line,
    int Column,
    bool IsSemantic);

public sealed record RoslynWorktreeEditResult(
    bool Succeeded,
    string[] TouchedFiles,
    RoslynDiagnosticEntry[] Diagnostics,
    string Diff,
    string? Detail = null);

public interface IDevBoxRoslynEngine
{
    Task<RoslynSolutionStateSnapshot> GetStateAsync(string worktreeRoot, CancellationToken ct = default);

    Task<RoslynSymbolMatch[]> SearchSymbolsAsync(string worktreeRoot, string query, int limit = 50, CancellationToken ct = default);

    Task<RoslynOutlineNode[]> OutlineAsync(string worktreeRoot, string relativePath, CancellationToken ct = default);

    Task<RoslynCallerMatch[]> CallersOfAsync(string worktreeRoot, string symbolId, int limit = 50, CancellationToken ct = default);

    Task<RoslynDiagnosticEntry[]> DiagnosticsAsync(
        string worktreeRoot,
        string? relativePath = null,
        string? projectName = null,
        int limit = 100,
        CancellationToken ct = default);

    Task<RoslynWorktreeEditResult> ApplyEditsAsync(
        string worktreeRoot,
        IReadOnlyList<RoslynWorktreeEdit> edits,
        CancellationToken ct = default);
}

public enum WorktreeCSharpEditKind
{
    AddUsing = 0,
    AddOrReplaceMember = 1,
    RemoveMember = 2,
    CreateTypeFile = 3,
}

public sealed record WorktreeSymbolInfo(
    string Name,
    string Namespace,
    string Kind,
    string FilePath,
    int Line,
    string[] Members);

public sealed record WorktreeDiagnostic(
    string Id,
    string Severity,
    string Message,
    string FilePath,
    int Line);

public sealed record WorktreeCSharpEdit(
    WorktreeCSharpEditKind Kind,
    string RelativePath,
    string? TypeName = null,
    string? MemberName = null,
    string? NamespaceName = null,
    string? Source = null,
    string? TypeKind = null,
    string? BaseTypes = null);

public sealed record WorktreeEditSummary(
    bool Succeeded,
    string[] TouchedFiles,
    WorktreeDiagnostic[] Diagnostics,
    string Diff,
    string? Detail = null);

public interface IWorktreeRoslyn
{
    Task<IReadOnlyList<WorktreeSymbolInfo>> InspectSymbolsAsync(
        string worktreeRoot,
        string? relativeFilter = null,
        CancellationToken ct = default);

    Task<IReadOnlyList<WorktreeDiagnostic>> AnalyzeAsync(
        string worktreeRoot,
        IReadOnlyList<string>? relativePaths = null,
        CancellationToken ct = default);

    Task<WorktreeEditSummary> ApplyEditsAsync(
        string worktreeRoot,
        IReadOnlyList<WorktreeCSharpEdit> edits,
        CancellationToken ct = default);
}
