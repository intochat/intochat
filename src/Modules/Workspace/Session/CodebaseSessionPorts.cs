using IntoChat.OS.Capabilities.Storage.Confinement;
using IntoChat.OS.Confirmation;
using IntoChat.OS.Invocation;
using IntoChat.OS.Modules.AI;
using IntoChat.OS.Modules.Apps.DevBox;
using IntoChat.OS.Modules.Microsoft.Roslyn;
using IntoChat.OS.Modules.Workspace.Entities;
using Microsoft.Extensions.Logging;

namespace IntoChat.OS.Modules.Workspace.Session;

internal static class CodebaseSnapshots
{
    public const string Roslyn = "roslyn:";
    public const string CodeGraph = "codegraph:";

    public static string RoslynOf(DevBoxRoslynState? state)
        => state is null ? "roslyn:none" : $"{Roslyn}{state.SnapshotVersion}@{state.WorktreeId ?? state.DevBoxKey}";

    public static string CodeGraphOf(CodeIndexStatus? status)
        => status is null ? "codegraph:none" : $"{CodeGraph}{status.FileCount}/{status.SymbolCount}@{status.Repository}";
}

internal readonly record struct ConfirmationAnswer(bool Approved, bool Pending)
{
    public static ConfirmationAnswer Denied => new(false, false);
    public static ConfirmationAnswer ApprovedAnswer => new(true, false);
    public static ConfirmationAnswer Awaiting => new(false, true);
}

