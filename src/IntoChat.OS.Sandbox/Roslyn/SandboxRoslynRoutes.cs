using System.Collections.Frozen;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;
using IntoChat.OS.Modules.Microsoft.Roslyn;

namespace IntoChat.OS.Sandbox.Roslyn;

internal static class SandboxRoslynRoutes
{
    public static readonly FrozenDictionary<string, Func<SandboxRoslynHost, HttpContext, CancellationToken, Task<IResult>>> HttpHandlers =
        BuildHttpHandlers();

    public static readonly FrozenDictionary<string, Func<SandboxRoslynHost, object, CancellationToken, Task<object>>> InProcessHandlers =
        BuildInProcessHandlers();

    public static void MapEndpoints(RouteGroupBuilder roslyn)
    {
        foreach (var entry in HttpHandlers)
        {
            var handler = entry.Value;
            roslyn.MapPost("/" + entry.Key, (HttpContext http, SandboxRoslynHost host, CancellationToken ct) =>
                host.ExecuteHttpHandlerAsync(handler, http, ct));
        }
    }

    private static FrozenDictionary<string, Func<SandboxRoslynHost, HttpContext, CancellationToken, Task<IResult>>> BuildHttpHandlers()
    {
        var map = new Dictionary<string, Func<SandboxRoslynHost, HttpContext, CancellationToken, Task<IResult>>>(StringComparer.Ordinal);
        AddWorkspaceHttpRoutes(map);
        AddGraphAndDevBoxHttpRoutes(map);
        return map.ToFrozenDictionary(StringComparer.Ordinal);
    }

    private static void AddWorkspaceHttpRoutes(Dictionary<string, Func<SandboxRoslynHost, HttpContext, CancellationToken, Task<IResult>>> map)
    {
        var j = RoslynWireJsonContext.Default;
        map[RoslynBridgeOperations.WorkspaceOpen] = Wrap<RoslynWorkspaceOpenWireRequest, RoslynWorkspaceStatusWireResponse>(j.RoslynWorkspaceOpenWireRequest, j.RoslynWorkspaceStatusWireResponse, (h, r, ct) => h.OpenWorkspaceAsync(r, ct));
        map[RoslynBridgeOperations.WorkspaceReload] = Wrap<RoslynEmptyWireRequest, RoslynWorkspaceStatusWireResponse>(j.RoslynEmptyWireRequest, j.RoslynWorkspaceStatusWireResponse, (h, _, ct) => h.ReloadWorkspaceAsync(ct));
        map[RoslynBridgeOperations.WorkspaceStatus] = Wrap<RoslynEmptyWireRequest, RoslynWorkspaceStatusWireResponse>(j.RoslynEmptyWireRequest, j.RoslynWorkspaceStatusWireResponse, (h, _, _) => Task.FromResult(h.ReadStatus()));
        map[RoslynBridgeOperations.WorkspaceFindSymbols] = Wrap<SymbolSearch, SymbolSearchResult>(j.SymbolSearch, j.SymbolSearchResult, (h, r, ct) => h.Workspace.FindSymbolsAsync(r, ct));
        map[RoslynBridgeOperations.WorkspaceReferences] = Wrap<ReferenceSearch, ReferenceSearchResult>(j.ReferenceSearch, j.ReferenceSearchResult, (h, r, ct) => h.Workspace.ReferencesAsync(r, ct));
        map[RoslynBridgeOperations.WorkspaceDiagnostics] = Wrap<DiagnosticsQuery, DiagnosticsResult>(j.DiagnosticsQuery, j.DiagnosticsResult, (h, r, ct) => h.Workspace.DiagnosticsAsync(r, ct));
        map[RoslynBridgeOperations.WorkspaceMap] = Wrap<MapQuery, SolutionMap>(j.MapQuery, j.SolutionMap, (h, r, ct) => h.Workspace.MapAsync(r, ct));
        map[RoslynBridgeOperations.WorkspaceSkeleton] = Wrap<SkeletonQuery, Skeleton>(j.SkeletonQuery, j.Skeleton, (h, r, ct) => h.Workspace.SkeletonAsync(r, ct));
        map[RoslynBridgeOperations.WorkspaceMember] = Wrap<MemberQuery, MemberSource>(j.MemberQuery, j.MemberSource, (h, r, ct) => h.Workspace.MemberAsync(r, ct));
        map[RoslynBridgeOperations.WorkspaceCallers] = Wrap<CallersQuery, CallersResult>(j.CallersQuery, j.CallersResult, (h, r, ct) => h.Workspace.CallersAsync(r, ct));
        map[RoslynBridgeOperations.WorkspaceImplementations] = Wrap<ImplementationsQuery, SymbolSearchResult>(j.ImplementationsQuery, j.SymbolSearchResult, (h, r, ct) => h.Workspace.ImplementationsAsync(r, ct));
        map[RoslynBridgeOperations.WorkspaceDerived] = Wrap<DerivedQuery, SymbolSearchResult>(j.DerivedQuery, j.SymbolSearchResult, (h, r, ct) => h.Workspace.DerivedAsync(r, ct));
        map[RoslynBridgeOperations.WorkspaceCheckEdits] = Wrap<RoslynEditSetWireRequest, EditCheck>(j.RoslynEditSetWireRequest, j.EditCheck, (h, r, ct) => h.CheckEditsAsync(r, ct));
        map[RoslynBridgeOperations.WorkspaceCommitEdits] = Wrap<RoslynEditSetWireRequest, EditCommit>(j.RoslynEditSetWireRequest, j.EditCommit, (h, r, ct) => h.CommitEditsAsync(r, ct));
    }

