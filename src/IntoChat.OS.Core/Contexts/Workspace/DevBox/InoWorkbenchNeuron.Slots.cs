using System.Globalization;
using System.Security;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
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
using Microsoft.Extensions.Logging.Abstractions;

namespace IntoChat.OS.Modules.Workspace.DevBox;

internal sealed partial class InoWorkbenchNeuron
{
    private const string SlotPathPrefix = "slot://";

    private static bool IsSlotSession(InoWorktreeSession session)
        => session.WorktreePath.StartsWith(SlotPathPrefix, StringComparison.Ordinal);

    private async ValueTask<bool> ShouldUseOrchestratedSlotAsync(CancellationToken ct)
    {
        if (slotPool is null)
        {
            return false;
        }

        var configured = (configuration?["IntoChatOS:DevContainers:DefaultPlacement"]
            ?? Environment.GetEnvironmentVariable("INTOCHAT_DEVBOX_PLACEMENT"))?.Trim();
        if (string.Equals(configured, nameof(DevBoxPlacementKind.LocalDirect), StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        if (string.Equals(configured, nameof(DevBoxPlacementKind.OrchestratedSlot), StringComparison.OrdinalIgnoreCase)
            || State.Worktrees.Any(IsSlotSession))
        {
            return true;
        }

        try
        {
            var snapshot = await slotPool.GetPoolSnapshotAsync(ct: ct).ConfigureAwait(true);
            return snapshot.Connected;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger.LogDebug(ex, "OrchestratedSlot pool probe unavailable; falling back to local git worktrees.");
            return false;
        }
    }

    private bool TryFindSlotSession(string? worktreeId, out InoWorktreeSession? session)
    {
        session = null;
        if (slotPool is null || string.IsNullOrWhiteSpace(worktreeId))
        {
            return false;
        }

        var trimmed = worktreeId.Trim();
        session = State.Worktrees.FirstOrDefault(w =>
            IsSlotSession(w)
            && (string.Equals(w.WorktreeId, trimmed, StringComparison.OrdinalIgnoreCase)
                || string.Equals(w.BranchName, trimmed, StringComparison.OrdinalIgnoreCase)));
        return session is not null;
    }

    private string FormatBrainHolder()
        => Id.Brain.Value.StartsWith("brain/", StringComparison.Ordinal)
            ? Id.Brain.Value
            : $"brain/{Id.Brain.Value}";

    private string ResolveOrchestratedProject(string? explicitProject)
    {
        if (!string.IsNullOrWhiteSpace(explicitProject))
        {
            return explicitProject.Trim();
        }

        if (!string.IsNullOrWhiteSpace(State.DefaultRepositoryPath))
        {
            return State.DefaultRepositoryPath;
        }

        return configuration?["IntoChatOS:DevContainers:DefaultProject"]
            ?? configuration?["IntoChatOS:Repositories:os"]
            ?? Environment.GetEnvironmentVariable("IntoChatOS__Repositories__os")
            ?? DevContainerSlotPoolClient.DefaultWorkspacePath;
    }

    private async Task<InoWorktreeSession> PrepareOrchestratedSlotWorktreeAsync(
        string goal,
        string? repositoryPath,
        string? baseRef,
        CancellationToken ct)
    {
        var project = ResolveOrchestratedProject(repositoryPath);
        var slug = SanitizeGoalSlug(goal);
        var shortId = Guid.NewGuid().ToString("N")[..6];
        var branchName = $"ino/{slug}-{shortId}";
        var resolvedBaseRef = string.IsNullOrWhiteSpace(baseRef) ? "main" : ValidateGitRef(baseRef);
        var holder = FormatBrainHolder();

        var lease = await slotPool!.AcquireAsync(holder, project, branchName, extraAllowedHosts: null, ct).ConfigureAwait(true);
        if (proxyBridge is not null)
        {
            _ = await proxyBridge.PrepareSlotOnAcquireAsync(lease.SlotId, project, ct).ConfigureAwait(true);
        }
        idleTracker?.Touch(holder, lease.SlotId);

        var session = new InoWorktreeSession(
            WorktreeId: lease.SlotId,
            BranchName: branchName,
            BaseRef: resolvedBaseRef,
            BaseSha: string.Empty,
            RepositoryPath: project,
            WorktreePath: $"{SlotPathPrefix}{lease.SlotId}",
            OriginUrl: null);

        var updated = State.Worktrees
            .Where(w => !string.Equals(w.WorktreeId, lease.SlotId, StringComparison.OrdinalIgnoreCase))
            .Append(session)
            .ToArray();
        await Store(State with { Worktrees = updated, DefaultRepositoryPath = State.DefaultRepositoryPath ?? project }).ConfigureAwait(true);
        await Publish(new DevBoxGitChanged(
            Id.Key,
            "prepare-worktree",
            branchName,
            string.Empty,
            lease.SlotId,
            _clock.GetUtcNow())).ConfigureAwait(true);
        return session;
    }

    private async Task EnsureSlotActiveAsync(InoWorktreeSession session, CancellationToken ct)
    {
        var holder = FormatBrainHolder();
        if (idleTracker is not null)
        {
            _ = await idleTracker.EnsureActiveSlotAsync(
                holder,
                session.WorktreeId,
                session.RepositoryPath,
                explicitSlotId: session.WorktreeId,
                ct: ct).ConfigureAwait(true);
        }
        else
        {
            _ = await slotPool!.ResumeAsync(holder, session.WorktreeId, ct).ConfigureAwait(true);
        }
    }

    private async Task<string> ReadSlotFileAsync(string slotId, string relativePath, CancellationToken ct)
    {
        if (slotOps is not null)
        {
            var res = await slotOps.SlotFsAsync(new OrchestratorSlotFsRequest("read", slotId, Path: relativePath), ct).ConfigureAwait(true);
            return res.Content ?? string.Empty;
        }

        var cat = await slotPool!.ExecAsync(
            FormatBrainHolder(),
            slotId,
            ["cat", relativePath],
            DevContainerSlotPoolClient.DefaultWorkspacePath,
            ct).ConfigureAwait(true);
        if (!cat.Ok)
        {
            throw new FileNotFoundException($"File '{relativePath}' does not exist in orchestrated slot '{slotId}'.");
        }

        return cat.Stdout;
    }

    private async Task WriteSlotFileAsync(string slotId, string relativePath, string content, CancellationToken ct)
    {
        if (slotOps is not null)
        {
            _ = await slotOps.SlotFsAsync(
                new OrchestratorSlotFsRequest("write", slotId, Path: relativePath, Content: content),
                ct).ConfigureAwait(true);
            return;
        }

        var encoded = Convert.ToBase64String(Encoding.UTF8.GetBytes(content));
        var write = await slotPool!.ExecAsync(
            FormatBrainHolder(),
            slotId,
            ["sh", "-c", "mkdir -p \"$(dirname \"$1\")\" && printf '%s' \"$2\" | base64 -d > \"$1\"", "sh", relativePath, encoded],
            DevContainerSlotPoolClient.DefaultWorkspacePath,
            ct).ConfigureAwait(true);
        if (!write.Ok)
        {
            throw new IOException($"Failed writing '{relativePath}' in orchestrated slot '{slotId}': {write.Stderr}");
        }
    }

    private async Task<DevBoxCommandResult> RunSlotCommandAsync(
        InoWorktreeSession session,
        string executable,
        string[] args,
        string? workingSubdir,
        string worktreeId,
        CancellationToken ct)
    {
        await EnsureSlotActiveAsync(session, ct).ConfigureAwait(true);

        var cmd = new List<string>(1 + args.Length) { executable };
        cmd.AddRange(args);
        var cwd = string.IsNullOrWhiteSpace(workingSubdir)
            ? DevContainerSlotPoolClient.DefaultWorkspacePath
            : $"{DevContainerSlotPoolClient.DefaultWorkspacePath}/{workingSubdir.TrimStart('/')}";
        var jobKey = NewJobId();
        var cmdLabel = FormatCommandTitle(executable, args);
        var workId = await TryBeginWorkAsync($"cmd:{jobKey}", cmdLabel, total: 1, ct).ConfigureAwait(true);

        var exec = await slotPool!.ExecAsync(FormatBrainHolder(), session.WorktreeId, cmd, cwd, ct).ConfigureAwait(true);
        idleTracker?.Touch(FormatBrainHolder(), session.WorktreeId);

        var result = new DevBoxCommandResult(exec.ExitCode, exec.Stdout, exec.Stderr, 0);
        await Publish(new DevBoxWorkspaceMutated(
            Id.Key,
            "exec",
            cmdLabel,
            worktreeId,
            result.ExitCode,
            _clock.GetUtcNow())).ConfigureAwait(true);
        await TryFinishWorkAsync(
            workId,
            succeeded: result.ExitCode == 0,
            error: $"Exit code {result.ExitCode}",
            CancellationToken.None).ConfigureAwait(true);
        return result;
    }

    private async Task<InoWorktreeCommitResult> CommitAndPushSlotWorktreeAsync(
        InoWorktreeSession session,
        string commitMessage,
        bool pushToRemote,
        CancellationToken ct)
    {
        await EnsureSlotActiveAsync(session, ct).ConfigureAwait(true);
        var holder = FormatBrainHolder();
        const string slotWorkdir = DevContainerSlotPoolClient.DefaultWorkspacePath;

        var gitCheck = await slotPool!.ExecAsync(holder, session.WorktreeId, ["test", "-e", ".git"], slotWorkdir, ct).ConfigureAwait(true);
        if (!gitCheck.Ok)
        {
            throw new SecurityException($"Orchestrated slot '{session.WorktreeId}' does not contain a .git repository.");
        }

        var statusRes = await slotPool.ExecAsync(holder, session.WorktreeId, ["git", "status", "--porcelain=v1", "-uall"], slotWorkdir, ct).ConfigureAwait(true);
        if (!statusRes.Ok)
        {
            return new InoWorktreeCommitResult(false, session.BranchName, string.Empty, [], string.Empty, false, null, statusRes.Stderr);
        }

        var headBeforeRes = await slotPool.ExecAsync(holder, session.WorktreeId, ["git", "rev-parse", "HEAD"], slotWorkdir, ct).ConfigureAwait(true);
        var headBefore = headBeforeRes.Ok ? headBeforeRes.Stdout.Trim() : string.Empty;

        if (!string.IsNullOrWhiteSpace(statusRes.Stdout))
        {
            var addRes = await slotPool.ExecAsync(holder, session.WorktreeId, ["git", "add", "-A"], slotWorkdir, ct).ConfigureAwait(true);
            if (!addRes.Ok)
            {
                return new InoWorktreeCommitResult(false, session.BranchName, string.Empty, [], string.Empty, false, null, addRes.Stderr);
            }

            var cleanMsg = commitMessage.Replace('\r', ' ').Replace('\n', ' ').Trim();
            var commitRes = await slotPool.ExecAsync(
                holder,
                session.WorktreeId,
                [
                    "git",
                    "-c", "user.name=Ino",
                    "-c", "user.email=ino@intochat.io",
                    "-c", "commit.gpgsign=false",
                    "commit", "--no-verify", "-m", cleanMsg,
                ],
                slotWorkdir,
                ct).ConfigureAwait(true);
            if (!commitRes.Ok)
            {
                return new InoWorktreeCommitResult(false, session.BranchName, string.Empty, [], string.Empty, false, null, commitRes.Stderr);
            }
        }
        else if (string.IsNullOrEmpty(headBefore))
        {
            return new InoWorktreeCommitResult(false, session.BranchName, string.Empty, [], string.Empty, false, null, "No modified files in orchestrated slot to commit.");
        }

        var headAfterRes = await slotPool.ExecAsync(holder, session.WorktreeId, ["git", "rev-parse", "HEAD"], slotWorkdir, ct).ConfigureAwait(true);
        var commitSha = headAfterRes.Ok ? headAfterRes.Stdout.Trim() : string.Empty;

        var filesRes = await slotPool.ExecAsync(holder, session.WorktreeId, ["git", "diff", "--name-only", "HEAD~1..HEAD"], slotWorkdir, ct).ConfigureAwait(true);
        var changedFiles = filesRes.Ok
            ? filesRes.Stdout.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            : [];

        var diffRes = await slotPool.ExecAsync(holder, session.WorktreeId, ["git", "diff", "--stat", "HEAD~1..HEAD"], slotWorkdir, ct).ConfigureAwait(true);
        var diffPreview = diffRes.Ok ? diffRes.Stdout.Trim() : string.Empty;

        var pushed = false;
        string? remoteRef = null;
        var detail = "Committed cleanly inside orchestrated slot.";

        if (pushToRemote)
        {
            var originRes = await slotPool.ExecAsync(holder, session.WorktreeId, ["git", "remote", "get-url", "origin"], slotWorkdir, ct).ConfigureAwait(true);
            if (!originRes.Ok || string.IsNullOrWhiteSpace(originRes.Stdout))
            {
                detail = "Committed in orchestrated slot; skipped remote push because slot has no 'origin' remote configured.";
            }
            else
            {
                remoteRef = $"refs/heads/{session.BranchName}";
                var pushRes = await slotPool.ExecAsync(
                    holder,
                    session.WorktreeId,
                    ["git", "push", "--porcelain", "--no-verify", "origin", $"{commitSha}:{remoteRef}"],
                    slotWorkdir,
                    ct).ConfigureAwait(true);
                if (!pushRes.Ok)
                {
                    return new InoWorktreeCommitResult(
                        false,
                        session.BranchName,
                        commitSha,
                        changedFiles,
                        diffPreview,
                        false,
                        remoteRef,
                        $"Commit {commitSha[..Math.Min(8, commitSha.Length)]} created in slot, but git push failed: {pushRes.Stderr}");
                }

                pushed = true;
                detail = $"Committed {commitSha[..Math.Min(8, commitSha.Length)]} in orchestrated slot and pushed '{session.BranchName}' to origin ({remoteRef}).";
            }
        }

        idleTracker?.Touch(holder, session.WorktreeId);

        var now = _clock.GetUtcNow();
        await Publish(new DevBoxGitChanged(
            Id.Key,
            pushed ? "commit-and-push" : "git-commit",
            session.BranchName,
            commitSha,
            session.WorktreeId,
            now)).ConfigureAwait(true);

        var commitWorkId = await TryBeginWorkAsync(
            $"commit:{session.WorktreeId}:{commitSha[..Math.Min(12, commitSha.Length)]}",
            $"Commit {session.BranchName}",
            total: 1,
            ct).ConfigureAwait(true);
        if (commitWorkId is not null && Context.ClassOf("ai.work") is not null)
        {
            try
            {
                var work = Brain.Get<IWork>(IWork.DefaultKey);
                await work.PublishEvent(
                    commitWorkId,
                    new WorkEvent.CodeChanged(
                        commitWorkId,
                        "ino.workbench",
                        "system/ino-workbench",
                        now,
                        changedFiles,
                        commitMessage.Trim(),
                        commitSha),
                    ct).ConfigureAwait(true);
                await work.Complete(commitWorkId, ct).ConfigureAwait(true);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                _logger.LogDebug(ex, "Optional IWork CodeChanged publication skipped for '{WorkId}'.", commitWorkId);
            }
        }

        return new InoWorktreeCommitResult(
            true,
            session.BranchName,
            commitSha,
            changedFiles,
            diffPreview,
            pushed,
            remoteRef,
            detail);
    }
}
