using System.Collections.Concurrent;
using System.Security;
using DigitalBrain;
using DigitalBrain.Access;
using DigitalBrain.Contracts;
using DigitalBrain.Neurons;
using DigitalBrain.State;
using IntoChat.OS.Host.Execution;
using IntoChat.OS.Modules.AI.Memory;
using IntoChat.OS.Modules.Apps.DevBox;
using IntoChat.OS.Modules.Flutter.Conversations;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;

namespace IntoChat.OS.Modules.Workspace.DevBox;

[GenerateSerializer, Alias("ino.workbench.cmd-receipt")]
internal sealed record PersistedCommandWorkReceipt(
    [property: Id(0)] string WorkId,
    [property: Id(1)] DevBoxCommandResult Result,
    [property: Id(2)] DateTimeOffset CompletedAt);

[GenerateSerializer, Alias("ino.workbench.state")]
[ExportableState]
internal sealed record InoWorkbenchState
{
    [Id(0)] public InoWorktreeSession[] Worktrees { get; init; } = [];
    [Id(1)] public string? DefaultRepositoryPath { get; init; }
    [Id(2)] public PersistedCommandWorkReceipt[] CommandReceipts { get; init; } = [];
}

[Neuron("ino.workbench")]
internal sealed class InoWorkbenchNeuron(
    ILocalDevBoxExecutor localExecutor,
    IProcessRunner processes,
    EdgeAuthority? edge = null,
    IConfiguration? configuration = null,
    TimeProvider? clock = null,
    ILogger<InoWorkbenchNeuron>? logger = null,
    ICompartmentSlotPool? slotPool = null,
    OrchestratedSlotIdleTracker? idleTracker = null,
    IOrchestratorSlotOperations? slotOps = null,
    SlotProxyAuthBridge? proxyBridge = null,
    IServiceProvider? services = null) : Neuron<InoWorkbenchState>, IInoWorkbench
{
    private readonly TimeProvider _clock = clock ?? TimeProvider.System;
    private readonly ConcurrentDictionary<string, CancellationTokenSource> _runningCommands = new(StringComparer.Ordinal);
    private readonly WorkbenchSlotService _slots = new(slotPool, idleTracker, slotOps, proxyBridge, configuration, clock ?? TimeProvider.System, logger);
    private readonly WorkbenchCommandService _cmd = new(processes, configuration, clock ?? TimeProvider.System, logger);

    public async Task<InoWorktreeSession> PrepareWorktree(string goal, string? repositoryPath = null, string? baseRef = null, CancellationToken ct = default)
    {
        WorkbenchNeuronHelpers.RequireOwnerOrTrustedCaller(RequireSameBrain());
        ArgumentException.ThrowIfNullOrWhiteSpace(goal);
        InoWorktreeSession session;
        if (await _slots.ShouldUseOrchestratedSlotAsync(State.Worktrees, ct).ConfigureAwait(true))
        {
            try { session = await _slots.PrepareSlotWorktreeAsync(Id.Brain, goal, repositoryPath, baseRef, State.DefaultRepositoryPath, ct).ConfigureAwait(true); }
            catch (OrchestratorIpcException ex) when (ex.Code is "ERR_PROJECT_NOT_FOUND" or "ERR_INTERNAL" && ex.Message.Contains("ERR_PROJECT_NOT_FOUND", StringComparison.Ordinal))
            { session = await _cmd.PrepareLocalWorktreeAsync(goal, repositoryPath, baseRef, State.DefaultRepositoryPath, ct).ConfigureAwait(true); }
        }
        else { session = await _cmd.PrepareLocalWorktreeAsync(goal, repositoryPath, baseRef, State.DefaultRepositoryPath, ct).ConfigureAwait(true); }
        var updated = State.Worktrees.Where(w => !string.Equals(w.WorktreeId, session.WorktreeId, StringComparison.OrdinalIgnoreCase)).Append(session).ToArray();
        await Store(State with { Worktrees = updated, DefaultRepositoryPath = State.DefaultRepositoryPath ?? session.RepositoryPath }).ConfigureAwait(true);
        await Publish(new DevBoxGitChanged(Id.Key, "prepare-worktree", session.BranchName, session.BaseSha, session.WorktreeId, _clock.GetUtcNow())).ConfigureAwait(true);
        return session;
    }

    [ReadOnlyCall]
    public Task<InoWorktreeSession[]> ListWorktrees(CancellationToken ct = default)
    { ct.ThrowIfCancellationRequested(); WorkbenchNeuronHelpers.RequireOwnerOrTrustedCaller(RequireSameBrain()); return Task.FromResult(State.Worktrees); }

    public async Task<bool> CleanupWorktree(string worktreeId, CancellationToken ct = default)
    {
        WorkbenchNeuronHelpers.RequireOwnerOrTrustedCaller(RequireSameBrain()); ArgumentException.ThrowIfNullOrWhiteSpace(worktreeId);
        var match = State.Worktrees.FirstOrDefault(w => string.Equals(w.WorktreeId, worktreeId.Trim(), StringComparison.OrdinalIgnoreCase));
        if (match is null) { return false; }
        if (WorkbenchSlotService.IsSlotSession(match)) { await _slots.ReleaseSlotAsync(Id.Brain, match.WorktreeId, ct).ConfigureAwait(true); }
        else { await _cmd.CleanupLocalWorktreeAsync(match, ct).ConfigureAwait(true); }
        await Store(State with { Worktrees = [.. State.Worktrees.Where(w => !string.Equals(w.WorktreeId, match.WorktreeId, StringComparison.OrdinalIgnoreCase))] }).ConfigureAwait(true);
        return true;
    }

    public async Task<InoWorktreeMergeResult> MergeAndCleanupWorktree(string worktreeId, string? targetBranch = null, bool deleteBranch = true, CancellationToken ct = default)
    {
        WorkbenchNeuronHelpers.RequireOwnerOrTrustedCaller(RequireSameBrain()); ArgumentException.ThrowIfNullOrWhiteSpace(worktreeId);
        var session = WorkbenchNeuronHelpers.RequireWorktreeSession(State.Worktrees, worktreeId);
        if (!session.BranchName.StartsWith("ino/", StringComparison.Ordinal)) { throw new SecurityException($"Refusing to merge branch '{session.BranchName}': branch must start with 'ino/'."); }
        if (WorkbenchSlotService.IsSlotSession(session)) { return new InoWorktreeMergeResult(false, targetBranch ?? session.BaseRef, "", false, "Local merge is not supported for remote slot sessions."); }
        var result = await _cmd.MergeAndCleanupLocalAsync(session, targetBranch, deleteBranch, ct).ConfigureAwait(true);
        if (result.WorktreeCleaned)
        {
            await Store(State with { Worktrees = [.. State.Worktrees.Where(w => !string.Equals(w.WorktreeId, session.WorktreeId, StringComparison.OrdinalIgnoreCase))] }).ConfigureAwait(true);
            await Publish(new DevBoxGitChanged(Id.Key, "merge-worktree", result.TargetBranch, result.CommitSha, session.WorktreeId, _clock.GetUtcNow())).ConfigureAwait(true);
        }
        return result;
    }

    public async Task<int> PruneStaleWorktrees(CancellationToken ct = default)
    {
        WorkbenchNeuronHelpers.RequireOwnerOrTrustedCaller(RequireSameBrain());
        var (remaining, pruned) = await _cmd.PruneStaleLocalWorktreesAsync(State.Worktrees, State.DefaultRepositoryPath, ct).ConfigureAwait(true);
        if (pruned > 0) { await Store(State with { Worktrees = remaining }).ConfigureAwait(true); }
        return pruned;
    }

    public async Task<InoWorktreeCommitResult> CommitAndPushWorktree(string worktreeId, string commitMessage, bool pushToRemote = true, CancellationToken ct = default)
    {
        WorkbenchNeuronHelpers.RequireOwnerOrTrustedCaller(RequireSameBrain()); ArgumentException.ThrowIfNullOrWhiteSpace(worktreeId); ArgumentException.ThrowIfNullOrWhiteSpace(commitMessage);
        var session = WorkbenchNeuronHelpers.RequireWorktreeSession(State.Worktrees, worktreeId);
        if (!session.BranchName.StartsWith("ino/", StringComparison.Ordinal)) { throw new SecurityException($"Refusing to commit or push branch '{session.BranchName}': branch must start with 'ino/'."); }
        var result = WorkbenchSlotService.IsSlotSession(session)
            ? await _slots.CommitAndPushSlotAsync(Id.Brain, session, commitMessage, pushToRemote, ct).ConfigureAwait(true)
            : await _cmd.CommitAndPushLocalAsync(session, commitMessage, pushToRemote, ct).ConfigureAwait(true);
        if (result.Succeeded) { await WorkbenchNeuronHelpers.PublishCommitSignalsAsync(Id.Key, Brain, c => Context.ClassOf(c) is not null, Publish, _clock, logger, session, commitMessage, result, ct).ConfigureAwait(true); }
        return result;
    }

    public async Task<InoDelegatedMissionResult> DelegateMission(string goal, string targetExperience = "software-engineering", string conversationId = "main", CancellationToken ct = default)
    {
        WorkbenchNeuronHelpers.RequireOwnerOrTrustedCaller(RequireSameBrain()); ArgumentException.ThrowIfNullOrWhiteSpace(goal);
        var target = WorkbenchTextAndGitHelpers.NormalizeTargetExperience(targetExperience);
        var convId = ConversationId.TryParse(WorkbenchTextAndGitHelpers.NormalizeConversationId(conversationId), out var p) ? p : ConversationId.Parse("main");
        var entryId = new EntryId($"delegated-{Guid.NewGuid():N}"[..22]);
        await WorkbenchNeuronHelpers.TrySeedDefaultBehaviorsAsync(Id.Brain, Brain, c => Context.ClassOf(c) is not null, edge, services, logger, ct).ConfigureAwait(true);
        await Publish(new ExperienceRequestRouted(convId, entryId, target, goal.Trim())).ConfigureAwait(true);
        return new InoDelegatedMissionResult(true, target, convId.Value, entryId.Value, $"Delegated mission to @{target} on conversation '{convId.Value}'.");
    }

    [ReadOnlyCall]
    public Task<string> ReadFile(string relativePath, string? worktreeId = null, int? startLine = null, int? maxLines = null, CancellationToken ct = default)
    { WorkbenchNeuronHelpers.RequireOwnerOrTrustedCaller(RequireSameBrain()); return WorkbenchNeuronHelpers.ReadFileAsync(Id.Brain, State, _slots, _cmd, relativePath, worktreeId, startLine, maxLines, ct); }

    public async Task<string> WriteFile(string relativePath, string content, string worktreeId, CancellationToken ct = default)
    {
        WorkbenchNeuronHelpers.RequireOwnerOrTrustedCaller(RequireSameBrain());
        var msg = await WorkbenchNeuronHelpers.WriteFileAsync(Id.Brain, State, _slots, _cmd, relativePath, content, worktreeId, ct).ConfigureAwait(true);
        await Publish(new DevBoxWorkspaceMutated(Id.Key, "write-file", WorkbenchTextAndGitHelpers.NormalizeRelative(relativePath), worktreeId, null, _clock.GetUtcNow())).ConfigureAwait(true);
        return msg;
    }

    public async Task<string> ReplaceInFile(string relativePath, string targetText, string replacementText, string worktreeId, CancellationToken ct = default)
    {
        WorkbenchNeuronHelpers.RequireOwnerOrTrustedCaller(RequireSameBrain());
        var msg = await WorkbenchNeuronHelpers.ReplaceInFileAsync(Id.Brain, State, _slots, _cmd, relativePath, targetText, replacementText, worktreeId, ct).ConfigureAwait(true);
        await Publish(new DevBoxWorkspaceMutated(Id.Key, "replace-in-file", WorkbenchTextAndGitHelpers.NormalizeRelative(relativePath), worktreeId, null, _clock.GetUtcNow())).ConfigureAwait(true);
        return msg;
    }

    [ReadOnlyCall]
    public async Task<DevBoxDiagnosticHit[]> RoslynDiagnostics(string? relativePath = null, string? projectName = null, string? worktreeId = null, int limit = 60, CancellationToken ct = default)
        => (await ExecuteRoslynAsync("roslyn.diagnostics", worktreeId, false, r => r with { RelativePath = relativePath, ProjectName = projectName, Limit = Math.Clamp(limit, 1, 200) }, "Roslyn diagnostics failed.", ct).ConfigureAwait(true)).Diagnostics ?? [];
    [ReadOnlyCall]
    public async Task<DevBoxSymbolHit[]> RoslynSearchSymbols(string query, string? worktreeId = null, int limit = 40, CancellationToken ct = default)
    { ArgumentException.ThrowIfNullOrWhiteSpace(query); return (await ExecuteRoslynAsync("roslyn.search", worktreeId, false, r => r with { SymbolQuery = query, Limit = Math.Clamp(limit, 1, 100) }, "Roslyn symbol search failed.", ct).ConfigureAwait(true)).Symbols ?? []; }
    [ReadOnlyCall]
    public async Task<DevBoxOutlineItem[]> RoslynOutline(string relativePath, string? worktreeId = null, CancellationToken ct = default)
    { ArgumentException.ThrowIfNullOrWhiteSpace(relativePath); return (await ExecuteRoslynAsync("roslyn.outline", worktreeId, false, r => r with { RelativePath = relativePath }, "Roslyn outline failed.", ct).ConfigureAwait(true)).Outline ?? []; }
    [ReadOnlyCall]
    public async Task<DevBoxCallerHit[]> RoslynCallers(string symbolId, string? worktreeId = null, int limit = 40, CancellationToken ct = default)
    { ArgumentException.ThrowIfNullOrWhiteSpace(symbolId); return (await ExecuteRoslynAsync("roslyn.callers", worktreeId, false, r => r with { SymbolId = symbolId, Limit = Math.Clamp(limit, 1, 100) }, "Roslyn callers query failed.", ct).ConfigureAwait(true)).Callers ?? []; }

    public async Task<DevBoxRoslynEditResult> RoslynApplyEdits(DevBoxRoslynEdit[] edits, string worktreeId, CancellationToken ct = default)
    {
        WorkbenchNeuronHelpers.RequireOwnerOrTrustedCaller(RequireSameBrain()); ArgumentNullException.ThrowIfNull(edits);
        var resp = await localExecutor.ExecuteAsync(new DevBoxAgentRequest(WorkbenchNeuronHelpers.NewJobId(), Id.Brain.Value, "ino-wb", "roslyn.apply-edits", WorkspaceRoot: _cmd.ResolveTargetDirectory(State.Worktrees, State.DefaultRepositoryPath, worktreeId, true), Edits: edits), ct).ConfigureAwait(true);
        var editRes = resp.EditResult ?? new DevBoxRoslynEditResult(resp.Ok, [], [], string.Empty, resp.Error);
        if (editRes.Succeeded) { foreach (var mod in editRes.TouchedFiles) { await Publish(new DevBoxWorkspaceMutated(Id.Key, "roslyn-apply-edits", mod, worktreeId, 0, _clock.GetUtcNow())).ConfigureAwait(true); } }
        return editRes;
    }

    [ReadOnlyCall]
    public async Task<InoDartOutlineItem[]> DartOutline(string relativePath, string? worktreeId = null, CancellationToken ct = default)
        => WorkbenchTextAndGitHelpers.ParseDartOutline(await ReadFile(relativePath, worktreeId, ct: ct).ConfigureAwait(true));

    [ReadOnlyCall]
    public Task<InoDartDiagnostic[]> DartAnalyze(string subDirectory = "ui", string? worktreeId = null, CancellationToken ct = default)
    { WorkbenchNeuronHelpers.RequireOwnerOrTrustedCaller(RequireSameBrain()); return _cmd.DartAnalyzeAsync(_cmd.ResolveTargetDirectory(State.Worktrees, State.DefaultRepositoryPath, worktreeId, false), subDirectory, ct); }

    public Task<DevBoxCommandResult> RunCommand(string executable, string[] args, string? workingSubdir = null, string? worktreeId = null, int timeoutSeconds = 300, CancellationToken ct = default)
    {
        WorkbenchNeuronHelpers.RequireOwnerOrTrustedCaller(RequireSameBrain());
        return WorkbenchNeuronHelpers.RunCommandAsync(Id.Brain, Id.Key, Brain, c => Context.ClassOf(c) is not null, State, localExecutor, _slots, _cmd, Publish, _clock, logger, executable, args, workingSubdir, worktreeId, timeoutSeconds, ct);
    }

    public async Task<WorkSnapshot> StartCommandWork(string executable, string[] args, string? workingSubdir = null, string? worktreeId = null, int timeoutSeconds = 900, CancellationToken ct = default)
    {
        WorkbenchNeuronHelpers.RequireOwnerOrTrustedCaller(RequireSameBrain()); ArgumentException.ThrowIfNullOrWhiteSpace(executable); ArgumentNullException.ThrowIfNull(args);
        if (Context.ClassOf("ai.work") is null) { throw new InvalidOperationException("ai.work is not registered in this brain."); }
        var workProxy = Brain.Get<IWork>(IWork.DefaultKey);
        var selfProxy = Brain.Get<IInoWorkbench>(Id.Key);
        var snap = await workProxy.Begin("ino.workbench", $"async-cmd:{Guid.NewGuid():N}", WorkbenchTextAndGitHelpers.FormatCommandTitle(executable, args), 1, "system/ino-workbench", ct).ConfigureAwait(true);
        _ = WorkbenchBackgroundRunner.Launch(localExecutor, edge, Context.Caller, workProxy, selfProxy, _runningCommands, logger, snap.WorkId, Id.Brain.Value, _cmd.ResolveTargetDirectory(State.Worktrees, State.DefaultRepositoryPath, worktreeId, false), executable, args, workingSubdir, Math.Clamp(timeoutSeconds, 5, 900));
        return snap;
    }

    [ReadOnlyCall, Interleaves]
    public Task<DevBoxCommandResult?> ReadCommandWorkResult(string workId, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        WorkbenchNeuronHelpers.RequireOwnerOrTrustedCaller(RequireSameBrain());
        if (string.IsNullOrWhiteSpace(workId)) { return Task.FromResult<DevBoxCommandResult?>(null); }
        var hit = Array.Find(State.CommandReceipts, r => string.Equals(r.WorkId, workId.Trim(), StringComparison.Ordinal));
        return Task.FromResult(hit?.Result);
    }

    public async Task<bool> CancelCommandWork(string workId, CancellationToken ct = default)
    {
        WorkbenchNeuronHelpers.RequireOwnerOrTrustedCaller(RequireSameBrain());
        if (string.IsNullOrWhiteSpace(workId)) { return false; }
        var clean = workId.Trim();
        var cancelledLocal = _runningCommands.TryRemove(clean, out var cts);
        if (cts is not null) { await cts.CancelAsync(); cts.Dispose(); }
        if (Context.ClassOf("ai.work") is not null) { _ = await Brain.Get<IWork>(IWork.DefaultKey).Cancel(clean, "Cancelled by caller.", ct); }
        return cancelledLocal;
    }

    [Interleaves]
    public async Task RecordCommandWorkResult(string workId, DevBoxCommandResult result, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        WorkbenchNeuronHelpers.RequireOwnerOrTrustedCaller(RequireSameBrain());
        if (string.IsNullOrWhiteSpace(workId) || result is null) { return; }
        var updated = State.CommandReceipts
            .Where(r => !string.Equals(r.WorkId, workId.Trim(), StringComparison.Ordinal))
            .TakeLast(63)
            .Append(new PersistedCommandWorkReceipt(workId.Trim(), result, _clock.GetUtcNow()))
            .ToArray();
        await Store(State with { CommandReceipts = updated });
    }

    private async Task<DevBoxAgentResponse> ExecuteRoslynAsync(string op, string? worktreeId, bool mutating, Func<DevBoxAgentRequest, DevBoxAgentRequest> map, string err, CancellationToken ct)
    {
        WorkbenchNeuronHelpers.RequireOwnerOrTrustedCaller(RequireSameBrain());
        var resp = await localExecutor.ExecuteAsync(map(new DevBoxAgentRequest(WorkbenchNeuronHelpers.NewJobId(), Id.Brain.Value, "ino-wb", op, WorkspaceRoot: _cmd.ResolveTargetDirectory(State.Worktrees, State.DefaultRepositoryPath, worktreeId, mutating))), ct).ConfigureAwait(true);
        return resp.Ok ? resp : throw new InvalidOperationException(resp.Error ?? err);
    }
}