    private static void AddGraphAndDevBoxHttpRoutes(Dictionary<string, Func<SandboxRoslynHost, HttpContext, CancellationToken, Task<IResult>>> map)
    {
        var j = RoslynWireJsonContext.Default;
        map[RoslynBridgeOperations.CodeGraphIndex] = Wrap<CodeGraphIndexWireRequest, CodeIndexStatus>(j.CodeGraphIndexWireRequest, j.CodeIndexStatus, (h, r, ct) => h.GraphFor(r.AllowedRoots, r.Repositories).IndexRepositoryAsync(r.RepositoryPathOrId, r.Force, ct));
        map[RoslynBridgeOperations.CodeGraphSearch] = Wrap<CodeGraphSearchWireRequest, CodeSymbolSearchResult>(j.CodeGraphSearchWireRequest, j.CodeSymbolSearchResult, (h, r, ct) => h.GraphFor(r.AllowedRoots, r.Repositories).SearchSymbolsAsync(r.RepositoryPathOrId, r.Query, r.Limit, ct));
        map[RoslynBridgeOperations.CodeGraphOutline] = Wrap<CodeGraphOutlineWireRequest, CodeFileOutline>(j.CodeGraphOutlineWireRequest, j.CodeFileOutline, (h, r, ct) => h.GraphFor(r.AllowedRoots, r.Repositories).FileOutlineAsync(r.RepositoryPathOrId, r.RelativeFilePath, ct));
        map[RoslynBridgeOperations.CodeGraphCallers] = Wrap<CodeGraphCallersWireRequest, CodeCallersResult>(j.CodeGraphCallersWireRequest, j.CodeCallersResult, (h, r, ct) => h.GraphFor(r.AllowedRoots, r.Repositories).FindCallersAsync(r.RepositoryPathOrId, r.SymbolName, r.Limit, ct));
        map[RoslynBridgeOperations.WorktreeInspectSymbols] = Wrap<WorktreeInspectSymbolsWireRequest, WorktreeSymbolInfo[]>(j.WorktreeInspectSymbolsWireRequest, j.WorktreeSymbolInfoArray, (h, r, ct) => h.WorktreeInspectAsync(r, ct));
        map[RoslynBridgeOperations.WorktreeAnalyze] = Wrap<WorktreeAnalyzeWireRequest, WorktreeDiagnostic[]>(j.WorktreeAnalyzeWireRequest, j.WorktreeDiagnosticArray, (h, r, ct) => h.WorktreeAnalyzeAsync(r, ct));
        map[RoslynBridgeOperations.WorktreeApplyEdits] = Wrap<WorktreeApplyEditsWireRequest, WorktreeEditSummary>(j.WorktreeApplyEditsWireRequest, j.WorktreeEditSummary, (h, r, ct) => h.WorktreeApplyAsync(r, ct));
        map[RoslynBridgeOperations.DevBoxState] = Wrap<DevBoxRootWireRequest, RoslynSolutionStateSnapshot>(j.DevBoxRootWireRequest, j.RoslynSolutionStateSnapshot, (h, r, ct) => h.DevBox.GetStateAsync(h.RequireAllowed(r.WorktreeRoot), ct));
        map[RoslynBridgeOperations.DevBoxSearch] = Wrap<DevBoxSearchWireRequest, RoslynSymbolMatch[]>(j.DevBoxSearchWireRequest, j.RoslynSymbolMatchArray, (h, r, ct) => h.DevBox.SearchSymbolsAsync(h.RequireAllowed(r.WorktreeRoot), r.Query, r.Limit, ct));
        map[RoslynBridgeOperations.DevBoxOutline] = Wrap<DevBoxOutlineWireRequest, RoslynOutlineNode[]>(j.DevBoxOutlineWireRequest, j.RoslynOutlineNodeArray, (h, r, ct) => h.DevBox.OutlineAsync(h.RequireAllowed(r.WorktreeRoot), r.RelativePath, ct));
        map[RoslynBridgeOperations.DevBoxCallers] = Wrap<DevBoxCallersWireRequest, RoslynCallerMatch[]>(j.DevBoxCallersWireRequest, j.RoslynCallerMatchArray, (h, r, ct) => h.DevBox.CallersOfAsync(h.RequireAllowed(r.WorktreeRoot), r.SymbolId, r.Limit, ct));
        map[RoslynBridgeOperations.DevBoxDiagnostics] = Wrap<DevBoxDiagnosticsWireRequest, RoslynDiagnosticEntry[]>(j.DevBoxDiagnosticsWireRequest, j.RoslynDiagnosticEntryArray, (h, r, ct) => h.DevBox.DiagnosticsAsync(h.RequireAllowed(r.WorktreeRoot), r.RelativePath, r.ProjectName, r.Limit, ct));
        map[RoslynBridgeOperations.DevBoxApplyEdits] = Wrap<DevBoxApplyEditsWireRequest, RoslynWorktreeEditResult>(j.DevBoxApplyEditsWireRequest, j.RoslynWorktreeEditResult, (h, r, ct) => h.DevBox.ApplyEditsAsync(h.RequireAllowed(r.WorktreeRoot), r.Edits, ct));
    }

