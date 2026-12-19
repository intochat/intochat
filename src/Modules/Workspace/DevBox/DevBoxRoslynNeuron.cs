using DigitalBrain;
using DigitalBrain.Contracts;
using DigitalBrain.Neurons;
using IntoChat.OS.Modules.Apps.DevBox;

namespace IntoChat.OS.Modules.Workspace.DevBox;

[Neuron("devbox.roslyn")]
internal sealed class DevBoxRoslynNeuron(DevBoxBackendRouter router) : Neuron, IRoslynSolution
{
    [ReadOnlyCall]
    public async Task<DevBoxRoslynState> State(CancellationToken ct = default)
    {
        var (devBoxKey, worktreeId, info) = await ResolveParentAsync(ct).ConfigureAwait(true);
        var resp = await DispatchOrThrowAsync(
            info.Placement,
            new DevBoxAgentRequest(NewJobId(), Id.Brain.Value, devBoxKey, "roslyn.state", WorktreeId: worktreeId, WorkspaceRoot: info.Placement.WorkspaceRoot),
            ct).ConfigureAwait(true);
        return resp.RoslynState ?? new DevBoxRoslynState(
            devBoxKey,
            worktreeId,
            null,
            false,
            0,
            0,
            0,
            0,
            0,
            0,
            "No state returned.",
            Context.Time.GetUtcNow());
    }

    [ReadOnlyCall]
    public async Task<DevBoxSymbolHit[]> SearchSymbols(string query, int limit = 50, CancellationToken ct = default)
    {
        var (devBoxKey, worktreeId, info) = await ResolveParentAsync(ct).ConfigureAwait(true);
        var resp = await DispatchOrThrowAsync(
            info.Placement,
            new DevBoxAgentRequest(NewJobId(), Id.Brain.Value, devBoxKey, "roslyn.search-symbols", WorktreeId: worktreeId,
                WorkspaceRoot: info.Placement.WorkspaceRoot, SymbolQuery: query, Limit: limit),
            ct).ConfigureAwait(true);
        return resp.Symbols ?? [];
    }

    [ReadOnlyCall]
    public async Task<DevBoxOutlineItem[]> Outline(string relativePath, CancellationToken ct = default)
    {
        var (devBoxKey, worktreeId, info) = await ResolveParentAsync(ct).ConfigureAwait(true);
        var resp = await DispatchOrThrowAsync(
            info.Placement,
            new DevBoxAgentRequest(NewJobId(), Id.Brain.Value, devBoxKey, "roslyn.outline", WorktreeId: worktreeId,
                WorkspaceRoot: info.Placement.WorkspaceRoot, RelativePath: relativePath),
            ct).ConfigureAwait(true);
        return resp.Outline ?? [];
    }

    [ReadOnlyCall]
    public async Task<DevBoxCallerHit[]> CallersOf(string symbolId, int limit = 50, CancellationToken ct = default)
    {
        var (devBoxKey, worktreeId, info) = await ResolveParentAsync(ct).ConfigureAwait(true);
        var resp = await DispatchOrThrowAsync(
            info.Placement,
            new DevBoxAgentRequest(NewJobId(), Id.Brain.Value, devBoxKey, "roslyn.callers", WorktreeId: worktreeId,
                WorkspaceRoot: info.Placement.WorkspaceRoot, SymbolId: symbolId, Limit: limit),
            ct).ConfigureAwait(true);
        return resp.Callers ?? [];
    }

    [ReadOnlyCall]
    public async Task<DevBoxDiagnosticHit[]> Diagnostics(string? relativePath = null, string? projectName = null, int limit = 100, CancellationToken ct = default)
    {
        var (devBoxKey, worktreeId, info) = await ResolveParentAsync(ct).ConfigureAwait(true);
        var resp = await DispatchOrThrowAsync(
            info.Placement,
            new DevBoxAgentRequest(NewJobId(), Id.Brain.Value, devBoxKey, "roslyn.diagnostics", WorktreeId: worktreeId,
                WorkspaceRoot: info.Placement.WorkspaceRoot, RelativePath: relativePath, ProjectName: projectName, Limit: limit),
            ct).ConfigureAwait(true);
        return resp.Diagnostics ?? [];
    }

    public async Task<DevBoxRoslynEditResult> ApplyEdits(DevBoxRoslynEdit[] edits, CancellationToken ct = default)
    {
        RequireSameBrain();
        ArgumentNullException.ThrowIfNull(edits);
        var (devBoxKey, worktreeId, info) = await ResolveParentAsync(ct).ConfigureAwait(true);
        var resp = await router.DispatchAsync(
            Id.Brain,
            info.Placement,
            new DevBoxAgentRequest(NewJobId(), Id.Brain.Value, devBoxKey, "roslyn.apply-edits", WorktreeId: worktreeId,
                WorkspaceRoot: info.Placement.WorkspaceRoot, Edits: edits),
            ct).ConfigureAwait(true);
        var result = resp.EditResult ?? new DevBoxRoslynEditResult(resp.Ok, [], [], string.Empty, resp.Error);
        await Publish(new DevBoxRoslynEditsApplied(devBoxKey, worktreeId, result.Succeeded, result.TouchedFiles, result.Diagnostics.Length, Context.Time.GetUtcNow())).ConfigureAwait(true);
        return result;
    }

    private async Task<(string DevBoxKey, string? WorktreeId, DevBoxInfo Info)> ResolveParentAsync(CancellationToken ct)
    {
        var (devBoxKey, worktreeId) = DevBoxKeyCodec.ParseSubTwinKey(Id.Key);
        var info = await Brain.DevBox(devBoxKey).Status(ct).ConfigureAwait(true);
        await Check("devbox.roslyn", new DevBoxReadyRule(info.Placement, info.Lifecycle)).ConfigureAwait(true);
        return (devBoxKey, worktreeId, info);
    }

    private async Task<DevBoxAgentResponse> DispatchOrThrowAsync(DevBoxPlacement placement, DevBoxAgentRequest req, CancellationToken ct)
    {
        var resp = await router.DispatchAsync(Id.Brain, placement, req, ct).ConfigureAwait(true);
        return resp.Ok ? resp : throw new InvalidOperationException(resp.Error ?? $"DevBox Roslyn operation '{req.Operation}' failed.");
    }

    private static string NewJobId() => "dbxr-" + Guid.NewGuid().ToString("N")[..12];
}
