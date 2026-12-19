namespace IntoChat.OS.Modules.Microsoft.Roslyn;

public enum WorkspacePhase
{
    NotOpened = 0,
    Opening = 1,
    Ready = 2,
    Failed = 3,
}

public sealed record OpenWorkspace(
    string SolutionPath,
    long? ExpectedVersion = null);

public sealed record WorkspaceReceipt(string Key, long Generation);

public sealed record WorkspaceSnapshot(
    string? SolutionPath,
    WorkspacePhase Phase,
    int ProjectCount,
    int DocumentCount,
    string? Detail,
    long Generation,
    bool ReloadNeeded = false);

public sealed record SymbolSearch(
    string Query = "",
    int Limit = 20,
    string? Path = null,
    bool IncludeLocals = false);

public sealed record SymbolHit(
    string Id,
    string Kind,
    string Name,
    string Display,
    string Project,
    string Path,
    int Line);

public sealed record SymbolSearchResult(
    IReadOnlyList<SymbolHit> Items,
    int TotalCount,
    bool Truncated);

public sealed record ReferenceSearch(string SymbolId, int Limit = 50);

public sealed record ReferenceHit(
    string Path,
    int Line,
    string Project,
    string Text,
    bool Generated);

public sealed record ReferenceSearchResult(
    string SymbolId,
    IReadOnlyList<ReferenceHit> Items,
    int TotalCount,
    bool Truncated);

public sealed record DiagnosticsQuery(
    string? Path = null,
    string? Project = null,
    int Limit = 50);

public sealed record DiagnosticHit(
    string Id,
    string Severity,
    string Message,
    string Path,
    int Line);

public sealed record DiagnosticsResult(
    IReadOnlyList<DiagnosticHit> Items,
    int ErrorCount,
    int WarningCount,
    bool Truncated,
    int TotalCount);

public sealed record MapQuery(bool IncludeDocumentCounts = true);

public sealed record ProjectNode(
    string Name,
    string Path,
    string Cluster,
    int DocumentCount);

public sealed record ProjectEdge(string From, string To);

public sealed record SolutionMap(
    string SolutionPath,
    ProjectNode[] Projects,
    ProjectEdge[] References);

public sealed record SkeletonQuery(string Path);

public sealed record SkeletonMember(
    string Id,
    string Kind,
    string Signature,
    int Line,
    int Depth);

public sealed record Skeleton(
    string Path,
    string Project,
    IReadOnlyList<SkeletonMember> Members);

public sealed record MemberQuery(string SymbolId);

public sealed record MemberSource(
    string Id,
    string Path,
    int StartLine,
    int EndLine,
    string Source);

public sealed record CallersQuery(string SymbolId, int Limit = 50);

public sealed record CallerHit(
    string Id,
    string Display,
    string Path,
    int Line,
    string Project);

public sealed record CallersResult(
    string SymbolId,
    IReadOnlyList<CallerHit> Items,
    int TotalCount,
    bool Truncated);

public sealed record ImplementationsQuery(string SymbolId, int Limit = 50);

public sealed record DerivedQuery(string SymbolId, int Limit = 50);