    private static FrozenDictionary<string, Func<SandboxRoslynHost, object, CancellationToken, Task<object>>> BuildInProcessHandlers()
    {
        var map = new Dictionary<string, Func<SandboxRoslynHost, object, CancellationToken, Task<object>>>(StringComparer.Ordinal);
        AddWorkspaceInProcessRoutes(map);
        AddGraphAndDevBoxInProcessRoutes(map);
        return map.ToFrozenDictionary(StringComparer.Ordinal);
    }

    private static void AddWorkspaceInProcessRoutes(Dictionary<string, Func<SandboxRoslynHost, object, CancellationToken, Task<object>>> map)
    {
        map[RoslynBridgeOperations.WorkspaceOpen] = Typed<RoslynWorkspaceOpenWireRequest, RoslynWorkspaceStatusWireResponse>((h, r, ct) => h.OpenWorkspaceAsync(r, ct));
        map[RoslynBridgeOperations.WorkspaceReload] = Typed<RoslynEmptyWireRequest, RoslynWorkspaceStatusWireResponse>((h, _, ct) => h.ReloadWorkspaceAsync(ct));
        map[RoslynBridgeOperations.WorkspaceStatus] = Typed<RoslynEmptyWireRequest, RoslynWorkspaceStatusWireResponse>((h, _, _) => Task.FromResult(h.ReadStatus()));
        map[RoslynBridgeOperations.WorkspaceFindSymbols] = Typed<SymbolSearch, SymbolSearchResult>((h, r, ct) => h.Workspace.FindSymbolsAsync(r, ct));
        map[RoslynBridgeOperations.WorkspaceReferences] = Typed<ReferenceSearch, ReferenceSearchResult>((h, r, ct) => h.Workspace.ReferencesAsync(r, ct));
        map[RoslynBridgeOperations.WorkspaceDiagnostics] = Typed<DiagnosticsQuery, DiagnosticsResult>((h, r, ct) => h.Workspace.DiagnosticsAsync(r, ct));
        map[RoslynBridgeOperations.WorkspaceMap] = Typed<MapQuery, SolutionMap>((h, r, ct) => h.Workspace.MapAsync(r, ct));
        map[RoslynBridgeOperations.WorkspaceSkeleton] = Typed<SkeletonQuery, Skeleton>((h, r, ct) => h.Workspace.SkeletonAsync(r, ct));
        map[RoslynBridgeOperations.WorkspaceMember] = Typed<MemberQuery, MemberSource>((h, r, ct) => h.Workspace.MemberAsync(r, ct));
        map[RoslynBridgeOperations.WorkspaceCallers] = Typed<CallersQuery, CallersResult>((h, r, ct) => h.Workspace.CallersAsync(r, ct));
        map[RoslynBridgeOperations.WorkspaceImplementations] = Typed<ImplementationsQuery, SymbolSearchResult>((h, r, ct) => h.Workspace.ImplementationsAsync(r, ct));
        map[RoslynBridgeOperations.WorkspaceDerived] = Typed<DerivedQuery, SymbolSearchResult>((h, r, ct) => h.Workspace.DerivedAsync(r, ct));
        map[RoslynBridgeOperations.WorkspaceCheckEdits] = Typed<RoslynEditSetWireRequest, EditCheck>((h, r, ct) => h.CheckEditsAsync(r, ct));
        map[RoslynBridgeOperations.WorkspaceCommitEdits] = Typed<RoslynEditSetWireRequest, EditCommit>((h, r, ct) => h.CommitEditsAsync(r, ct));
    }

