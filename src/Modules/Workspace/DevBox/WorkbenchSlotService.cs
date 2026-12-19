using System.Security;
using System.Text;
using DigitalBrain;
using IntoChat.OS.Modules.Apps.DevBox;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;

namespace IntoChat.OS.Modules.Workspace.DevBox;

internal sealed class WorkbenchSlotService(
    ICompartmentSlotPool? slotPool,
    OrchestratedSlotIdleTracker? idleTracker,
    IOrchestratorSlotOperations? slotOps,
    SlotProxyAuthBridge? proxyBridge,
    IConfiguration? configuration,
    TimeProvider clock,
    ILogger? logger)
{
    public const string SlotPathPrefix = "slot://";

    public static bool IsSlotSession(InoWorktreeSession session)
        => session.WorktreePath.StartsWith(SlotPathPrefix, StringComparison.Ordinal);

    public async ValueTask<bool> ShouldUseOrchestratedSlotAsync(InoWorktreeSession[] existingWorktrees, CancellationToken ct)
    {
        if (slotPool is null) { return false; }
        var configured = (configuration?["IntoChatOS:DevContainers:DefaultPlacement"]
            ?? Environment.GetEnvironmentVariable("INTOCHAT_DEVBOX_PLACEMENT"))?.Trim();
        if (string.Equals(configured, nameof(DevBoxPlacementKind.LocalDirect), StringComparison.OrdinalIgnoreCase)) { return false; }
        if (string.Equals(configured, nameof(DevBoxPlacementKind.OrchestratedSlot), StringComparison.OrdinalIgnoreCase)
            || existingWorktrees.Any(IsSlotSession))
        {
            return true;
        }
        try { return (await slotPool.GetPoolSnapshotAsync(ct: ct).ConfigureAwait(false)).Connected; }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger?.LogDebug(ex, "OrchestratedSlot pool probe unavailable; falling back to local git worktrees.");
            return false;
        }
    }

    public bool TryFindSlotSession(InoWorktreeSession[] worktrees, string? worktreeId, out InoWorktreeSession? session)
    {
        session = null;
        if (slotPool is null || string.IsNullOrWhiteSpace(worktreeId)) { return false; }
        var trimmed = worktreeId.Trim();
        session = worktrees.FirstOrDefault(w => IsSlotSession(w)
            && (string.Equals(w.WorktreeId, trimmed, StringComparison.OrdinalIgnoreCase)
                || string.Equals(w.BranchName, trimmed, StringComparison.OrdinalIgnoreCase)));
        return session is not null;
    }

    public static string FormatBrainHolder(BrainId brainId)
        => brainId.Value.StartsWith("brain/", StringComparison.Ordinal) ? brainId.Value : $"brain/{brainId.Value}";

    public string ResolveProject(string? explicitProject, string? defaultRepoPath)
        => !string.IsNullOrWhiteSpace(explicitProject) ? explicitProject.Trim()
        : !string.IsNullOrWhiteSpace(defaultRepoPath) ? defaultRepoPath
        : configuration?["IntoChatOS:DevContainers:DefaultProject"]
            ?? configuration?["IntoChatOS:Repositories:os"]
            ?? Environment.GetEnvironmentVariable("IntoChatOS__Repositories__os")
            ?? DevContainerSlotPoolClient.DefaultWorkspacePath;

    public async Task<InoWorktreeSession> PrepareSlotWorktreeAsync(
        BrainId brainId, string goal, string? repositoryPath, string? baseRef, string? defaultRepoPath, CancellationToken ct)
    {
        var project = ResolveProject(repositoryPath, defaultRepoPath);
        var slug = WorkbenchTextAndGitHelpers.SanitizeGoalSlug(goal);
        var branchName = $"ino/{slug}-{Guid.NewGuid().ToString("N")[..6]}";
        var holder = FormatBrainHolder(brainId);
        var lease = await slotPool!.AcquireAsync(holder, project, branchName, null, ct).ConfigureAwait(false);
        if (proxyBridge is not null) { _ = await proxyBridge.PrepareSlotOnAcquireAsync(lease.SlotId, project, ct).ConfigureAwait(false); }
        idleTracker?.Touch(holder, lease.SlotId);
        return new InoWorktreeSession(lease.SlotId, branchName, string.IsNullOrWhiteSpace(baseRef) ? "main" : WorkbenchTextAndGitHelpers.ValidateGitRef(baseRef),
            string.Empty, project, $"{SlotPathPrefix}{lease.SlotId}", null);
    }

    public async Task EnsureActiveAsync(BrainId brainId, InoWorktreeSession session, CancellationToken ct)
    {
        var holder = FormatBrainHolder(brainId);
        if (idleTracker is not null)
        {
            _ = await idleTracker.EnsureActiveSlotAsync(holder, session.WorktreeId, session.RepositoryPath, explicitSlotId: session.WorktreeId, ct: ct).ConfigureAwait(false);
            return;
        }
        _ = await slotPool!.ResumeAsync(holder, session.WorktreeId, ct).ConfigureAwait(false);
    }

    public Task<string> ReadMainFileAsync(string? explicitProject, string? defaultRepoPath, string relPath, CancellationToken ct)
        => slotPool!.ReadReadOnlyMainFileAsync(ResolveProject(explicitProject, defaultRepoPath), relPath, ct: ct);

    public async Task<string> ReadFileAsync(BrainId brainId, InoWorktreeSession session, string relPath, CancellationToken ct)
    {
        await EnsureActiveAsync(brainId, session, ct).ConfigureAwait(false);
        if (slotOps is not null)
        {
            var res = await slotOps.SlotFsAsync(new OrchestratorSlotFsRequest("read", session.WorktreeId, Path: relPath), ct).ConfigureAwait(false);
            return res.Content ?? string.Empty;
        }
        var cat = await slotPool!.ExecAsync(FormatBrainHolder(brainId), session.WorktreeId, ["cat", relPath], DevContainerSlotPoolClient.DefaultWorkspacePath, ct).ConfigureAwait(false);
        return cat.Ok ? cat.Stdout : throw new FileNotFoundException($"File '{relPath}' does not exist in orchestrated slot '{session.WorktreeId}'.");
    }

    public async Task WriteFileAsync(BrainId brainId, InoWorktreeSession session, string relPath, string content, CancellationToken ct)
    {
        WorkbenchTextAndGitHelpers.EnsureRelativeNotGitMetadata(relPath);
        await EnsureActiveAsync(brainId, session, ct).ConfigureAwait(false);
        if (slotOps is not null)
        {
            _ = await slotOps.SlotFsAsync(new OrchestratorSlotFsRequest("write", session.WorktreeId, Path: relPath, Content: content), ct).ConfigureAwait(false);
            return;
        }
        var encoded = Convert.ToBase64String(Encoding.UTF8.GetBytes(content));
        var write = await slotPool!.ExecAsync(FormatBrainHolder(brainId), session.WorktreeId,
            ["sh", "-c", "mkdir -p \"$(dirname \"$1\")\" && printf '%s' \"$2\" | base64 -d > \"$1\"", "sh", relPath, encoded],
            DevContainerSlotPoolClient.DefaultWorkspacePath, ct).ConfigureAwait(false);
        if (!write.Ok) { throw new IOException($"Failed writing '{relPath}' in orchestrated slot '{session.WorktreeId}': {write.Stderr}"); }
    }

    public async Task ReleaseSlotAsync(BrainId brainId, string worktreeId, CancellationToken ct)
    {
        var holder = FormatBrainHolder(brainId);
        if (idleTracker is not null) { _ = await idleTracker.ReleaseSlotAsync(holder, worktreeId, worktreeId, ct).ConfigureAwait(false); }
        else if (slotPool is not null) { await slotPool.ReleaseAsync(holder, worktreeId, ct).ConfigureAwait(false); }
        proxyBridge?.RevokeSlotProxyToken(worktreeId);
    }

    public async Task<DevBoxCommandResult> RunCommandAsync(
        BrainId brainId, InoWorktreeSession session, string executable, string[] args, string? workingSubdir, CancellationToken ct)
    {
        await EnsureActiveAsync(brainId, session, ct).ConfigureAwait(false);
        List<string> cmd = [executable, .. args];
        var cwd = string.IsNullOrWhiteSpace(workingSubdir)
            ? DevContainerSlotPoolClient.DefaultWorkspacePath
            : $"{DevContainerSlotPoolClient.DefaultWorkspacePath}/{workingSubdir.TrimStart('/')}";
        var exec = await slotPool!.ExecAsync(FormatBrainHolder(brainId), session.WorktreeId, cmd, cwd, ct).ConfigureAwait(false);
        idleTracker?.Touch(FormatBrainHolder(brainId), session.WorktreeId);
        return new DevBoxCommandResult(exec.ExitCode, exec.Stdout, exec.Stderr, 0);
    }

    public async Task<InoWorktreeCommitResult> CommitAndPushSlotAsync(
        BrainId brainId, InoWorktreeSession session, string commitMessage, bool pushToRemote, CancellationToken ct)
    {
        await EnsureActiveAsync(brainId, session, ct).ConfigureAwait(false);
        var holder = FormatBrainHolder(brainId);
        const string workdir = DevContainerSlotPoolClient.DefaultWorkspacePath;
        if (!(await slotPool!.ExecAsync(holder, session.WorktreeId, ["test", "-e", ".git"], workdir, ct).ConfigureAwait(false)).Ok)
        {
            throw new SecurityException($"Orchestrated slot '{session.WorktreeId}' does not contain a .git repository.");
        }
        var (commitErr, commitSha) = await CommitSlotChangesAsync(holder, session, commitMessage, workdir, ct).ConfigureAwait(false);
        if (commitErr is not null) { return commitErr; }
        var (files, diff) = await ReadSlotDiffAsync(holder, session.WorktreeId, workdir, ct).ConfigureAwait(false);
        var (pushErr, pushed, remoteRef, detail) = pushToRemote
            ? await PushSlotBranchAsync(holder, session, commitSha!, files, diff, workdir, ct).ConfigureAwait(false)
            : (null, false, null, "Committed cleanly inside orchestrated slot.");
        if (pushErr is not null) { return pushErr; }
        idleTracker?.Touch(holder, session.WorktreeId);
        _ = clock.GetUtcNow();
        return new InoWorktreeCommitResult(true, session.BranchName, commitSha!, files, diff, pushed, remoteRef, detail);
    }

    private async Task<(InoWorktreeCommitResult? Err, string? Sha)> CommitSlotChangesAsync(
        string holder, InoWorktreeSession session, string commitMessage, string workdir, CancellationToken ct)
    {
        var status = await slotPool!.ExecAsync(holder, session.WorktreeId, ["git", "status", "--porcelain=v1", "-uall"], workdir, ct).ConfigureAwait(false);
        if (!status.Ok) { return (new(false, session.BranchName, string.Empty, [], string.Empty, false, null, status.Stderr), null); }
        var headBefore = (await slotPool.ExecAsync(holder, session.WorktreeId, ["git", "rev-parse", "HEAD"], workdir, ct).ConfigureAwait(false)).Stdout.Trim();
        if (!string.IsNullOrWhiteSpace(status.Stdout))
        {
            var add = await slotPool.ExecAsync(holder, session.WorktreeId, ["git", "add", "-A"], workdir, ct).ConfigureAwait(false);
            if (!add.Ok) { return (new(false, session.BranchName, string.Empty, [], string.Empty, false, null, add.Stderr), null); }
            var msg = commitMessage.Replace('\r', ' ').Replace('\n', ' ').Trim();
            var c = await slotPool.ExecAsync(holder, session.WorktreeId,
                ["git", "-c", "user.name=Ino", "-c", "user.email=ino@intochat.io", "-c", "commit.gpgsign=false", "commit", "--no-verify", "-m", msg],
                workdir, ct).ConfigureAwait(false);
            if (!c.Ok) { return (new(false, session.BranchName, string.Empty, [], string.Empty, false, null, c.Stderr), null); }
        }
        else if (string.IsNullOrEmpty(headBefore))
        {
            return (new(false, session.BranchName, string.Empty, [], string.Empty, false, null, "No modified files in orchestrated slot to commit."), null);
        }
        var sha = (await slotPool.ExecAsync(holder, session.WorktreeId, ["git", "rev-parse", "HEAD"], workdir, ct).ConfigureAwait(false)).Stdout.Trim();
        return (null, sha);
    }

    private async Task<(string[] Files, string Diff)> ReadSlotDiffAsync(string holder, string slotId, string workdir, CancellationToken ct)
    {
        var filesRes = await slotPool!.ExecAsync(holder, slotId, ["git", "diff", "--name-only", "HEAD~1..HEAD"], workdir, ct).ConfigureAwait(false);
        var files = filesRes.Ok ? filesRes.Stdout.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries) : [];
        var diffRes = await slotPool.ExecAsync(holder, slotId, ["git", "diff", "--stat", "HEAD~1..HEAD"], workdir, ct).ConfigureAwait(false);
        return (files, diffRes.Ok ? diffRes.Stdout.Trim() : string.Empty);
    }

    private async Task<(InoWorktreeCommitResult? Err, bool Pushed, string? RemoteRef, string Detail)> PushSlotBranchAsync(
        string holder, InoWorktreeSession session, string commitSha, string[] files, string diff, string workdir, CancellationToken ct)
    {
        var originRes = await slotPool!.ExecAsync(holder, session.WorktreeId, ["git", "remote", "get-url", "origin"], workdir, ct).ConfigureAwait(false);
        if (!originRes.Ok || string.IsNullOrWhiteSpace(originRes.Stdout))
        {
            return (null, false, null, "Committed in orchestrated slot; skipped remote push because slot has no 'origin' remote configured.");
        }
        var remoteRef = $"refs/heads/{session.BranchName}";
        var pushRes = await slotPool.ExecAsync(holder, session.WorktreeId, ["git", "push", "--porcelain", "--no-verify", "origin", $"{commitSha}:{remoteRef}"], workdir, ct).ConfigureAwait(false);
        if (!pushRes.Ok)
        {
            return (new(false, session.BranchName, commitSha, files, diff, false, remoteRef,
                $"Commit {commitSha[..Math.Min(8, commitSha.Length)]} created in slot, but git push failed: {pushRes.Stderr}"), false, null, string.Empty);
        }
        return (null, true, remoteRef, $"Committed {commitSha[..Math.Min(8, commitSha.Length)]} in orchestrated slot and pushed '{session.BranchName}' to origin ({remoteRef}).");
    }
}
