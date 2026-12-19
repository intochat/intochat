using System.Security;
using System.Text;
using DigitalBrain;
using DigitalBrain.Access;
using DigitalBrain.Caching;
using DigitalBrain.Capabilities.Storage.Confinement;
using DigitalBrain.Contracts;
using DigitalBrain.Neurons;
using DigitalBrain.State;
using IntoChat.OS.Host.Execution;
using IntoChat.OS.Modules.AI.Memory;
using IntoChat.OS.Modules.Apps.DevBox;
using IntoChat.OS.Modules.Apps.Scripts;
using IntoChat.OS.Modules.Behaviors;
using IntoChat.OS.Modules.Flutter.Conversations;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace IntoChat.OS.Modules.Workspace.DevBox;

[GenerateSerializer, Alias("ino.workbench.state")]
[ExportableState]
internal sealed record InoWorkbenchState
{
    [Id(0)] public InoWorktreeSession[] Worktrees { get; init; } = [];
    [Id(1)] public string? DefaultRepositoryPath { get; init; }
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
    private readonly BoundedCache<string, DevBoxCommandResult> _commandWorkResults = new(64);
    private readonly WorkbenchSlotService _slots = new(slotPool, idleTracker, slotOps, proxyBridge, configuration, clock ?? TimeProvider.System, logger);
    private readonly WorkbenchCommandService _cmd = new(processes, configuration, clock ?? TimeProvider.System, logger);

    public async Task<InoWorktreeSession> PrepareWorktree(string goal, string? repositoryPath = null, string? baseRef = null, CancellationToken ct = default)
    {
        RequireOwnerOrTrustedCaller();
        ArgumentException.ThrowIfNullOrWhiteSpace(goal);
        var session = await _slots.ShouldUseOrchestratedSlotAsync(State.Worktrees, ct).ConfigureAwait(true)
            ? await _slots.PrepareSlotWorktreeAsync(Id.Brain, goal, repositoryPath, baseRef, State.DefaultRepositoryPath, ct).ConfigureAwait(true)
            : await _cmd.PrepareLocalWorktreeAsync(goal, repositoryPath, baseRef, State.DefaultRepositoryPath, ct).ConfigureAwait(true);
        var updated = State.Worktrees.Where(w => !string.Equals(w.WorktreeId, session.WorktreeId, StringComparison.OrdinalIgnoreCase)).Append(session).ToArray();
        await Store(State with { Worktrees = updated, DefaultRepositoryPath = State.DefaultRepositoryPath ?? session.RepositoryPath }).ConfigureAwait(true);
        await Publish(new DevBoxGitChanged(Id.Key, "prepare-worktree", session.BranchName, session.BaseSha, session.WorktreeId, _clock.GetUtcNow())).ConfigureAwait(true);
        return session;
    }

    [ReadOnlyCall]
    public Task<InoWorktreeSession[]> ListWorktrees(CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        RequireOwnerOrTrustedCaller();
        return Task.FromResult(State.Worktrees);
    }

    public async Task<bool> CleanupWorktree(string worktreeId, CancellationToken ct = default)
    {
        RequireOwnerOrTrustedCaller();
        ArgumentException.ThrowIfNullOrWhiteSpace(worktreeId);
        var match = State.Worktrees.FirstOrDefault(w => string.Equals(w.WorktreeId, worktreeId.Trim(), StringComparison.OrdinalIgnoreCase));
        if (match is null) { return false; }
        if (WorkbenchSlotService.IsSlotSession(match)) { await _slots.ReleaseSlotAsync(Id.Brain, match.WorktreeId, ct).ConfigureAwait(true); }
        else { await _cmd.CleanupLocalWorktreeAsync(match, ct).ConfigureAwait(true); }
        await Store(State with { Worktrees = [.. State.Worktrees.Where(w => !string.Equals(w.WorktreeId, match.WorktreeId, StringComparison.OrdinalIgnoreCase))] }).ConfigureAwait(true);
        return true;
    }