internal sealed class CodebaseSessionPorts(
    ILogger? logger,
    Func<Type, string, object?>? getter,
    Func<DevBoxRoslynEdit[], string, CancellationToken, Task<DevBoxRoslynEditResult?>>? editApplier,
    Func<ConfirmationPlan, CancellationToken, Task<ConfirmationAnswer>>? confirm,
    Func<string, CancellationToken, Task<bool>>? worktreeFileExists,
    Func<string, CancellationToken, Task<bool>>? worktreeDelete)
{
    public IRoslynSolution? Roslyn => Optional<IRoslynSolution>(DevBoxKeyCodec.SubTwinKey("main"));
    public ICodeGraph? CodeGraph => Optional<ICodeGraph>(ICodeGraph.DefaultKey);
    public IInoWorkbench? Workbench => Optional<IInoWorkbench>(IInoWorkbench.DefaultKey);
    public IOrchestrator? OrchestratorIndex => Optional<IOrchestrator>(IOrchestrator.IndexKey);
    public IOrchestrator? Orchestrator(string id) => Optional<IOrchestrator>(id);
    public ISourceControlEntity? SourceControl => Optional<ISourceControlEntity>(ISourceControlEntity.DefaultKey);

    public T? Optional<T>(string key) where T : class
    {
        try { return getter?.Invoke(typeof(T), key) as T; }
        catch (Exception error) when (error is InvalidOperationException or BindingException)
        {
            logger?.LogDebug(error, "{Contract} ({Key}) is unavailable in this host.", typeof(T).Name, key);
            return null;
        }
    }

    public async Task<DevBoxRoslynState?> RoslynStateAsync(CancellationToken ct)
    {
        if (Roslyn is not { } roslyn) { return null; }
        try { return await roslyn.State(ct).ConfigureAwait(true); }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            logger?.LogDebug(error, "Roslyn state unavailable for the codebase session.");
            return null;
        }
    }

    public async Task<DevBoxSymbolHit[]> RoslynSearchAsync(string query, int limit, CancellationToken ct)
    {
        if (Roslyn is not { } roslyn) { return []; }
        try { return await roslyn.SearchSymbols(query, limit, ct).ConfigureAwait(true); }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            logger?.LogDebug(error, "Roslyn symbol search unavailable for the codebase session.");
            return [];
        }
    }

    public async Task<DevBoxOutlineItem[]> RoslynOutlineAsync(string path, CancellationToken ct)
    {
        if (Roslyn is not { } roslyn) { return []; }
        try { return await roslyn.Outline(path, ct).ConfigureAwait(true); }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            logger?.LogDebug(error, "Roslyn outline unavailable for {Path}.", path);
            return [];
        }
    }

    public async Task<CodeSymbolSearchResult?> CodeGraphSearchAsync(string repository, string query, int limit, CancellationToken ct)
    {
        if (CodeGraph is not { } graph) { return null; }
        try { return await graph.SearchSymbols(repository, query, limit, ct).ConfigureAwait(true); }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            logger?.LogDebug(error, "CodeGraph symbol search unavailable for {Repository}.", repository);
            return null;
        }
    }

    public async Task<CodeFileOutline?> CodeGraphOutlineAsync(string repository, string path, CancellationToken ct)
    {
        if (CodeGraph is not { } graph) { return null; }
        try { return await graph.FileOutline(repository, path, ct).ConfigureAwait(true); }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            logger?.LogDebug(error, "CodeGraph outline unavailable for {Path}.", path);
            return null;
        }
    }

    public async Task<CodeIndexStatus?> CodeGraphIndexAsync(string repository, CancellationToken ct)
    {
        if (CodeGraph is not { } graph) { return null; }
        try { return await graph.IndexRepository(repository, force: false, ct).ConfigureAwait(true); }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            logger?.LogDebug(error, "CodeGraph index unavailable for {Repository}.", repository);
            return null;
        }
    }

    public async Task<Orchestration[]> OrchestrationsAsync(CancellationToken ct)
    {
        if (OrchestratorIndex is not { } index) { return []; }
        try { return await index.Active(includeRecentTerminal: true, ct).ConfigureAwait(true); }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            logger?.LogDebug(error, "IOrchestrator active list unavailable for the codebase session.");
            return [];
        }
    }

    public async Task<Orchestration?> OrchestrationInspectAsync(string orchestrationId, CancellationToken ct)
    {
        if (Orchestrator(orchestrationId) is not { } orch) { return null; }
        try { return await orch.Inspect(orchestrationId, ct).ConfigureAwait(true); }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            logger?.LogDebug(error, "IOrchestrator inspect unavailable for {OrchestrationId}.", orchestrationId);
            return null;
        }
    }

    public async Task<DevBoxRoslynEditResult?> ApplyRoslynEditsAsync(DevBoxRoslynEdit[] edits, string worktreeId, CancellationToken ct)
    {
        if (editApplier is null) { return null; }
        try { return await editApplier(edits, worktreeId, ct).ConfigureAwait(true); }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            logger?.LogDebug(error, "Roslyn edit apply unavailable for worktree {Worktree}.", worktreeId);
            return null;
        }
    }

    public async Task<ConfirmationAnswer> ConfirmAsync(ConfirmationPlan plan, CancellationToken ct)
    {
        if (confirm is null) { return ConfirmationAnswer.Denied; }
        try { return await confirm(plan, ct).ConfigureAwait(true); }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            logger?.LogDebug(error, "Confirmation unavailable for plan {Plan}.", plan.Id);
            return ConfirmationAnswer.Denied;
        }
    }

    public Task<bool> FileExistsAsync(string path, CancellationToken ct) => worktreeFileExists is null ? Task.FromResult(false) : worktreeFileExists(path, ct);
    public Task<bool> DeleteFileAsync(string path, CancellationToken ct) => worktreeDelete is null ? Task.FromResult(false) : worktreeDelete(path, ct);

    public string? ReadWorktreeFile(string worktreePath, string relativePath)
    {
        if (string.IsNullOrWhiteSpace(worktreePath) || string.IsNullOrWhiteSpace(relativePath)) { return null; }
        try
        {
            var full = PathConfinement.ResolveUnder(Path.GetFullPath(worktreePath), relativePath, refuseLinks: true);
            return File.Exists(full) ? File.ReadAllText(full) : null;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or ArgumentException)
        {
            logger?.LogDebug(error, "Reading {Path} under {Worktree} failed.", relativePath, worktreePath);
            return null;
        }
    }
}
