using IntoChat.OS.Access;
using IntoChat.OS.Capabilities.Storage.Confinement;
using IntoChat.OS.Modules.AI;
using IntoChat.OS.Modules.Apps.DevBox;
using IntoChat.OS.Modules.Apps.Scripts;
using IntoChat.OS.Modules.Behaviors;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace IntoChat.OS.Modules.Workspace.DevBox;

internal static class WorkbenchNeuronHelpers
{
    public static void RequireOwnerOrTrustedCaller(Caller caller)
    {
        if (caller.Actor is not (Actor.Person or Actor.Kernel or Actor.Module or Actor.Agent))
        { throw new UnauthorizedAccessException($"InoWorkbench refuses untrusted actor '{caller.Actor.GetType().Name}'."); }
    }

    public static InoWorktreeSession RequireWorktreeSession(InoWorktreeSession[] worktrees, string worktreeId)
        => worktrees.FirstOrDefault(w => string.Equals(w.WorktreeId, worktreeId.Trim(), StringComparison.OrdinalIgnoreCase))
        ?? throw new KeyNotFoundException($"Unknown worktreeId '{worktreeId}'. Call PrepareWorktree first.");

    public static string NewJobId() => "inowb-" + Guid.NewGuid().ToString("N")[..10];

    public static async Task<string> ReadFileAsync(
        BrainId brain, InoWorkbenchState state, WorkbenchSlotService slots, WorkbenchCommandService cmd,
        string relativePath, string? worktreeId, int? startLine = null, int? maxLines = null, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(relativePath);
        var rel = WorkbenchTextAndGitHelpers.NormalizeRelative(relativePath);
        if (string.IsNullOrWhiteSpace(worktreeId) && await slots.ShouldUseOrchestratedSlotAsync(state.Worktrees, ct).ConfigureAwait(false))
        {
            try { return SliceLines(await slots.ReadMainFileAsync(null, state.DefaultRepositoryPath, rel, ct).ConfigureAwait(false), startLine, maxLines); }
            catch (OrchestratorIpcException ex) when (ex.Message.Contains("ERR_PROJECT_NOT_FOUND", StringComparison.Ordinal)) { }
        }
        if (slots.TryFindSlotSession(state.Worktrees, worktreeId, out var slot)) { return SliceLines(await slots.ReadFileAsync(brain, slot!, rel, ct).ConfigureAwait(false), startLine, maxLines); }
        var root = cmd.ResolveTargetDirectory(state.Worktrees, state.DefaultRepositoryPath, worktreeId, false);
        var full = PathConfinement.ResolveUnder(root, rel, refuseLinks: true);
        var text = File.Exists(full) ? await File.ReadAllTextAsync(full, System.Text.Encoding.UTF8, ct).ConfigureAwait(false)
            : throw new FileNotFoundException($"File '{relativePath}' does not exist in '{root}'.");
        return SliceLines(text, startLine, maxLines);
    }

    private static string SliceLines(string text, int? startLine, int? maxLines)
    {
        if (!startLine.HasValue && !maxLines.HasValue) { return text; }
        var lines = text.Split('\n');
        var skip = Math.Max(0, (startLine ?? 1) - 1);
        var take = maxLines is > 0 ? maxLines.Value : lines.Length;
        return string.Join('\n', lines.Skip(skip).Take(take));
    }