    public async Task<InoWorktreeCommitResult> CommitAndPushWorktree(string worktreeId, string commitMessage, bool pushToRemote = true, CancellationToken ct = default)
    {
        RequireOwnerOrTrustedCaller();
        ArgumentException.ThrowIfNullOrWhiteSpace(worktreeId);
        ArgumentException.ThrowIfNullOrWhiteSpace(commitMessage);
        var session = RequireWorktreeSession(worktreeId);
        if (!session.BranchName.StartsWith("ino/", StringComparison.Ordinal)) { throw new SecurityException($"Refusing to commit or push branch '{session.BranchName}': branch must start with 'ino/'."); }
        var result = WorkbenchSlotService.IsSlotSession(session)
            ? await _slots.CommitAndPushSlotAsync(Id.Brain, session, commitMessage, pushToRemote, ct).ConfigureAwait(true)
            : await _cmd.CommitAndPushLocalAsync(session, commitMessage, pushToRemote, ct).ConfigureAwait(true);
        if (result.Succeeded) { await PublishCommitSignalsAsync(session, commitMessage, result, ct).ConfigureAwait(true); }
        return result;
    }

    public async Task<InoDelegatedMissionResult> DelegateMission(string goal, string targetExperience = "software-engineering", string conversationId = "main", CancellationToken ct = default)
    {
        RequireOwnerOrTrustedCaller();
        ArgumentException.ThrowIfNullOrWhiteSpace(goal);
        var target = WorkbenchCommandService.NormalizeTargetExperience(targetExperience);
        var convId = ConversationId.TryParse(WorkbenchCommandService.NormalizeConversationId(conversationId), out var p) ? p : ConversationId.Parse("main");
        var entryId = new EntryId($"delegated-{Guid.NewGuid():N}"[..22]);
        await TrySeedDefaultBehaviorsAsync(ct).ConfigureAwait(true);
        await Publish(new ExperienceRequestRouted(convId, entryId, target, goal.Trim())).ConfigureAwait(true);
        return new InoDelegatedMissionResult(true, target, convId.Value, entryId.Value, $"Delegated mission to @{target} on conversation '{convId.Value}'.");
    }

    [ReadOnlyCall]
    public async Task<string> ReadFile(string relativePath, string? worktreeId = null, CancellationToken ct = default)
    {
        RequireOwnerOrTrustedCaller();
        ArgumentException.ThrowIfNullOrWhiteSpace(relativePath);
        var rel = WorkbenchCommandService.NormalizeRelative(relativePath);
        if (string.IsNullOrWhiteSpace(worktreeId) && await _slots.ShouldUseOrchestratedSlotAsync(State.Worktrees, ct).ConfigureAwait(true))
        {
            return await _slots.ReadMainFileAsync(null, State.DefaultRepositoryPath, rel, ct).ConfigureAwait(true);
        }
        if (_slots.TryFindSlotSession(State.Worktrees, worktreeId, out var slot)) { return await _slots.ReadFileAsync(Id.Brain, slot!, rel, ct).ConfigureAwait(true); }
        var root = _cmd.ResolveTargetDirectory(State.Worktrees, State.DefaultRepositoryPath, worktreeId, false);
        var full = PathConfinement.ResolveUnder(root, rel, refuseLinks: true);
        return File.Exists(full) ? await File.ReadAllTextAsync(full, Encoding.UTF8, ct).ConfigureAwait(true)
            : throw new FileNotFoundException($"File '{relativePath}' does not exist in '{root}'.");
    }

    public async Task<string> WriteFile(string relativePath, string content, string worktreeId, CancellationToken ct = default)
    {
        RequireOwnerOrTrustedCaller();
        ArgumentException.ThrowIfNullOrWhiteSpace(relativePath);
        ArgumentNullException.ThrowIfNull(content);
        var rel = WorkbenchCommandService.NormalizeRelative(relativePath);
        if (_slots.TryFindSlotSession(State.Worktrees, worktreeId, out var slot))
        {
            await _slots.WriteFileAsync(Id.Brain, slot!, rel, content, ct).ConfigureAwait(true);
            await Publish(new DevBoxWorkspaceMutated(Id.Key, "write-file", rel, worktreeId, null, _clock.GetUtcNow())).ConfigureAwait(true);
            return $"Wrote {content.Length} chars to '{relativePath}' in orchestrated slot '{slot!.WorktreeId}'.";
        }
        var root = _cmd.ResolveTargetDirectory(State.Worktrees, State.DefaultRepositoryPath, worktreeId, true);
        var full = PathConfinement.ResolveUnder(root, rel, refuseLinks: true);
        WorkbenchCommandService.EnsureNotGitPointerOrRestricted(full, root);
        Directory.CreateDirectory(Path.GetDirectoryName(full)!);
        await File.WriteAllTextAsync(full, content, new UTF8Encoding(false), ct).ConfigureAwait(true);
        await Publish(new DevBoxWorkspaceMutated(Id.Key, "write-file", rel, worktreeId, null, _clock.GetUtcNow())).ConfigureAwait(true);
        return $"Wrote {content.Length} chars to '{relativePath}' in worktree '{worktreeId}'.";
    }

