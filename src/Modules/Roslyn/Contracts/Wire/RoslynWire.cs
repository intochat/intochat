using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;

namespace IntoChat.OS.Modules.Microsoft.Roslyn;

public static class RoslynBridgeOperations
{
    public const string WorkspaceOpen = "workspace-open";
    public const string WorkspaceReload = "workspace-reload";
    public const string WorkspaceStatus = "workspace-status";
    public const string WorkspaceFindSymbols = "workspace-find-symbols";
    public const string WorkspaceReferences = "workspace-references";
    public const string WorkspaceDiagnostics = "workspace-diagnostics";
    public const string WorkspaceMap = "workspace-map";
    public const string WorkspaceSkeleton = "workspace-skeleton";
    public const string WorkspaceMember = "workspace-member";
    public const string WorkspaceCallers = "workspace-callers";
    public const string WorkspaceImplementations = "workspace-implementations";
    public const string WorkspaceDerived = "workspace-derived";
    public const string WorkspaceCheckEdits = "workspace-check-edits";
    public const string WorkspaceCommitEdits = "workspace-commit-edits";

    public const string CodeGraphIndex = "codegraph-index";
    public const string CodeGraphSearch = "codegraph-search";
    public const string CodeGraphOutline = "codegraph-outline";
    public const string CodeGraphCallers = "codegraph-callers";

    public const string WorktreeInspectSymbols = "worktree-inspect-symbols";
    public const string WorktreeAnalyze = "worktree-analyze";
    public const string WorktreeApplyEdits = "worktree-apply-edits";

    public const string DevBoxState = "devbox-state";
    public const string DevBoxSearch = "devbox-search";
    public const string DevBoxOutline = "devbox-outline";
    public const string DevBoxCallers = "devbox-callers";
    public const string DevBoxDiagnostics = "devbox-diagnostics";
    public const string DevBoxApplyEdits = "devbox-apply-edits";
}

public sealed record RoslynEmptyWireRequest;

public sealed record RoslynWorkspaceOpenWireRequest(string SolutionPath);

public sealed record RoslynWorkspaceStatusWireResponse(
    WorkspacePhase Phase,
    string? SolutionPath,
    int ProjectCount,
    int DocumentCount,
    string? Detail,
    bool ReloadNeeded = false);

public sealed record RoslynEditSetWireRequest(EditRequest[] Edits);

public sealed record CodeGraphIndexWireRequest(
    string RepositoryPathOrId,
    bool Force = false,
    string[]? AllowedRoots = null,
    Dictionary<string, string>? Repositories = null);

public sealed record CodeGraphSearchWireRequest(
    string RepositoryPathOrId,
    string Query,
    int Limit = 20,
    string[]? AllowedRoots = null,
    Dictionary<string, string>? Repositories = null);

public sealed record CodeGraphOutlineWireRequest(
    string RepositoryPathOrId,
    string RelativeFilePath,
    string[]? AllowedRoots = null,
    Dictionary<string, string>? Repositories = null);

public sealed record CodeGraphCallersWireRequest(
    string RepositoryPathOrId,
    string SymbolName,
    int Limit = 20,
    string[]? AllowedRoots = null,
    Dictionary<string, string>? Repositories = null);

public sealed record WorktreeInspectSymbolsWireRequest(string WorktreeRoot, string? RelativeFilter = null);

public sealed record WorktreeAnalyzeWireRequest(string WorktreeRoot, string[]? RelativePaths = null);

public sealed record WorktreeApplyEditsWireRequest(string WorktreeRoot, WorktreeCSharpEdit[] Edits);

public sealed record DevBoxRootWireRequest(string WorktreeRoot);

public sealed record DevBoxSearchWireRequest(string WorktreeRoot, string Query, int Limit = 50);

public sealed record DevBoxOutlineWireRequest(string WorktreeRoot, string RelativePath);

public sealed record DevBoxCallersWireRequest(string WorktreeRoot, string SymbolId, int Limit = 50);

public sealed record DevBoxDiagnosticsWireRequest(
    string WorktreeRoot,
    string? RelativePath = null,
    string? ProjectName = null,
    int Limit = 100);

public sealed record DevBoxApplyEditsWireRequest(string WorktreeRoot, RoslynWorktreeEdit[] Edits);

public sealed record RoslynWireErrorResponse(string Error, string? ExceptionKind = null);

