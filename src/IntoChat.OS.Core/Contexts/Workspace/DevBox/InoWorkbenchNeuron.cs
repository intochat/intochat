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

[GenerateSerializer, Alias("ino.workbench.state")]
[ExportableState]
internal sealed record InoWorkbenchState
{
    [Id(0)] public InoWorktreeSession[] Worktrees { get; init; } = [];
    [Id(1)] public string? DefaultRepositoryPath { get; init; }
}

[Neuron("ino.workbench")]
internal sealed partial class InoWorkbenchNeuron(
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
    private const int MaxGrainSubprocessSeconds = 100;
    private readonly TimeProvider _clock = clock ?? TimeProvider.System;
    private readonly ILogger _logger = (ILogger?)logger ?? NullLogger<InoWorkbenchNeuron>.Instance;
    private readonly BoundedCache<string, DevBoxCommandResult> _commandWorkResults = new(64);

    public async Task<InoWorktreeSession> PrepareWorktree(
        string goal,
        string? repositoryPath = null,
        string? baseRef = null,
        CancellationToken ct = default)
    {
        RequireOwnerOrTrustedInoCaller();
        ArgumentException.ThrowIfNullOrWhiteSpace(goal);

        if (await ShouldUseOrchestratedSlotAsync(ct).ConfigureAwait(true))
        {
            return await PrepareOrchestratedSlotWorktreeAsync(goal, repositoryPath, baseRef, ct).ConfigureAwait(true);
        }

        var repoRoot = ResolveRepositoryRoot(repositoryPath);
        var slug = SanitizeGoalSlug(goal);
        var shortId = Guid.NewGuid().ToString("N")[..6];
        var branchName = $"ino/{slug}-{shortId}";
        var worktreeId = $"wt-{slug}-{shortId}";

        var resolvedBaseRef = string.IsNullOrWhiteSpace(baseRef)
            ? await ReadCurrentBranchOrHeadAsync(repoRoot, ct).ConfigureAwait(true)
            : ValidateGitRef(baseRef);

        var baseShaRes = await RunGitAsync(repoRoot, ["rev-parse", "--verify", $"{resolvedBaseRef}^{{commit}}"], ct).ConfigureAwait(true);
        if (baseShaRes.ExitCode != 0)
        {
            throw new InvalidOperationException($"Could not resolve base ref '{resolvedBaseRef}' in '{repoRoot}': {baseShaRes.Error}");
        }
        var baseSha = baseShaRes.Output.Trim();

        var worktreesDir = ResolveWorktreesContainerDirectory(repoRoot);
        Directory.CreateDirectory(worktreesDir);
        var wtPath = PathConfinement.ResolveUnder(worktreesDir, worktreeId, refuseLinks: true);
        if (Directory.Exists(wtPath))
        {
            _ = await RunGitAsync(repoRoot, ["worktree", "remove", "--force", wtPath], ct).ConfigureAwait(true);
        }

        _ = await RunGitAsync(repoRoot, ["worktree", "prune"], ct).ConfigureAwait(true);
        var addRes = await RunGitAsync(repoRoot, ["worktree", "add", "--no-track", "-B", branchName, wtPath, baseSha], ct).ConfigureAwait(true);
        if (addRes.ExitCode != 0)
        {
            throw new InvalidOperationException($"Failed creating isolated worktree '{branchName}' at '{wtPath}': {addRes.Error}");
        }

        var originRes = await RunGitAsync(repoRoot, ["remote", "get-url", "origin"], ct).ConfigureAwait(true);
        var originUrl = originRes.ExitCode == 0 && !string.IsNullOrWhiteSpace(originRes.Output)
            ? StripUrlCredentials(originRes.Output.Trim())
            : null;

        var session = new InoWorktreeSession(
            WorktreeId: worktreeId,
            BranchName: branchName,
            BaseRef: resolvedBaseRef,
            BaseSha: baseSha,
            RepositoryPath: repoRoot,
            WorktreePath: wtPath,
            OriginUrl: originUrl);

        var updated = State.Worktrees
            .Where(w => !string.Equals(w.WorktreeId, worktreeId, StringComparison.OrdinalIgnoreCase))
            .Append(session)
            .ToArray();
        await Store(State with { Worktrees = updated, DefaultRepositoryPath = State.DefaultRepositoryPath ?? repoRoot }).ConfigureAwait(true);
        await Publish(new DevBoxGitChanged(
            Id.Key,
            "prepare-worktree",
            branchName,
            baseSha,
            worktreeId,
            _clock.GetUtcNow())).ConfigureAwait(true);
        return session;
    }

    [ReadOnlyCall]
    public Task<InoWorktreeSession[]> ListWorktrees(CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        RequireOwnerOrTrustedInoCaller();
        var alive = State.Worktrees.Where(static w => IsSlotSession(w) || Directory.Exists(w.WorktreePath)).ToArray();
        return Task.FromResult(alive);
    }

    public async Task<bool> CleanupWorktree(string worktreeId, CancellationToken ct = default)
    {
        RequireOwnerOrTrustedInoCaller();
        ArgumentException.ThrowIfNullOrWhiteSpace(worktreeId);

        var match = State.Worktrees.FirstOrDefault(w => string.Equals(w.WorktreeId, worktreeId.Trim(), StringComparison.OrdinalIgnoreCase));
        if (match is null)
        {
            return false;
        }

        if (IsSlotSession(match))
        {
            var holder = FormatBrainHolder();
            if (idleTracker is not null)
            {
                _ = await idleTracker.ReleaseSlotAsync(holder, match.WorktreeId, match.WorktreeId, ct).ConfigureAwait(true);
            }
            else if (slotPool is not null)
            {
                await slotPool.ReleaseAsync(holder, match.WorktreeId, ct).ConfigureAwait(true);
            }

            proxyBridge?.RevokeSlotProxyToken(match.WorktreeId);

            var remainingSlots = State.Worktrees
                .Where(w => !string.Equals(w.WorktreeId, match.WorktreeId, StringComparison.OrdinalIgnoreCase))
                .ToArray();
            await Store(State with { Worktrees = remainingSlots }).ConfigureAwait(true);
            return true;
        }

        if (Directory.Exists(match.RepositoryPath))
        {
            _ = await RunGitAsync(match.RepositoryPath, ["worktree", "remove", "--force", match.WorktreePath], ct).ConfigureAwait(true);
            _ = await RunGitAsync(match.RepositoryPath, ["worktree", "prune"], ct).ConfigureAwait(true);
        }

        if (Directory.Exists(match.WorktreePath))
        {
            try
            {
                Directory.Delete(match.WorktreePath, recursive: true);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                _logger.LogDebug(ex, "Best-effort worktree directory delete skipped for {Path}.", match.WorktreePath);
            }
        }

        var remaining = State.Worktrees
            .Where(w => !string.Equals(w.WorktreeId, match.WorktreeId, StringComparison.OrdinalIgnoreCase))
            .ToArray();
        await Store(State with { Worktrees = remaining }).ConfigureAwait(true);
        return true;
    }


    public async Task<InoWorktreeCommitResult> CommitAndPushWorktree(
        string worktreeId,
        string commitMessage,
        bool pushToRemote = true,
        CancellationToken ct = default)
    {
        RequireOwnerOrTrustedInoCaller();
        ArgumentException.ThrowIfNullOrWhiteSpace(worktreeId);
        ArgumentException.ThrowIfNullOrWhiteSpace(commitMessage);

        var session = RequireWorktreeSession(worktreeId);
        if (!session.BranchName.StartsWith("ino/", StringComparison.Ordinal))
        {
            throw new SecurityException($"Refusing to commit or push branch '{session.BranchName}': branch must start with 'ino/'.");
        }

        if (IsSlotSession(session))
        {
            return await CommitAndPushSlotWorktreeAsync(session, commitMessage, pushToRemote, ct).ConfigureAwait(true);
        }

        var dotGitPath = Path.Combine(session.WorktreePath, ".git");
        if (!File.Exists(dotGitPath) || (File.GetAttributes(dotGitPath) & (FileAttributes.Directory | FileAttributes.ReparsePoint)) != 0)
        {
            throw new SecurityException($"Worktree '{session.WorktreePath}' failed .git pointer integrity check.");
        }

        var statusRes = await RunGitAsync(session.WorktreePath, ["status", "--porcelain=v1", "-uall"], ct).ConfigureAwait(true);
        if (statusRes.ExitCode != 0)
        {
            return new InoWorktreeCommitResult(false, session.BranchName, "", [], "", false, null, statusRes.Error);
        }

        var headBeforeRes = await RunGitAsync(session.WorktreePath, ["rev-parse", "HEAD"], ct).ConfigureAwait(true);
        var headBefore = headBeforeRes.ExitCode == 0 ? headBeforeRes.Output.Trim() : "";

        if (!string.IsNullOrWhiteSpace(statusRes.Output))
        {
            var addRes = await RunGitAsync(session.WorktreePath, ["add", "-A"], ct).ConfigureAwait(true);
            if (addRes.ExitCode != 0)
            {
                return new InoWorktreeCommitResult(false, session.BranchName, "", [], "", false, null, addRes.Error);
            }

            var cleanMsg = commitMessage.Replace('\r', ' ').Replace('\n', ' ').Trim();
            var commitRes = await RunGitAsync(
                session.WorktreePath,
                [
                    "-c", "user.name=Ino",
                    "-c", "user.email=ino@intochat.io",
                    "-c", "commit.gpgsign=false",
                    "commit", "--no-verify", "-m", cleanMsg,
                ],
                ct).ConfigureAwait(true);
            if (commitRes.ExitCode != 0)
            {
                return new InoWorktreeCommitResult(false, session.BranchName, "", [], "", false, null, commitRes.Error);
            }
        }
        else if (string.Equals(headBefore, session.BaseSha, StringComparison.OrdinalIgnoreCase))
        {
            return new InoWorktreeCommitResult(false, session.BranchName, headBefore, [], "", false, null, "No modified files in worktree to commit.");
        }

        var headAfterRes = await RunGitAsync(session.WorktreePath, ["rev-parse", "HEAD"], ct).ConfigureAwait(true);
        var commitSha = headAfterRes.ExitCode == 0 ? headAfterRes.Output.Trim() : "";

        var filesRes = await RunGitAsync(session.WorktreePath, ["diff", "--name-only", $"{session.BaseSha}..{commitSha}"], ct).ConfigureAwait(true);
        var changedFiles = filesRes.ExitCode == 0
            ? filesRes.Output.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            : [];

        var diffRes = await RunGitAsync(session.WorktreePath, ["diff", "--stat", $"{session.BaseSha}..{commitSha}"], ct).ConfigureAwait(true);
        var diffPreview = diffRes.ExitCode == 0 ? diffRes.Output.Trim() : "";

        var pushed = false;
        string? remoteRef = null;
        string? detail = "Committed cleanly in isolated worktree.";

        if (pushToRemote)
        {
            if (string.IsNullOrWhiteSpace(session.OriginUrl))
            {
                detail = "Committed in worktree; skipped remote push because repository has no 'origin' remote configured.";
            }
            else
            {
                remoteRef = $"refs/heads/{session.BranchName}";
                var isLocalOrigin = IsLocalFilesystemRemote(session.OriginUrl);
                string[] pushArgs = isLocalOrigin
                    ? ["-c", "protocol.file.allow=always", "push", "--porcelain", "--no-verify", "origin", $"{commitSha}:{remoteRef}"]
                    : ["push", "--porcelain", "--no-verify", "origin", $"{commitSha}:{remoteRef}"];

                var pushRes = await RunGitAsync(session.WorktreePath, pushArgs, ct, timeoutSeconds: 180).ConfigureAwait(true);
                if (pushRes.ExitCode != 0)
                {
                    return new InoWorktreeCommitResult(
                        false,
                        session.BranchName,
                        commitSha,
                        changedFiles,
                        diffPreview,
                        false,
                        remoteRef,
                        $"Commit {commitSha[..Math.Min(8, commitSha.Length)]} created, but git push failed: {pushRes.Error}");
                }

                pushed = true;
                detail = $"Committed {commitSha[..Math.Min(8, commitSha.Length)]} and pushed '{session.BranchName}' to origin ({remoteRef}).";
            }
        }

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

    public async Task<InoDelegatedMissionResult> DelegateMission(
        string goal,
        string targetExperience = "software-engineering",
        string conversationId = "main",
        CancellationToken ct = default)
    {
        RequireOwnerOrTrustedInoCaller();
        ArgumentException.ThrowIfNullOrWhiteSpace(goal);

        var normalizedTarget = NormalizeTargetExperience(targetExperience);
        var cleanConvId = NormalizeConversationId(conversationId);
        var convId = ConversationId.TryParse(cleanConvId, out var parsed)
            ? parsed
            : ConversationId.Parse("main");
        var entryId = new EntryId($"delegated-{Guid.NewGuid():N}"[..22]);

        if (Context.ClassOf("behavior.host") is not null
            && services?.GetService<IDefaultBehaviorSeeder>() is { } seeder)
        {
            try
            {
                using var kernelScope = edge?.EnterKernel(Id.Brain);
                var host = Brain.Get<IBehaviorHost>(new NeuronId(Id.Brain, "behavior.host", IBehaviorHost.DefaultKey));
                Func<string, ISkill?>? skillResolver = Context.ClassOf("workspace.skill") is not null
                    ? skillId => Brain.Get<ISkill>(new NeuronId(Id.Brain, "workspace.skill", IScriptCursor.Name(skillId)))
                    : null;
                await seeder.EnsureMountedAsync(host, ct, skillResolver).ConfigureAwait(true);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                _logger.LogDebug(ex, "Best-effort shipped behavior seeding skipped during DelegateMission.");
            }
        }

        await Publish(new ExperienceRequestRouted(convId, entryId, normalizedTarget, goal.Trim())).ConfigureAwait(true);

        return new InoDelegatedMissionResult(
            true,
            normalizedTarget,
            convId.Value,
            entryId.Value,
            $"Delegated mission to @{normalizedTarget} on conversation '{convId.Value}'.");
    }
}

internal static class InoWorkbenchBackgroundWorkRunner
{
    public static Task Launch(
        ILocalDevBoxExecutor localExecutor,
        EdgeAuthority? edge,
        Caller? capturedCaller,
        IWork workProxy,
        BoundedCache<string, DevBoxCommandResult> resultCache,
        ILogger logger,
        string workId,
        string brainId,
        string workspaceRoot,
        string executable,
        string[] args,
        string? workingSubdir,
        int clampedTimeout)
        => Task.Run(async () =>
        {
            try
            {
                var resp = await localExecutor.ExecuteAsync(
                    new DevBoxAgentRequest(
                        workId,
                        brainId,
                        "ino-wb",
                        "exec",
                        WorkspaceRoot: workspaceRoot,
                        Executable: executable,
                        Args: args,
                        WorkingSubdir: workingSubdir,
                        TimeoutSeconds: clampedTimeout),
                    CancellationToken.None).ConfigureAwait(false);

                var res = resp.CommandResult ?? new DevBoxCommandResult(resp.Ok ? 0 : 1, string.Empty, resp.Error ?? string.Empty, 0);
                resultCache.Set(workId, res);

                using var scope = edge is not null && capturedCaller is not null ? edge.Enter(capturedCaller) : null;
                if (resp.Ok && res.ExitCode == 0 && !res.TimedOut)
                {
                    await workProxy.Advance(workId, 1, 1, CancellationToken.None).ConfigureAwait(false);
                    await workProxy.Complete(workId, CancellationToken.None).ConfigureAwait(false);
                }
                else
                {
                    var err = res.TimedOut
                        ? $"Timed out after {clampedTimeout}s."
                        : (!string.IsNullOrWhiteSpace(resp.Error) ? resp.Error : $"Command exited with code {res.ExitCode}.");
                    await workProxy.Fail(workId, err, CancellationToken.None).ConfigureAwait(false);
                }
            }
            catch (Exception ex)
            {
                logger.LogDebug(ex, "Background StartCommandWork '{WorkId}' faulted.", workId);
                try
                {
                    using var scope = edge is not null && capturedCaller is not null ? edge.Enter(capturedCaller) : null;
                    await workProxy.Fail(workId, ex.Message, CancellationToken.None).ConfigureAwait(false);
                }
                catch (Exception inner)
                {
                    logger.LogDebug(inner, "Recording StartCommandWork failure skipped for '{WorkId}'.", workId);
                }
            }
        }, CancellationToken.None);
}