    public async Task<string> ReplaceInFile(string relativePath, string targetText, string replacementText, string worktreeId, CancellationToken ct = default)
    {
        RequireOwnerOrTrustedCaller();
        ArgumentException.ThrowIfNullOrWhiteSpace(relativePath);
        ArgumentException.ThrowIfNullOrEmpty(targetText);
        ArgumentNullException.ThrowIfNull(replacementText);
        var rel = WorkbenchCommandService.NormalizeRelative(relativePath);
        if (_slots.TryFindSlotSession(State.Worktrees, worktreeId, out var slot))
        {
            WorkbenchCommandService.EnsureRelativeNotGitMetadata(rel);
            var updated = WorkbenchCommandService.ApplySingleReplacement(await _slots.ReadFileAsync(Id.Brain, slot!, rel, ct).ConfigureAwait(true), targetText, replacementText, relativePath);
            await _slots.WriteFileAsync(Id.Brain, slot!, rel, updated, ct).ConfigureAwait(true);
            await Publish(new DevBoxWorkspaceMutated(Id.Key, "replace-in-file", rel, worktreeId, null, _clock.GetUtcNow())).ConfigureAwait(true);
            return $"Updated '{relativePath}' in orchestrated slot '{slot!.WorktreeId}'.";
        }
        var root = _cmd.ResolveTargetDirectory(State.Worktrees, State.DefaultRepositoryPath, worktreeId, true);
        var full = PathConfinement.ResolveUnder(root, rel, refuseLinks: true);
        WorkbenchCommandService.EnsureNotGitPointerOrRestricted(full, root);
        if (!File.Exists(full)) { throw new FileNotFoundException($"File '{relativePath}' does not exist in worktree '{worktreeId}'."); }
        var nextText = WorkbenchCommandService.ApplySingleReplacement(await File.ReadAllTextAsync(full, Encoding.UTF8, ct).ConfigureAwait(true), targetText, replacementText, relativePath);
        await File.WriteAllTextAsync(full, nextText, new UTF8Encoding(false), ct).ConfigureAwait(true);
        await Publish(new DevBoxWorkspaceMutated(Id.Key, "replace-in-file", rel, worktreeId, null, _clock.GetUtcNow())).ConfigureAwait(true);
        return $"Updated '{relativePath}' in worktree '{worktreeId}'.";
    }

    [ReadOnlyCall]
    public async Task<DevBoxDiagnosticHit[]> RoslynDiagnostics(string? relativePath = null, string? projectName = null, string? worktreeId = null, int limit = 60, CancellationToken ct = default)
        => (await ExecuteRoslynAsync("roslyn.diagnostics", worktreeId, false, r => r with { RelativePath = relativePath, ProjectName = projectName, Limit = Math.Clamp(limit, 1, 200) }, "Roslyn diagnostics failed.", ct).ConfigureAwait(true)).Diagnostics ?? [];

    [ReadOnlyCall]
    public async Task<DevBoxSymbolHit[]> RoslynSearchSymbols(string query, string? worktreeId = null, int limit = 40, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(query);
        return (await ExecuteRoslynAsync("roslyn.search", worktreeId, false, r => r with { SymbolQuery = query, Limit = Math.Clamp(limit, 1, 100) }, "Roslyn symbol search failed.", ct).ConfigureAwait(true)).Symbols ?? [];
    }

    [ReadOnlyCall]
    public async Task<DevBoxOutlineItem[]> RoslynOutline(string relativePath, string? worktreeId = null, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(relativePath);
        return (await ExecuteRoslynAsync("roslyn.outline", worktreeId, false, r => r with { RelativePath = relativePath }, "Roslyn outline failed.", ct).ConfigureAwait(true)).Outline ?? [];
    }