    private static void AddGraphAndDevBoxInProcessRoutes(Dictionary<string, Func<SandboxRoslynHost, object, CancellationToken, Task<object>>> map)
    {
        map[RoslynBridgeOperations.CodeGraphIndex] = Typed<CodeGraphIndexWireRequest, CodeIndexStatus>((h, r, ct) => h.GraphFor(r.AllowedRoots, r.Repositories).IndexRepositoryAsync(r.RepositoryPathOrId, r.Force, ct));
        map[RoslynBridgeOperations.CodeGraphSearch] = Typed<CodeGraphSearchWireRequest, CodeSymbolSearchResult>((h, r, ct) => h.GraphFor(r.AllowedRoots, r.Repositories).SearchSymbolsAsync(r.RepositoryPathOrId, r.Query, r.Limit, ct));
        map[RoslynBridgeOperations.CodeGraphOutline] = Typed<CodeGraphOutlineWireRequest, CodeFileOutline>((h, r, ct) => h.GraphFor(r.AllowedRoots, r.Repositories).FileOutlineAsync(r.RepositoryPathOrId, r.RelativeFilePath, ct));
        map[RoslynBridgeOperations.CodeGraphCallers] = Typed<CodeGraphCallersWireRequest, CodeCallersResult>((h, r, ct) => h.GraphFor(r.AllowedRoots, r.Repositories).FindCallersAsync(r.RepositoryPathOrId, r.SymbolName, r.Limit, ct));
        map[RoslynBridgeOperations.WorktreeInspectSymbols] = Typed<WorktreeInspectSymbolsWireRequest, WorktreeSymbolInfo[]>((h, r, ct) => h.WorktreeInspectAsync(r, ct));
        map[RoslynBridgeOperations.WorktreeAnalyze] = Typed<WorktreeAnalyzeWireRequest, WorktreeDiagnostic[]>((h, r, ct) => h.WorktreeAnalyzeAsync(r, ct));
        map[RoslynBridgeOperations.WorktreeApplyEdits] = Typed<WorktreeApplyEditsWireRequest, WorktreeEditSummary>((h, r, ct) => h.WorktreeApplyAsync(r, ct));
        map[RoslynBridgeOperations.DevBoxState] = Typed<DevBoxRootWireRequest, RoslynSolutionStateSnapshot>((h, r, ct) => h.DevBox.GetStateAsync(h.RequireAllowed(r.WorktreeRoot), ct));
        map[RoslynBridgeOperations.DevBoxSearch] = Typed<DevBoxSearchWireRequest, RoslynSymbolMatch[]>((h, r, ct) => h.DevBox.SearchSymbolsAsync(h.RequireAllowed(r.WorktreeRoot), r.Query, r.Limit, ct));
        map[RoslynBridgeOperations.DevBoxOutline] = Typed<DevBoxOutlineWireRequest, RoslynOutlineNode[]>((h, r, ct) => h.DevBox.OutlineAsync(h.RequireAllowed(r.WorktreeRoot), r.RelativePath, ct));
        map[RoslynBridgeOperations.DevBoxCallers] = Typed<DevBoxCallersWireRequest, RoslynCallerMatch[]>((h, r, ct) => h.DevBox.CallersOfAsync(h.RequireAllowed(r.WorktreeRoot), r.SymbolId, r.Limit, ct));
        map[RoslynBridgeOperations.DevBoxDiagnostics] = Typed<DevBoxDiagnosticsWireRequest, RoslynDiagnosticEntry[]>((h, r, ct) => h.DevBox.DiagnosticsAsync(h.RequireAllowed(r.WorktreeRoot), r.RelativePath, r.ProjectName, r.Limit, ct));
        map[RoslynBridgeOperations.DevBoxApplyEdits] = Typed<DevBoxApplyEditsWireRequest, RoslynWorktreeEditResult>((h, r, ct) => h.DevBox.ApplyEditsAsync(h.RequireAllowed(r.WorktreeRoot), r.Edits, ct));
    }

