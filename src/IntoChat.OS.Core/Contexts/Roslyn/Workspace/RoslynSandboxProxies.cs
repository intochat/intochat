using IntoChat.OS.Sandbox.Wire;

namespace IntoChat.OS.Modules.Microsoft.Roslyn;

internal sealed class SandboxBridgeWorktreeRoslyn(IRoslynSandboxBridge bridge) : IWorktreeRoslyn
{
    public async Task<IReadOnlyList<WorktreeSymbolInfo>> InspectSymbolsAsync(
        string worktreeRoot,
        string? relativeFilter = null,
        CancellationToken ct = default)
        => await bridge.CallRoslynAsync(
            RoslynBridgeOperations.WorktreeInspectSymbols,
            new WorktreeInspectSymbolsWireRequest(worktreeRoot, relativeFilter),
            RoslynWireJsonContext.Default.WorktreeInspectSymbolsWireRequest,
            RoslynWireJsonContext.Default.WorktreeSymbolInfoArray,
            ct).ConfigureAwait(false);

    public async Task<IReadOnlyList<WorktreeDiagnostic>> AnalyzeAsync(
        string worktreeRoot,
        IReadOnlyList<string>? relativePaths = null,
        CancellationToken ct = default)
        => await bridge.CallRoslynAsync(
            RoslynBridgeOperations.WorktreeAnalyze,
            new WorktreeAnalyzeWireRequest(worktreeRoot, relativePaths?.ToArray()),
            RoslynWireJsonContext.Default.WorktreeAnalyzeWireRequest,
            RoslynWireJsonContext.Default.WorktreeDiagnosticArray,
            ct).ConfigureAwait(false);

    public Task<WorktreeEditSummary> ApplyEditsAsync(
        string worktreeRoot,
        IReadOnlyList<WorktreeCSharpEdit> edits,
        CancellationToken ct = default)
        => bridge.CallRoslynAsync(
            RoslynBridgeOperations.WorktreeApplyEdits,
            new WorktreeApplyEditsWireRequest(worktreeRoot, edits?.ToArray() ?? []),
            RoslynWireJsonContext.Default.WorktreeApplyEditsWireRequest,
            RoslynWireJsonContext.Default.WorktreeEditSummary,
            ct);
}

internal sealed class SandboxBridgeDevBoxRoslyn(IRoslynSandboxBridge bridge) : IDevBoxRoslynEngine
{
    public Task<RoslynSolutionStateSnapshot> GetStateAsync(string worktreeRoot, CancellationToken ct = default)
        => bridge.CallRoslynAsync(
            RoslynBridgeOperations.DevBoxState,
            new DevBoxRootWireRequest(worktreeRoot),
            RoslynWireJsonContext.Default.DevBoxRootWireRequest,
            RoslynWireJsonContext.Default.RoslynSolutionStateSnapshot,
            ct);

    public Task<RoslynSymbolMatch[]> SearchSymbolsAsync(string worktreeRoot, string query, int limit = 50, CancellationToken ct = default)
        => bridge.CallRoslynAsync(
            RoslynBridgeOperations.DevBoxSearch,
            new DevBoxSearchWireRequest(worktreeRoot, query, limit),
            RoslynWireJsonContext.Default.DevBoxSearchWireRequest,
            RoslynWireJsonContext.Default.RoslynSymbolMatchArray,
            ct);

    public Task<RoslynOutlineNode[]> OutlineAsync(string worktreeRoot, string relativePath, CancellationToken ct = default)
        => bridge.CallRoslynAsync(
            RoslynBridgeOperations.DevBoxOutline,
            new DevBoxOutlineWireRequest(worktreeRoot, relativePath),
            RoslynWireJsonContext.Default.DevBoxOutlineWireRequest,
            RoslynWireJsonContext.Default.RoslynOutlineNodeArray,
            ct);

    public Task<RoslynCallerMatch[]> CallersOfAsync(string worktreeRoot, string symbolId, int limit = 50, CancellationToken ct = default)
        => bridge.CallRoslynAsync(
            RoslynBridgeOperations.DevBoxCallers,
            new DevBoxCallersWireRequest(worktreeRoot, symbolId, limit),
            RoslynWireJsonContext.Default.DevBoxCallersWireRequest,
            RoslynWireJsonContext.Default.RoslynCallerMatchArray,
            ct);

    public Task<RoslynDiagnosticEntry[]> DiagnosticsAsync(
        string worktreeRoot,
        string? relativePath = null,
        string? projectName = null,
        int limit = 100,
        CancellationToken ct = default)
        => bridge.CallRoslynAsync(
            RoslynBridgeOperations.DevBoxDiagnostics,
            new DevBoxDiagnosticsWireRequest(worktreeRoot, relativePath, projectName, limit),
            RoslynWireJsonContext.Default.DevBoxDiagnosticsWireRequest,
            RoslynWireJsonContext.Default.RoslynDiagnosticEntryArray,
            ct);

    public Task<RoslynWorktreeEditResult> ApplyEditsAsync(
        string worktreeRoot,
        IReadOnlyList<RoslynWorktreeEdit> edits,
        CancellationToken ct = default)
        => bridge.CallRoslynAsync(
            RoslynBridgeOperations.DevBoxApplyEdits,
            new DevBoxApplyEditsWireRequest(worktreeRoot, edits?.ToArray() ?? []),
            RoslynWireJsonContext.Default.DevBoxApplyEditsWireRequest,
            RoslynWireJsonContext.Default.RoslynWorktreeEditResult,
            ct);
}

internal sealed class UnconfiguredRoslynSandboxBridge : IRoslynSandboxBridge
{
    public static UnconfiguredRoslynSandboxBridge Instance { get; } = new();

    public Task<TResponse> CallRoslynAsync<TRequest, TResponse>(
        string operation,
        TRequest request,
        System.Text.Json.Serialization.Metadata.JsonTypeInfo<TRequest> requestTypeInfo,
        System.Text.Json.Serialization.Metadata.JsonTypeInfo<TResponse> responseTypeInfo,
        CancellationToken ct = default)
    {
        if (operation == RoslynBridgeOperations.WorkspaceStatus
            && typeof(TResponse) == typeof(RoslynWorkspaceStatusWireResponse))
        {
            var notOpened = new RoslynWorkspaceStatusWireResponse(WorkspacePhase.NotOpened, null, 0, 0, null);
            return Task.FromResult((TResponse)(object)notOpened);
        }

        throw new InvalidOperationException(
            $"IRoslynSandboxBridge is not configured for Roslyn operation '{operation}'. Register SandboxRoslynHost or HttpSandboxRuntimeBridge.");
    }

    public Task<CompileScriptWireResponse> CompileBehaviorAsync(
        CompileScriptWireRequest request,
        CancellationToken ct = default)
        => throw new InvalidOperationException(
            "IRoslynSandboxBridge is not configured for behavior compilation. Register SandboxRoslynHost or HttpSandboxRuntimeBridge.");
}