    [ReadOnlyCall]
    public async Task<DevBoxCallerHit[]> RoslynCallers(string symbolId, string? worktreeId = null, int limit = 40, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(symbolId);
        return (await ExecuteRoslynAsync("roslyn.callers", worktreeId, false, r => r with { SymbolId = symbolId, Limit = Math.Clamp(limit, 1, 100) }, "Roslyn callers query failed.", ct).ConfigureAwait(true)).Callers ?? [];
    }

    public async Task<DevBoxRoslynEditResult> RoslynApplyEdits(DevBoxRoslynEdit[] edits, string worktreeId, CancellationToken ct = default)
    {
        RequireOwnerOrTrustedCaller();
        ArgumentNullException.ThrowIfNull(edits);
        var root = _cmd.ResolveTargetDirectory(State.Worktrees, State.DefaultRepositoryPath, worktreeId, true);
        var resp = await localExecutor.ExecuteAsync(new DevBoxAgentRequest(NewJobId(), Id.Brain.Value, "ino-wb", "roslyn.apply-edits", WorkspaceRoot: root, Edits: edits), ct).ConfigureAwait(true);
        var editRes = resp.EditResult ?? new DevBoxRoslynEditResult(resp.Ok, [], [], string.Empty, resp.Error);
        if (editRes.Succeeded)
        {
            foreach (var mod in editRes.TouchedFiles) { await Publish(new DevBoxWorkspaceMutated(Id.Key, "roslyn-apply-edits", mod, worktreeId, 0, _clock.GetUtcNow())).ConfigureAwait(true); }
        }
        return editRes;
    }

    [ReadOnlyCall]
    public async Task<InoDartOutlineItem[]> DartOutline(string relativePath, string? worktreeId = null, CancellationToken ct = default)
    {
        RequireOwnerOrTrustedCaller();
        ArgumentException.ThrowIfNullOrWhiteSpace(relativePath);
        return WorkbenchCommandService.ParseDartOutline(await ReadFile(relativePath, worktreeId, ct).ConfigureAwait(true));
    }

    [ReadOnlyCall]
    public Task<InoDartDiagnostic[]> DartAnalyze(string subDirectory = "ui", string? worktreeId = null, CancellationToken ct = default)
    {
        RequireOwnerOrTrustedCaller();
        return _cmd.DartAnalyzeAsync(_cmd.ResolveTargetDirectory(State.Worktrees, State.DefaultRepositoryPath, worktreeId, false), subDirectory, ct);
    }

    public async Task<DevBoxCommandResult> RunCommand(string executable, string[] args, string? workingSubdir = null, string? worktreeId = null, int timeoutSeconds = 300, CancellationToken ct = default)
    {
        RequireOwnerOrTrustedCaller();
        ArgumentException.ThrowIfNullOrWhiteSpace(executable);
        ArgumentNullException.ThrowIfNull(args);
        if (_slots.TryFindSlotSession(State.Worktrees, worktreeId, out var slot)) { return await RunTrackedSlotCommandAsync(slot!, executable, args, workingSubdir, worktreeId!, ct).ConfigureAwait(true); }
        if (string.IsNullOrWhiteSpace(worktreeId) && await _slots.ShouldUseOrchestratedSlotAsync(State.Worktrees, ct).ConfigureAwait(true))
        {
            var latest = State.Worktrees.LastOrDefault(WorkbenchSlotService.IsSlotSession)
                ?? throw new InvalidOperationException("Direct execution against read-only @main is blocked. Call PrepareWorktree first to lease a CoW slot.");
            return await RunTrackedSlotCommandAsync(latest, executable, args, workingSubdir, latest.WorktreeId, ct).ConfigureAwait(true);
        }
        var root = _cmd.ResolveTargetDirectory(State.Worktrees, State.DefaultRepositoryPath, worktreeId, false);
        var jobKey = NewJobId();
        var cmdLabel = WorkbenchCommandService.FormatCommandTitle(executable, args);
        var workId = await TryBeginWorkAsync($"cmd:{jobKey}", cmdLabel, 1, ct).ConfigureAwait(true);
        var resp = await localExecutor.ExecuteAsync(new DevBoxAgentRequest(workId ?? jobKey, Id.Brain.Value, "ino-wb", "exec", WorkspaceRoot: root, Executable: executable, Args: args, WorkingSubdir: workingSubdir, TimeoutSeconds: Math.Clamp(timeoutSeconds, 5, WorkbenchCommandService.MaxGrainSubprocessSeconds)), ct).ConfigureAwait(true);
        if (!resp.Ok && resp.CommandResult is null)
        {
            var err = resp.Error ?? $"Command '{executable}' failed.";
            await TryFinishWorkAsync(workId, false, err, CancellationToken.None).ConfigureAwait(true);
            throw new InvalidOperationException(err);
        }
        var result = resp.CommandResult ?? new DevBoxCommandResult(0, string.Empty, string.Empty, 0);
        await Publish(new DevBoxWorkspaceMutated(Id.Key, "exec", cmdLabel, worktreeId, result.ExitCode, _clock.GetUtcNow())).ConfigureAwait(true);
        await TryFinishWorkAsync(workId, result.ExitCode == 0 && !result.TimedOut, result.TimedOut ? "Command timed out." : $"Exit code {result.ExitCode}", CancellationToken.None).ConfigureAwait(true);
        return result;
    }

