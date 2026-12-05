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
        var (devBoxKey, worktreeId, info) = await ResolveParentAsync(ct);
        var resp = await DispatchOrThrowAsync(
            info.Placement,
            new DevBoxAgentRequest(
                NewJobId(),
                Id.Brain.Value,
                devBoxKey,
                "roslyn.state",
                WorktreeId: worktreeId,
                WorkspaceRoot: info.Placement.WorkspaceRoot),
            ct);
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
        ArgumentException.ThrowIfNullOrWhiteSpace(query);
        var (devBoxKey, worktreeId, info) = await ResolveParentAsync(ct);
        var resp = await DispatchOrThrowAsync(
            info.Placement,
            new DevBoxAgentRequest(
                NewJobId(),
                Id.Brain.Value,
                devBoxKey,
                "roslyn.search",
                WorktreeId: worktreeId,
                WorkspaceRoot: info.Placement.WorkspaceRoot,
                SymbolQuery: query,
                Limit: limit),
            ct);
        return resp.Symbols ?? [];
    }

    [ReadOnlyCall]
    public async Task<DevBoxOutlineItem[]> Outline(string relativePath, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(relativePath);
        var (devBoxKey, worktreeId, info) = await ResolveParentAsync(ct);
        var resp = await DispatchOrThrowAsync(
            info.Placement,
            new DevBoxAgentRequest(
                NewJobId(),
                Id.Brain.Value,
                devBoxKey,
                "roslyn.outline",
                WorktreeId: worktreeId,
                WorkspaceRoot: info.Placement.WorkspaceRoot,
                RelativePath: relativePath),
            ct);
        return resp.Outline ?? [];
    }

    [ReadOnlyCall]
    public async Task<DevBoxCallerHit[]> CallersOf(string symbolId, int limit = 50, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(symbolId);
        var (devBoxKey, worktreeId, info) = await ResolveParentAsync(ct);
        var resp = await DispatchOrThrowAsync(
            info.Placement,
            new DevBoxAgentRequest(
                NewJobId(),
                Id.Brain.Value,
                devBoxKey,
                "roslyn.callers",
                WorktreeId: worktreeId,
                WorkspaceRoot: info.Placement.WorkspaceRoot,
                SymbolId: symbolId,
                Limit: limit),
            ct);
        return resp.Callers ?? [];
    }

    [ReadOnlyCall]
    public async Task<DevBoxDiagnosticHit[]> Diagnostics(string? relativePath = null, string? projectName = null, int limit = 100, CancellationToken ct = default)
    {
        var (devBoxKey, worktreeId, info) = await ResolveParentAsync(ct);
        var resp = await DispatchOrThrowAsync(
            info.Placement,
            new DevBoxAgentRequest(
                NewJobId(),
                Id.Brain.Value,
                devBoxKey,
                "roslyn.diagnostics",
                WorktreeId: worktreeId,
                WorkspaceRoot: info.Placement.WorkspaceRoot,
                RelativePath: relativePath,
                ProjectName: projectName,
                Limit: limit),
            ct);
        return resp.Diagnostics ?? [];
    }

    public async Task<DevBoxRoslynEditResult> ApplyEdits(DevBoxRoslynEdit[] edits, CancellationToken ct = default)
    {
        RequireSameBrain();
        ArgumentNullException.ThrowIfNull(edits);
        var (devBoxKey, worktreeId, info) = await ResolveParentAsync(ct);
        var resp = await router.DispatchAsync(
            Id.Brain,
            info.Placement,
            new DevBoxAgentRequest(
                NewJobId(),
                Id.Brain.Value,
                devBoxKey,
                "roslyn.apply-edits",
                WorktreeId: worktreeId,
                WorkspaceRoot: info.Placement.WorkspaceRoot,
                Edits: edits),
            ct);
        var result = resp.EditResult ?? new DevBoxRoslynEditResult(resp.Ok, [], [], string.Empty, resp.Error);
        await Publish(new DevBoxRoslynEditsApplied(
            devBoxKey,
            worktreeId,
            result.Succeeded,
            result.TouchedFiles,
            result.Diagnostics.Length,
            Context.Time.GetUtcNow()));
        return result;
    }

    private async Task<(string DevBoxKey, string? WorktreeId, DevBoxInfo Info)> ResolveParentAsync(CancellationToken ct)
    {
        var (devBoxKey, worktreeId) = DevBoxKeyCodec.ParseSubTwinKey(Id.Key);
        var info = await Brain.DevBox(devBoxKey).Status(ct);
        await Check("devbox.roslyn", new DevBoxReadyRule(info.Placement, info.Lifecycle));
        return (devBoxKey, worktreeId, info);
    }

    private async Task<DevBoxAgentResponse> DispatchOrThrowAsync(DevBoxPlacement placement, DevBoxAgentRequest req, CancellationToken ct)
    {
        var resp = await router.DispatchAsync(Id.Brain, placement, req, ct);
        return EnsureSuccess(resp, req.Operation);
    }

    private static DevBoxAgentResponse EnsureSuccess(DevBoxAgentResponse resp, string operation)
        => resp.Ok ? resp : throw new InvalidOperationException(resp.Error ?? $"DevBox Roslyn operation '{operation}' failed.");

    private static string NewJobId() => "dbxr-" + Guid.NewGuid().ToString("N")[..12];
}
