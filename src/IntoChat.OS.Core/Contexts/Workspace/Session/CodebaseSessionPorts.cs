using DigitalBrain.Capabilities.Storage.Confinement;
using DigitalBrain.Confirmation;
using IntoChat.OS.Modules.AI.Memory;
using IntoChat.OS.Modules.Apps.DevBox;
using IntoChat.OS.Modules.Apps.Session;
using IntoChat.OS.Modules.Microsoft.Roslyn;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace IntoChat.OS.Modules.Workspace.Session;

/// <summary>Snapshot references recorded for the Roslyn and CodeGraph indexes the session read.</summary>
internal static class CodebaseSnapshots
{
    public const string Roslyn = "roslyn:";
    public const string CodeGraph = "codegraph:";

    public static string RoslynOf(DevBoxRoslynState? state)
        => state is null ? "roslyn:none" : $"{Roslyn}{state.SnapshotVersion}@{state.WorktreeId ?? state.DevBoxKey}";

    public static string CodeGraphOf(CodeIndexStatus? status)
        => status is null ? "codegraph:none" : $"{CodeGraph}{status.FileCount}/{status.SymbolCount}@{status.Repository}";
}

/// <summary>A person's answer to a confirmation plan, or Pending when the plan was raised and waits for the person.</summary>
internal readonly record struct ConfirmationAnswer(bool Approved, bool Pending)
{
    public static ConfirmationAnswer Denied => new(false, false);
    public static ConfirmationAnswer ApprovedAnswer => new(true, false);
    public static ConfirmationAnswer Awaiting => new(false, true);
}

/// <summary>A persisted codebase session read back from storage, tolerant of earlier field layouts (dual-read).</summary>
internal static class CodebaseSessionMigration
{
    public static CodebaseSessionInfo Normalize(CodebaseSessionInfo? state)
    {
        if (state is null)
        {
            return Empty;
        }

        return state with
        {
            Selection = state.Selection ?? CodebaseSelection.None,
            ExpandedPaths = state.ExpandedPaths ?? [],
            TreeNodes = state.TreeNodes ?? [],
            Tasks = state.Tasks ?? [],
            // Earlier records carried no pending trash; read them as none.
            PendingTrash = state.PendingTrash ?? [],
        };
    }

    public static CodebaseSessionInfo Empty { get; } = new(
        null, null, null, CodebaseSelection.None, [], [], null, null, [], 0, null);
}