[JsonSourceGenerationOptions(JsonSerializerDefaults.Web)]
[JsonSerializable(typeof(RoslynEmptyWireRequest))]
[JsonSerializable(typeof(RoslynWorkspaceOpenWireRequest))]
[JsonSerializable(typeof(RoslynWorkspaceStatusWireResponse))]
[JsonSerializable(typeof(RoslynEditSetWireRequest))]
[JsonSerializable(typeof(RoslynWireErrorResponse))]
[JsonSerializable(typeof(OpenWorkspace))]
[JsonSerializable(typeof(WorkspaceReceipt))]
[JsonSerializable(typeof(WorkspaceSnapshot))]
[JsonSerializable(typeof(WorkspacePhase))]
[JsonSerializable(typeof(SymbolSearch))]
[JsonSerializable(typeof(SymbolSearchResult))]
[JsonSerializable(typeof(SymbolHit))]
[JsonSerializable(typeof(ReferenceSearch))]
[JsonSerializable(typeof(ReferenceSearchResult))]
[JsonSerializable(typeof(ReferenceHit))]
[JsonSerializable(typeof(DiagnosticsQuery))]
[JsonSerializable(typeof(DiagnosticsResult))]
[JsonSerializable(typeof(DiagnosticHit))]
[JsonSerializable(typeof(MapQuery))]
[JsonSerializable(typeof(SolutionMap))]
[JsonSerializable(typeof(ProjectNode))]
[JsonSerializable(typeof(ProjectEdge))]
[JsonSerializable(typeof(SkeletonQuery))]
[JsonSerializable(typeof(Skeleton))]
[JsonSerializable(typeof(SkeletonMember))]
[JsonSerializable(typeof(MemberQuery))]
[JsonSerializable(typeof(MemberSource))]
[JsonSerializable(typeof(CallersQuery))]
[JsonSerializable(typeof(CallersResult))]
[JsonSerializable(typeof(CallerHit))]
[JsonSerializable(typeof(ImplementationsQuery))]
[JsonSerializable(typeof(DerivedQuery))]
[JsonSerializable(typeof(EditKind))]
[JsonSerializable(typeof(EditRequest))]
[JsonSerializable(typeof(EditCheck))]
[JsonSerializable(typeof(EditCommit))]
[JsonSerializable(typeof(SyntaxReview))]
[JsonSerializable(typeof(SyntaxSource))]
[JsonSerializable(typeof(SyntaxFindingKind))]
[JsonSerializable(typeof(SyntaxFinding))]
[JsonSerializable(typeof(SyntaxReviewResult))]
[JsonSerializable(typeof(CodingWorkspaceChanged))]
[JsonSerializable(typeof(CodeGraphIndexWireRequest))]
[JsonSerializable(typeof(CodeGraphSearchWireRequest))]
[JsonSerializable(typeof(CodeGraphOutlineWireRequest))]
[JsonSerializable(typeof(CodeGraphCallersWireRequest))]
[JsonSerializable(typeof(CodeIndexStatus))]
[JsonSerializable(typeof(CodeSymbolNode))]
[JsonSerializable(typeof(CodeSymbolSearchResult))]
[JsonSerializable(typeof(CodeOutlineMember))]
[JsonSerializable(typeof(CodeFileOutline))]
[JsonSerializable(typeof(CodeCallerNode))]
[JsonSerializable(typeof(CodeCallersResult))]
[JsonSerializable(typeof(WorktreeInspectSymbolsWireRequest))]
[JsonSerializable(typeof(WorktreeAnalyzeWireRequest))]
[JsonSerializable(typeof(WorktreeApplyEditsWireRequest))]
[JsonSerializable(typeof(WorktreeCSharpEditKind))]
[JsonSerializable(typeof(WorktreeSymbolInfo))]
[JsonSerializable(typeof(WorktreeSymbolInfo[]))]
[JsonSerializable(typeof(WorktreeDiagnostic))]
[JsonSerializable(typeof(WorktreeDiagnostic[]))]
[JsonSerializable(typeof(WorktreeCSharpEdit))]
[JsonSerializable(typeof(WorktreeEditSummary))]
[JsonSerializable(typeof(DevBoxRootWireRequest))]
[JsonSerializable(typeof(DevBoxSearchWireRequest))]
[JsonSerializable(typeof(DevBoxOutlineWireRequest))]
[JsonSerializable(typeof(DevBoxCallersWireRequest))]
[JsonSerializable(typeof(DevBoxDiagnosticsWireRequest))]
[JsonSerializable(typeof(DevBoxApplyEditsWireRequest))]
[JsonSerializable(typeof(RoslynWorktreeEditKind))]
[JsonSerializable(typeof(RoslynWorktreeEdit))]
[JsonSerializable(typeof(RoslynSolutionStateSnapshot))]
[JsonSerializable(typeof(RoslynSymbolMatch))]
[JsonSerializable(typeof(RoslynSymbolMatch[]))]
[JsonSerializable(typeof(RoslynOutlineNode))]
[JsonSerializable(typeof(RoslynOutlineNode[]))]
[JsonSerializable(typeof(RoslynCallerMatch))]
[JsonSerializable(typeof(RoslynCallerMatch[]))]
[JsonSerializable(typeof(RoslynDiagnosticEntry))]
[JsonSerializable(typeof(RoslynDiagnosticEntry[]))]
[JsonSerializable(typeof(RoslynWorktreeEditResult))]
public sealed partial class RoslynWireJsonContext : JsonSerializerContext;