    public static async Task<string> WriteFileAsync(
        BrainId brain, InoWorkbenchState state, WorkbenchSlotService slots, WorkbenchCommandService cmd,
        string relativePath, string content, string worktreeId, CancellationToken ct)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(relativePath);
        ArgumentNullException.ThrowIfNull(content);
        var rel = WorkbenchTextAndGitHelpers.NormalizeRelative(relativePath);
        if (slots.TryFindSlotSession(state.Worktrees, worktreeId, out var slot))
        {
            await slots.WriteFileAsync(brain, slot!, rel, content, ct).ConfigureAwait(false);
            return $"Wrote {content.Length} chars to '{relativePath}' in orchestrated slot '{slot!.WorktreeId}'.";
        }
        var root = cmd.ResolveTargetDirectory(state.Worktrees, state.DefaultRepositoryPath, worktreeId, true);
        var full = PathConfinement.ResolveUnder(root, rel, refuseLinks: true);
        WorkbenchTextAndGitHelpers.EnsureNotGitPointerOrRestricted(full, root);
        Directory.CreateDirectory(Path.GetDirectoryName(full)!);
        await File.WriteAllTextAsync(full, content, new System.Text.UTF8Encoding(false), ct).ConfigureAwait(false);
        return $"Wrote {content.Length} chars to '{relativePath}' in worktree '{worktreeId}'.";
    }

    public static async Task<string> ReplaceInFileAsync(
        BrainId brain, InoWorkbenchState state, WorkbenchSlotService slots, WorkbenchCommandService cmd,
        string relativePath, string targetText, string replacementText, string worktreeId, CancellationToken ct)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(relativePath);
        ArgumentException.ThrowIfNullOrEmpty(targetText);
        ArgumentNullException.ThrowIfNull(replacementText);
        var rel = WorkbenchTextAndGitHelpers.NormalizeRelative(relativePath);
        if (slots.TryFindSlotSession(state.Worktrees, worktreeId, out var slot))
        {
            WorkbenchTextAndGitHelpers.EnsureRelativeNotGitMetadata(rel);
            var updated = WorkbenchTextAndGitHelpers.ApplySingleReplacement(await slots.ReadFileAsync(brain, slot!, rel, ct).ConfigureAwait(false), targetText, replacementText, relativePath);
            await slots.WriteFileAsync(brain, slot!, rel, updated, ct).ConfigureAwait(false);
            return $"Updated '{relativePath}' in orchestrated slot '{slot!.WorktreeId}'.";
        }
        var root = cmd.ResolveTargetDirectory(state.Worktrees, state.DefaultRepositoryPath, worktreeId, true);
        var full = PathConfinement.ResolveUnder(root, rel, refuseLinks: true);
        WorkbenchTextAndGitHelpers.EnsureNotGitPointerOrRestricted(full, root);
        if (!File.Exists(full)) { throw new FileNotFoundException($"File '{relativePath}' does not exist in worktree '{worktreeId}'."); }
        var nextText = WorkbenchTextAndGitHelpers.ApplySingleReplacement(await File.ReadAllTextAsync(full, System.Text.Encoding.UTF8, ct).ConfigureAwait(false), targetText, replacementText, relativePath);
        await File.WriteAllTextAsync(full, nextText, new System.Text.UTF8Encoding(false), ct).ConfigureAwait(false);
        return $"Updated '{relativePath}' in worktree '{worktreeId}'.";
    }

    public static async Task TrySeedDefaultBehaviorsAsync(
        BrainId brainId, IBrain brain, Func<string, bool> hasClass, EdgeAuthority? edge, IServiceProvider? services, ILogger? logger, CancellationToken ct)
    {
        if (!hasClass("behavior.host") || services?.GetService<IDefaultBehaviorSeeder>() is not { } seeder) { return; }
        try
        {
            using var scope = edge?.EnterKernel(brainId);
            var host = brain.Get<IBehaviorHost>(new NeuronId(brainId, "behavior.host", IBehaviorHost.DefaultKey));
            Func<string, ISkill?>? resolver = hasClass("workspace.skill") ? id => brain.Get<ISkill>(new NeuronId(brainId, "workspace.skill", IScriptCursor.Name(id))) : null;
            await seeder.EnsureMountedAsync(host, ct, resolver).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException) { logger?.LogDebug(ex, "Best-effort shipped behavior seeding skipped."); }
    }

    public static async Task<string?> TryBeginWorkAsync(IBrain brain, Func<string, bool> hasClass, string key, string title, ILogger? logger, CancellationToken ct)
    {
        if (!hasClass("ai.orchestrator")) { return null; }
        try
        {
            var id = OrchestrationId.From("ino.workbench", key).Value;
            return (await brain.Get<IOrchestrator>(id).Start("ino.workbench", key, title, "system/ino-workbench", ct: ct).ConfigureAwait(false)).Id;
        }
        catch (Exception ex) when (ex is not OperationCanceledException) { logger?.LogDebug(ex, "Optional IOrchestrator.Start skipped."); return null; }
    }

    public static async Task TryFinishWorkAsync(IBrain brain, Func<string, bool> hasClass, string? workId, bool ok, string? err, ILogger? logger, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(workId) || !hasClass("ai.orchestrator")) { return; }
        try
        {
            var orch = brain.Get<IOrchestrator>(workId);
            if (ok) { await orch.UpdateTask(new OrchestrationTaskPatch(IOrchestrator.MainTaskId, TaskPhase.Completed, DoneSteps: 1), ct).ConfigureAwait(false); }
            else { await orch.UpdateTask(new OrchestrationTaskPatch(IOrchestrator.MainTaskId, TaskPhase.Failed, Error: err ?? "Workbench command failed."), ct).ConfigureAwait(false); }
        }
        catch (Exception ex) when (ex is not OperationCanceledException) { logger?.LogDebug(ex, "Optional IOrchestrator finish skipped."); }
    }

    public static async Task<DevBoxCommandResult> RunCommandAsync(
        BrainId brainId, string grainKey, IBrain brain, Func<string, bool> hasClass, InoWorkbenchState state,
        ILocalDevBoxExecutor localExecutor, WorkbenchSlotService slots, WorkbenchCommandService cmd,
        Func<DevBoxWorkspaceMutated, Task> publishMutated, TimeProvider clock, ILogger? logger,
        string executable, string[] args, string? workingSubdir, string? worktreeId, int timeoutSeconds, CancellationToken ct)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(executable); ArgumentNullException.ThrowIfNull(args);
        if (slots.TryFindSlotSession(state.Worktrees, worktreeId, out var slot))
        { return await RunTrackedSlotCommandAsync(brainId, grainKey, brain, hasClass, slots, publishMutated, clock, logger, slot!, executable, args, workingSubdir, worktreeId!, ct).ConfigureAwait(false); }
        if (string.IsNullOrWhiteSpace(worktreeId) && await slots.ShouldUseOrchestratedSlotAsync(state.Worktrees, ct).ConfigureAwait(false))
        {
            var latest = state.Worktrees.LastOrDefault(WorkbenchSlotService.IsSlotSession)
                ?? throw new InvalidOperationException("Direct execution against read-only @main is blocked. Call PrepareWorktree first to lease a CoW slot.");
            return await RunTrackedSlotCommandAsync(brainId, grainKey, brain, hasClass, slots, publishMutated, clock, logger, latest, executable, args, workingSubdir, latest.WorktreeId, ct).ConfigureAwait(false);
        }
        var root = cmd.ResolveTargetDirectory(state.Worktrees, state.DefaultRepositoryPath, worktreeId, false);
        var jobKey = NewJobId();
        var cmdLabel = WorkbenchTextAndGitHelpers.FormatCommandTitle(executable, args);
        var trackWork = IsTrackedHeavyCommand(executable, args);
        var workId = trackWork ? await TryBeginWorkAsync(brain, hasClass, $"cmd:{jobKey}", cmdLabel, logger, ct).ConfigureAwait(false) : null;
        var resp = await localExecutor.ExecuteAsync(new DevBoxAgentRequest(workId ?? jobKey, brainId.Value, "ino-wb", "exec", WorkspaceRoot: root, Executable: executable, Args: args, WorkingSubdir: workingSubdir, TimeoutSeconds: Math.Clamp(timeoutSeconds, 5, WorkbenchCommandService.MaxGrainSubprocessSeconds)), ct).ConfigureAwait(false);
        if (!resp.Ok && resp.CommandResult is null)
        {
            var err = resp.Error ?? $"Command '{executable}' failed.";
            await TryFinishWorkAsync(brain, hasClass, workId, false, err, logger, CancellationToken.None).ConfigureAwait(false);
            throw new InvalidOperationException(err);
        }
        var result = resp.CommandResult ?? new DevBoxCommandResult(0, string.Empty, string.Empty, 0);
        if (trackWork || result.ExitCode != 0)
        {
            await publishMutated(new DevBoxWorkspaceMutated(grainKey, "exec", cmdLabel, worktreeId, result.ExitCode, clock.GetUtcNow())).ConfigureAwait(false);
        }
        await TryFinishWorkAsync(brain, hasClass, workId, result.ExitCode == 0 && !result.TimedOut, result.TimedOut ? "Command timed out." : $"Exit code {result.ExitCode}", logger, CancellationToken.None).ConfigureAwait(false);
        return result;
    }

    public static async Task<DevBoxCommandResult> RunTrackedSlotCommandAsync(
        BrainId brainId, string grainKey, IBrain brain, Func<string, bool> hasClass, WorkbenchSlotService slots,
        Func<DevBoxWorkspaceMutated, Task> publishMutated, TimeProvider clock, ILogger? logger,
        InoWorktreeSession session, string exe, string[] args, string? sub, string wtId, CancellationToken ct)
    {
        var label = WorkbenchTextAndGitHelpers.FormatCommandTitle(exe, args);
        var trackWork = IsTrackedHeavyCommand(exe, args);
        var workId = trackWork ? await TryBeginWorkAsync(brain, hasClass, $"cmd:{NewJobId()}", label, logger, ct).ConfigureAwait(false) : null;
        var result = await slots.RunCommandAsync(brainId, session, exe, args, sub, ct).ConfigureAwait(false);
        if (trackWork || result.ExitCode != 0)
        {
            await publishMutated(new DevBoxWorkspaceMutated(grainKey, "exec", label, wtId, result.ExitCode, clock.GetUtcNow())).ConfigureAwait(false);
        }
        await TryFinishWorkAsync(brain, hasClass, workId, result.ExitCode == 0 && !result.TimedOut, $"Exit code {result.ExitCode}", logger, CancellationToken.None).ConfigureAwait(false);
        return result;
    }

    private static bool IsTrackedHeavyCommand(string executable, string[] args)
    {
        var exe = Path.GetFileNameWithoutExtension(executable)?.ToLowerInvariant() ?? string.Empty;
        if (exe is "dotnet" or "flutter" or "dart" or "npm" or "pnpm" or "cargo") { return true; }
        if (exe == "git" && args.Length > 0)
        {
            return args[0].ToLowerInvariant() is "commit" or "merge" or "push" or "rebase" or "cherry-pick" or "reset";
        }

        return false;
    }

    public static async Task PublishCommitSignalsAsync(
        string grainKey, IBrain brain, Func<string, bool> hasClass, Func<DevBoxGitChanged, Task> publishGit,
        Func<OrchestrationCodeChanged, Task> publishCodeChanged,
        TimeProvider clock, ILogger? logger, InoWorktreeSession session, string msg, InoWorktreeCommitResult res, CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        await publishGit(new DevBoxGitChanged(grainKey, res.PushedToRemote ? "commit-and-push" : "git-commit", session.BranchName, res.CommitSha, session.WorktreeId, now)).ConfigureAwait(false);
        var workId = await TryBeginWorkAsync(brain, hasClass, $"commit:{session.WorktreeId}:{res.CommitSha[..Math.Min(12, res.CommitSha.Length)]}", $"Commit {session.BranchName}", logger, ct).ConfigureAwait(false);
        if (workId is null || !hasClass("ai.orchestrator")) { return; }
        try
        {
            await publishCodeChanged(new OrchestrationCodeChanged(workId, "ino.workbench", "system/ino-workbench", now, res.ChangedFiles, msg.Trim(), res.CommitSha)).ConfigureAwait(false);
            await brain.Get<IOrchestrator>(workId).UpdateTask(new OrchestrationTaskPatch(IOrchestrator.MainTaskId, TaskPhase.Completed, DoneSteps: 1), ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException) { logger?.LogDebug(ex, "Optional IOrchestrator CodeChanged skipped for '{WorkId}'.", workId); }
    }
}