/// <summary>
/// Bridges the session aggregate to its collaborators: Roslyn, CodeGraph, the work store, ino.workbench and confirmations.
/// Every lookup is optional so a minimal TestOS host with only some neurons registered still renders and reads.
/// </summary>
internal sealed partial class CodebaseSessionPorts(
    ILogger logger,
    Func<Type, string, object?>? getter,
    Func<DevBoxRoslynEdit[], string, CancellationToken, Task<DevBoxRoslynEditResult?>>? editApplier,
    Func<ConfirmationPlan, CancellationToken, Task<ConfirmationAnswer>>? confirm,
    Func<string, CancellationToken, Task<bool>>? worktreeFileExists,
    Func<string, CancellationToken, Task<bool>>? worktreeDelete)
{
    private readonly ILogger _logger = logger ?? NullLogger.Instance;

    public IRoslynSolution? Roslyn => Optional<IRoslynSolution>(DevBoxKeyCodec.SubTwinKey("main"));
    public ICodeGraph? CodeGraph => Optional<ICodeGraph>(ICodeGraph.DefaultKey);
    public IInoWorkbench? Workbench => Optional<IInoWorkbench>(IInoWorkbench.DefaultKey);
    public IWork? Work => Optional<IWork>(IWork.DefaultKey);
    public IntoChat.OS.Modules.Workspace.Entities.ISourceControlEntity? SourceControl
        => Optional<IntoChat.OS.Modules.Workspace.Entities.ISourceControlEntity>(IntoChat.OS.Modules.Workspace.Entities.ISourceControlEntity.DefaultKey);

    public T? Optional<T>(string key) where T : class
    {
        try
        {
            return getter?.Invoke(typeof(T), key) as T;
        }
        catch (Exception error) when (error is InvalidOperationException or DigitalBrain.Invocation.BindingException)
        {
            _logger.LogDebug(error, "{Contract} ({Key}) is unavailable in this host.", typeof(T).Name, key);
            return null;
        }
    }

    public async Task<DevBoxRoslynState?> RoslynStateAsync(CancellationToken ct)
    {
        if (Roslyn is not { } roslyn) { return null; }
        try { return await roslyn.State(ct).ConfigureAwait(true); }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            _logger.LogDebug(error, "Roslyn state unavailable for the codebase session.");
            return null;
        }
    }

    public async Task<DevBoxSymbolHit[]> RoslynSearchAsync(string query, int limit, CancellationToken ct)
    {
        if (Roslyn is not { } roslyn) { return []; }
        try { return await roslyn.SearchSymbols(query, limit, ct).ConfigureAwait(true); }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            _logger.LogDebug(error, "Roslyn symbol search unavailable for the codebase session.");
            return [];
        }
    }

    public async Task<DevBoxOutlineItem[]> RoslynOutlineAsync(string path, CancellationToken ct)
    {
        if (Roslyn is not { } roslyn) { return []; }
        try { return await roslyn.Outline(path, ct).ConfigureAwait(true); }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            _logger.LogDebug(error, "Roslyn outline unavailable for {Path}.", path);
            return [];
        }
    }

    public async Task<CodeSymbolSearchResult?> CodeGraphSearchAsync(string repository, string query, int limit, CancellationToken ct)
    {
        if (CodeGraph is not { } graph) { return null; }
        try { return await graph.SearchSymbols(repository, query, limit, ct).ConfigureAwait(true); }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            _logger.LogDebug(error, "CodeGraph symbol search unavailable for {Repository}.", repository);
            return null;
        }
    }

    public async Task<CodeFileOutline?> CodeGraphOutlineAsync(string repository, string path, CancellationToken ct)
    {
        if (CodeGraph is not { } graph) { return null; }
        try { return await graph.FileOutline(repository, path, ct).ConfigureAwait(true); }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            _logger.LogDebug(error, "CodeGraph outline unavailable for {Path}.", path);
            return null;
        }
    }

    public async Task<CodeIndexStatus?> CodeGraphIndexAsync(string repository, CancellationToken ct)
    {
        if (CodeGraph is not { } graph) { return null; }
        try { return await graph.IndexRepository(repository, force: false, ct).ConfigureAwait(true); }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            _logger.LogDebug(error, "CodeGraph index unavailable for {Repository}.", repository);
            return null;
        }
    }

    public async Task<WorkSnapshot[]> WorkListAsync(CancellationToken ct)
    {
        if (Work is not { } work) { return []; }
        try { return await work.List(ct).ConfigureAwait(true); }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            _logger.LogDebug(error, "IWork list unavailable for the codebase session.");
            return [];
        }
    }

    public async Task<WorkSnapshot?> WorkInspectAsync(string workId, CancellationToken ct)
    {
        if (Work is not { } work) { return null; }
        try { return await work.Inspect(workId, ct).ConfigureAwait(true); }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            _logger.LogDebug(error, "IWork inspect unavailable for {WorkId}.", workId);
            return null;
        }
    }

    public async Task<DevBoxRoslynEditResult?> ApplyRoslynEditsAsync(DevBoxRoslynEdit[] edits, string worktreeId, CancellationToken ct)
    {
        if (editApplier is null) { return null; }
        try { return await editApplier(edits, worktreeId, ct).ConfigureAwait(true); }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            _logger.LogDebug(error, "Roslyn edit apply unavailable for worktree {Worktree}.", worktreeId);
            return null;
        }
    }

    public async Task<ConfirmationAnswer> ConfirmAsync(ConfirmationPlan plan, CancellationToken ct)
    {
        if (confirm is null) { return ConfirmationAnswer.Denied; }
        try { return await confirm(plan, ct).ConfigureAwait(true); }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            _logger.LogDebug(error, "Confirmation unavailable for plan {Plan}.", plan.Id);
            return ConfirmationAnswer.Denied;
        }
    }

    public Task<bool> FileExistsAsync(string path, CancellationToken ct)
        => worktreeFileExists is null ? Task.FromResult(false) : worktreeFileExists(path, ct);

    public Task<bool> DeleteFileAsync(string path, CancellationToken ct)
        => worktreeDelete is null ? Task.FromResult(false) : worktreeDelete(path, ct);

    public string? ReadWorktreeFile(string worktreePath, string relativePath)
    {
        if (string.IsNullOrWhiteSpace(worktreePath) || string.IsNullOrWhiteSpace(relativePath))
        {
            return null;
        }

        try
        {
            var full = PathConfinement.ResolveUnder(Path.GetFullPath(worktreePath), relativePath, refuseLinks: true);
            return File.Exists(full) ? File.ReadAllText(full) : null;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or ArgumentException)
        {
            _logger.LogDebug(error, "Reading {Path} under {Worktree} for the codebase session failed.", relativePath, worktreePath);
            return null;
        }
    }
}