    public async Task<WorkSnapshot> StartCommandWork(string executable, string[] args, string? workingSubdir = null, string? worktreeId = null, int timeoutSeconds = 900, CancellationToken ct = default)
    {
        RequireOwnerOrTrustedCaller();
        ArgumentException.ThrowIfNullOrWhiteSpace(executable);
        ArgumentNullException.ThrowIfNull(args);
        if (Context.ClassOf("ai.work") is null) { throw new InvalidOperationException("ai.work is not registered in this brain."); }
        var root = _cmd.ResolveTargetDirectory(State.Worktrees, State.DefaultRepositoryPath, worktreeId, false);
        var workProxy = Brain.Get<IWork>(IWork.DefaultKey);
        var snap = await workProxy.Begin("ino.workbench", $"async-cmd:{Guid.NewGuid():N}", WorkbenchCommandService.FormatCommandTitle(executable, args), 1, "system/ino-workbench", ct).ConfigureAwait(true);
        _ = WorkbenchBackgroundRunner.Launch(localExecutor, edge, Context.Caller, workProxy, _commandWorkResults, logger, snap.WorkId, Id.Brain.Value, root, executable, args, workingSubdir, Math.Clamp(timeoutSeconds, 5, 900));
        return snap;
    }

    [ReadOnlyCall, Interleaves]
    public Task<DevBoxCommandResult?> ReadCommandWorkResult(string workId, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        RequireOwnerOrTrustedCaller();
        return Task.FromResult(string.IsNullOrWhiteSpace(workId) ? null : (_commandWorkResults.TryGet(workId.Trim(), out var res) ? res : null));
    }

    private async Task<DevBoxAgentResponse> ExecuteRoslynAsync(string op, string? worktreeId, bool mutating, Func<DevBoxAgentRequest, DevBoxAgentRequest> map, string err, CancellationToken ct)
    {
        RequireOwnerOrTrustedCaller();
        var root = _cmd.ResolveTargetDirectory(State.Worktrees, State.DefaultRepositoryPath, worktreeId, mutating);
        var resp = await localExecutor.ExecuteAsync(map(new DevBoxAgentRequest(NewJobId(), Id.Brain.Value, "ino-wb", op, WorkspaceRoot: root)), ct).ConfigureAwait(true);
        return resp.Ok ? resp : throw new InvalidOperationException(resp.Error ?? err);
    }

    private async Task<DevBoxCommandResult> RunTrackedSlotCommandAsync(InoWorktreeSession session, string exe, string[] args, string? sub, string wtId, CancellationToken ct)
    {
        var label = WorkbenchCommandService.FormatCommandTitle(exe, args);
        var workId = await TryBeginWorkAsync($"cmd:{NewJobId()}", label, 1, ct).ConfigureAwait(true);
        var result = await _slots.RunCommandAsync(Id.Brain, session, exe, args, sub, ct).ConfigureAwait(true);
        await Publish(new DevBoxWorkspaceMutated(Id.Key, "exec", label, wtId, result.ExitCode, _clock.GetUtcNow())).ConfigureAwait(true);
        await TryFinishWorkAsync(workId, result.ExitCode == 0 && !result.TimedOut, $"Exit code {result.ExitCode}", CancellationToken.None).ConfigureAwait(true);
        return result;
    }