    private static Func<SandboxRoslynHost, HttpContext, CancellationToken, Task<IResult>> Wrap<TReq, TResp>(
        JsonTypeInfo<TReq> reqInfo,
        JsonTypeInfo<TResp> respInfo,
        Func<SandboxRoslynHost, TReq, CancellationToken, Task<TResp>> exec)
        => async (host, http, ct) =>
        {
            var req = await ReadJsonAsync(http.Request, reqInfo, ct).ConfigureAwait(false);
            var result = await exec(host, req, ct).ConfigureAwait(false);
            return Results.Json(result, respInfo);
        };

    private static Func<SandboxRoslynHost, object, CancellationToken, Task<object>> Typed<TReq, TResp>(
        Func<SandboxRoslynHost, TReq, CancellationToken, Task<TResp>> exec)
        => async (host, raw, ct) => (await exec(host, (TReq)raw, ct).ConfigureAwait(false))!;

    private static async Task<TReq> ReadJsonAsync<TReq>(HttpRequest req, JsonTypeInfo<TReq> info, CancellationToken ct)
    {
        if (req.ContentLength is 0)
        {
            return Activator.CreateInstance<TReq>()!;
        }

        var value = await JsonSerializer.DeserializeAsync(req.Body, info, ct).ConfigureAwait(false);
        return value ?? Activator.CreateInstance<TReq>()!;
    }
}
