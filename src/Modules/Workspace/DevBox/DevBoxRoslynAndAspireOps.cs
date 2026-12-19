using IntoChat.OS.Modules.Apps.DevBox;
using IntoChat.OS.Modules.Microsoft.Roslyn;

namespace IntoChat.OS.Modules.Workspace.DevBox;

internal sealed class DevBoxRoslynAndAspireOps(
    Func<IDevBoxRoslynEngine> getRoslynEngine,
    DevBoxAspireHooks aspire,
    TimeProvider clock)
{
    public async Task<DevBoxAgentResponse> RoslynStateAsync(string devBoxKey, string? worktreeId, string targetRoot, CancellationToken ct)
    {
        var snap = await getRoslynEngine().GetStateAsync(targetRoot, ct).ConfigureAwait(false);
        return new DevBoxAgentResponse(Ok: true, RoslynState: new DevBoxRoslynState(
            devBoxKey, worktreeId, snap.SolutionOrProjectPath, snap.Ready, snap.ProjectCount, snap.DocumentCount,
            snap.LoadedReferencesCount, snap.ErrorCount, snap.WarningCount, 1, snap.Detail, clock.GetUtcNow()));
    }

    public async Task<DevBoxAgentResponse> RoslynSearchAsync(string targetRoot, string query, int limit, CancellationToken ct)
    {
        var hits = await getRoslynEngine().SearchSymbolsAsync(targetRoot, query, limit, ct).ConfigureAwait(false);
        return new DevBoxAgentResponse(Ok: true, Symbols: [.. hits.Select(static h => new DevBoxSymbolHit(h.SymbolId, h.Kind, h.Name, h.DisplayName, h.ProjectName, h.RelativePath, h.Line))]);
    }

    public async Task<DevBoxAgentResponse> RoslynOutlineAsync(string targetRoot, string relativePath, CancellationToken ct)
    {
        var outline = await getRoslynEngine().OutlineAsync(targetRoot, relativePath, ct).ConfigureAwait(false);
        return new DevBoxAgentResponse(Ok: true, Outline: [.. outline.Select(static o => new DevBoxOutlineItem(o.SymbolId, o.Kind, o.Signature, o.Line, o.Depth))]);
    }

    public async Task<DevBoxAgentResponse> RoslynCallersAsync(string targetRoot, string symbolId, int limit, CancellationToken ct)
    {
        var callers = await getRoslynEngine().CallersOfAsync(targetRoot, symbolId, limit, ct).ConfigureAwait(false);
        return new DevBoxAgentResponse(Ok: true, Callers: [.. callers.Select(static c => new DevBoxCallerHit(c.CallerSymbolId, c.CallerDisplayName, c.RelativePath, c.Line, c.ProjectName))]);
    }

    public async Task<DevBoxAgentResponse> RoslynDiagnosticsAsync(
        string targetRoot, string? relativePath, string? projectName, int limit, CancellationToken ct)
    {
        var diags = await getRoslynEngine().DiagnosticsAsync(targetRoot, relativePath, projectName, limit, ct).ConfigureAwait(false);
        return new DevBoxAgentResponse(Ok: true, Diagnostics: [.. diags.Select(static d => new DevBoxDiagnosticHit(d.Id, d.Severity, d.Message, d.RelativePath, d.Line, d.Column, d.IsSemantic))]);
    }

    public async Task<DevBoxAgentResponse> RoslynApplyEditsAsync(string targetRoot, DevBoxRoslynEdit[] edits, CancellationToken ct)
    {
        var mapped = edits.Select(static e => new RoslynWorktreeEdit(
            (RoslynWorktreeEditKind)e.Kind, e.RelativePath, e.TypeName, e.MemberName, e.NamespaceName, e.Source, e.TypeKind, e.BaseTypes, e.StartLine, e.EndLine)).ToArray();
        var result = await getRoslynEngine().ApplyEditsAsync(targetRoot, mapped, ct).ConfigureAwait(false);
        return new DevBoxAgentResponse(Ok: result.Succeeded, Error: result.Succeeded ? null : result.Detail,
            EditResult: new DevBoxRoslynEditResult(result.Succeeded, result.TouchedFiles,
                [.. result.Diagnostics.Select(static d => new DevBoxDiagnosticHit(d.Id, d.Severity, d.Message, d.RelativePath, d.Line, d.Column, d.IsSemantic))],
                result.Diff, result.Detail));
    }

    public async Task<DevBoxAgentResponse> AspireStartAsync(DevBoxAgentRequest request, string targetRoot, CancellationToken ct)
        => new(Ok: true, AspireStatus: await aspire.StartAsync(SessionKey(request), targetRoot, request.AppHostPath, request.ExtraArgs, ct).ConfigureAwait(false));

    public async Task<DevBoxAgentResponse> AspireStopAsync(DevBoxAgentRequest request)
        => new(Ok: true, AspireStatus: await aspire.StopAsync(SessionKey(request)).ConfigureAwait(false));

    public DevBoxAgentResponse AspireResources(DevBoxAgentRequest request)
        => new(Ok: true, AspireResources: aspire.GetResources(SessionKey(request)));

    public DevBoxAgentResponse AspireTraces(DevBoxAgentRequest request)
        => new(Ok: true, AspireSpans: aspire.GetTraces(SessionKey(request), request.Limit, request.ErrorsOnly));

    public DevBoxAgentResponse AspireLogs(DevBoxAgentRequest request)
        => new(Ok: true, AspireLogs: aspire.GetLogs(SessionKey(request), request.ResourceName, request.Limit));

    private static string SessionKey(DevBoxAgentRequest request)
        => DevBoxKeyCodec.SubTwinKey(request.DevBoxKey, request.WorktreeId);
}