    private async Task PublishCommitSignalsAsync(InoWorktreeSession session, string msg, InoWorktreeCommitResult res, CancellationToken ct)
    {
        var now = _clock.GetUtcNow();
        await Publish(new DevBoxGitChanged(Id.Key, res.Pushed ? "commit-and-push" : "git-commit", session.BranchName, res.CommitSha, session.WorktreeId, now)).ConfigureAwait(true);
        var workId = await TryBeginWorkAsync($"commit:{session.WorktreeId}:{res.CommitSha[..Math.Min(12, res.CommitSha.Length)]}", $"Commit {session.BranchName}", 1, ct).ConfigureAwait(true);
        if (workId is null || Context.ClassOf("ai.work") is null) { return; }
        try
        {
            var work = Brain.Get<IWork>(IWork.DefaultKey);
            await work.PublishEvent(workId, new WorkEvent.CodeChanged(workId, "ino.workbench", "system/ino-workbench", now, res.ChangedFiles, msg.Trim(), res.CommitSha), ct).ConfigureAwait(true);
            await work.Complete(workId, ct).ConfigureAwait(true);
        }
        catch (Exception ex) when (ex is not OperationCanceledException) { logger?.LogDebug(ex, "Optional IWork CodeChanged skipped for '{WorkId}'.", workId); }
    }

    private async Task TrySeedDefaultBehaviorsAsync(CancellationToken ct)
    {
        if (Context.ClassOf("behavior.host") is null || services?.GetService<IDefaultBehaviorSeeder>() is not { } seeder) { return; }
        try
        {
            using var scope = edge?.EnterKernel(Id.Brain);
            var host = Brain.Get<IBehaviorHost>(new NeuronId(Id.Brain, "behavior.host", IBehaviorHost.DefaultKey));
            Func<string, ISkill?>? resolver = Context.ClassOf("workspace.skill") is not null
                ? id => Brain.Get<ISkill>(new NeuronId(Id.Brain, "workspace.skill", IScriptCursor.Name(id))) : null;
            await seeder.EnsureMountedAsync(host, ct, resolver).ConfigureAwait(true);
        }
        catch (Exception ex) when (ex is not OperationCanceledException) { logger?.LogDebug(ex, "Best-effort shipped behavior seeding skipped."); }
    }

    private async Task<string?> TryBeginWorkAsync(string key, string title, int total, CancellationToken ct)
    {
        if (Context.ClassOf("ai.work") is null) { return null; }
        try { return (await Brain.Get<IWork>(IWork.DefaultKey).Begin("ino.workbench", key, title, total, "system/ino-workbench", ct).ConfigureAwait(true)).WorkId; }
        catch (Exception ex) when (ex is not OperationCanceledException) { logger?.LogDebug(ex, "Optional IWork.Begin skipped."); return null; }
    }

    private async Task TryFinishWorkAsync(string? workId, bool ok, string? err, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(workId) || Context.ClassOf("ai.work") is null) { return; }
        try
        {
            var work = Brain.Get<IWork>(IWork.DefaultKey);
            if (ok) { await work.Advance(workId, 1, 1, ct).ConfigureAwait(true); await work.Complete(workId, ct).ConfigureAwait(true); }
            else { await work.Fail(workId, err ?? "Workbench command failed.", ct).ConfigureAwait(true); }
        }
        catch (Exception ex) when (ex is not OperationCanceledException) { logger?.LogDebug(ex, "Optional IWork finish skipped."); }
    }

    private void RequireOwnerOrTrustedCaller()
    {
        var caller = RequireSameBrain();
        if (caller.Actor is not (Actor.Person or Actor.Kernel or Actor.Module or Actor.Agent))
        {
            throw new UnauthorizedAccessException($"InoWorkbench refuses untrusted actor '{caller.Actor.GetType().Name}'.");
        }
    }

    private InoWorktreeSession RequireWorktreeSession(string worktreeId)
        => State.Worktrees.FirstOrDefault(w => string.Equals(w.WorktreeId, worktreeId.Trim(), StringComparison.OrdinalIgnoreCase))
        ?? throw new KeyNotFoundException($"Unknown worktreeId '{worktreeId}'. Call PrepareWorktree first.");

    private static string NewJobId() => "inowb-" + Guid.NewGuid().ToString("N")[..10];
}
