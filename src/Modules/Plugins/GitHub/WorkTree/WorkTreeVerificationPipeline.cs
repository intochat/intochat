using System.Security;

namespace IntoChat.OS.Modules.Microsoft.GitHub.WorkTree;

internal sealed class WorkTreeVerificationPipeline(
    WorkTreeOptions options,
    GitCommandRunner git,
    SandboxVolumeHost volumes,
    WorkTreeGitInspector inspector)
{
    public async Task<ChangeSet> VerifyAndCommitAsync(WorkTreeLease lease, string commitMessage, CancellationToken ct)
    {
        await WorkTreeGitGuards.VerifyTripleGitLockAsync(lease, ct).ConfigureAwait(false);
        var currentHead = await ReadHeadShaAsync(lease, "read worktree HEAD", ct).ConfigureAwait(false);
        var rawChangedPaths = await ReadPorcelainPathsAsync(lease, ct).ConfigureAwait(false);
        var baseSha = CommitSha.Parse(lease.BaseCommitSha);

        if (rawChangedPaths.Count == 0 && currentHead != baseSha)
        {
            await inspector.EnsureSingleCommitAheadAsync(lease, currentHead, ct).ConfigureAwait(false);
            var existingRaw = await ListCommittedFilesAsync(lease, baseSha, currentHead, "list committed files", ct).ConfigureAwait(false);
            var verifiedExisting = ResolvePolicy(lease).Enforce(lease.TreePath, existingRaw);
            await git.VerifyCSharpFormattingAsync(lease.TreePath, verifiedExisting, ct).ConfigureAwait(false);
            return ChangeSet.FromDiff(currentHead, verifiedExisting, await inspector.RenderUnifiedDiffAsync(lease, currentHead, ct).ConfigureAwait(false));
        }

        if (currentHead != baseSha) { throw new SecurityException($"Worktree HEAD ('{currentHead.Value}') diverged from base commit ('{baseSha.Value}') before host commit."); }
        if (rawChangedPaths.Count == 0) { throw new InvalidOperationException("Coder produced zero file modifications in the worktree."); }

        var changedPaths = ResolvePolicy(lease).Enforce(lease.TreePath, rawChangedPaths);
        await StageVerifyAndCommitAsync(lease, changedPaths, commitMessage, amend: false, ct).ConfigureAwait(false);
        var commitSha = await FinishCommitVerificationAsync(lease, ct).ConfigureAwait(false);
        return ChangeSet.FromDiff(commitSha, changedPaths, await inspector.RenderUnifiedDiffAsync(lease, commitSha, ct).ConfigureAwait(false));
    }

    public async Task<ChangeSet> VerifyAndAmendAsync(WorkTreeLease lease, CommitSha expectedPreviousHead, string commitMessage, CancellationToken ct)
    {
        await WorkTreeGitGuards.VerifyTripleGitLockAsync(lease, ct).ConfigureAwait(false);
        var currentHead = await ReadHeadShaAsync(lease, "read worktree HEAD", ct).ConfigureAwait(false);
        if (currentHead != expectedPreviousHead)
        {
            throw new SecurityException($"Worktree HEAD ('{currentHead.Value}') does not match expected prior host commit ('{expectedPreviousHead.Value}').");
        }

        await inspector.EnsureSingleCommitAheadAsync(lease, currentHead, ct).ConfigureAwait(false);
        var baseSha = CommitSha.Parse(lease.BaseCommitSha);
        var rawChangedPaths = await ReadPorcelainPathsAsync(lease, ct).ConfigureAwait(false);
        var existingRaw = await ListCommittedFilesAsync(lease, baseSha, currentHead, "list committed files", ct).ConfigureAwait(false);
        var policy = ResolvePolicy(lease);
        if (rawChangedPaths.Count == 0)
        {
            var verifiedExisting = policy.Enforce(lease.TreePath, existingRaw);
            await git.VerifyCSharpFormattingAsync(lease.TreePath, verifiedExisting, ct).ConfigureAwait(false);
            return ChangeSet.FromDiff(currentHead, verifiedExisting, await inspector.RenderUnifiedDiffAsync(lease, currentHead, ct).ConfigureAwait(false));
        }

        _ = policy.Enforce(lease.TreePath, [.. existingRaw.Concat(rawChangedPaths).Distinct(StringComparer.OrdinalIgnoreCase)]);
        var dirtyPaths = policy.Enforce(lease.TreePath, rawChangedPaths);
        await StageVerifyAndCommitAsync(lease, dirtyPaths, commitMessage, amend: true, ct).ConfigureAwait(false);
        var commitSha = await FinishCommitVerificationAsync(lease, ct).ConfigureAwait(false);
        var finalPaths = policy.Enforce(lease.TreePath, await ListCommittedFilesAsync(lease, baseSha, commitSha, "list amended committed files", ct).ConfigureAwait(false));
        return ChangeSet.FromDiff(commitSha, finalPaths, await inspector.RenderUnifiedDiffAsync(lease, commitSha, ct).ConfigureAwait(false));
    }

    private async Task StageVerifyAndCommitAsync(WorkTreeLease lease, IReadOnlyList<RepoPath> paths, string commitMessage, bool amend, CancellationToken ct)
    {
        await git.VerifyCSharpFormattingAsync(lease.TreePath, paths, ct).ConfigureAwait(false);
        var pathArgs = paths.Select(static p => p.Value).ToArray();
        GitCommandRunner.EnsureSuccess(await git.RunLockedGitAsync(lease, false, ct, ["add", "-A", "--", .. pathArgs]).ConfigureAwait(false), amend ? "stage repaired files" : "stage validated files");
        var lsStage = await git.RunLockedGitAsync(lease, false, ct, ["ls-files", "--stage", "-z", "--", .. pathArgs]).ConfigureAwait(false);
        GitCommandRunner.EnsureSuccess(lsStage, "verify staged git index modes");
        WorkTreeGitDiffParser.VerifyIndexModes(lsStage.StdOut);

        var cleanMessage = ChangePolicy.SanitizeCommitText(commitMessage);
        if (cleanMessage.Length == 0) { cleanMessage = "chore(ino): automated change"; }
        string[] commitArgs = amend
            ? ["-c", $"user.name={WorkTreeService.AuthorName}", "-c", $"user.email={WorkTreeService.AuthorEmail}", "-c", "commit.gpgsign=false", "commit", "--amend", "--no-verify", "-m", cleanMessage]
            : ["-c", $"user.name={WorkTreeService.AuthorName}", "-c", $"user.email={WorkTreeService.AuthorEmail}", "-c", "commit.gpgsign=false", "commit", "--no-verify", "-m", cleanMessage];
        GitCommandRunner.EnsureSuccess(await git.RunLockedGitAsync(lease, false, ct, commitArgs).ConfigureAwait(false), amend ? "amend single worktree commit" : "create single worktree commit");
    }

    private async Task<CommitSha> FinishCommitVerificationAsync(WorkTreeLease lease, CancellationToken ct)
    {
        await WorkTreeGitGuards.VerifyTripleGitLockAsync(lease, ct).ConfigureAwait(false);
        var commitSha = await ReadHeadShaAsync(lease, "read committed SHA", ct).ConfigureAwait(false);
        await inspector.EnsureSingleCommitAheadAsync(lease, commitSha, ct).ConfigureAwait(false);
        return commitSha;
    }

    public async Task<string> PushAsync(WorkTreeLease lease, CommitSha approvedSha, CancellationToken ct)
    {
        var branch = RequireFeatureBranch(lease.BranchName, "push");
        var originUrl = await inspector.TryGetOriginUrlAsync(lease.SourceRepoPath, ct).ConfigureAwait(false);
        if (string.IsNullOrWhiteSpace(originUrl)) { throw new InvalidOperationException($"Repository '{lease.RepositoryId}' has no 'origin' remote configured."); }
        var pushUrl = WorkTreeGitGuards.WithoutCredentials(await inspector.TryGetOriginUrlAsync(lease.SourceRepoPath, ct, push: true).ConfigureAwait(false));
        if (lease.OriginUrl is { } approvedUrl && !string.Equals(approvedUrl, pushUrl, StringComparison.Ordinal))
        {
            throw new SecurityException($"Refusing to push: origin now pushes to '{pushUrl}', but the approval showed '{approvedUrl}'.");
        }

        var allowLocalFileTransport = WorkTreeGitDiffParser.IsLocalFilesystemRemote(originUrl);
        var targetRef = branch.RemoteRef;
        var remoteCheck = await git.RunSourceGitAsync(lease.SourceRepoPath, allowLocalFileTransport, ct, "ls-remote", "--heads", "origin", branch.Value).ConfigureAwait(false);
        if (remoteCheck.ExitCode == 0 && WorkTreeGitDiffParser.TryParseLsRemoteSha(remoteCheck.StdOut, targetRef, out var remoteSha))
        {
            if (remoteSha == approvedSha) { return targetRef; }
            throw new SecurityException($"Refusing to overwrite remote branch '{targetRef}': origin already points to '{remoteSha.Value}', expected '{approvedSha.Value}'.");
        }

        await VerifyCleanApprovedHeadAsync(lease, approvedSha, "push", ct).ConfigureAwait(false);
        await inspector.EnsureSingleCommitAheadAsync(lease, approvedSha, ct).ConfigureAwait(false);
        await inspector.EnsureSingleUnpushedCommitAgainstOriginAsync(lease, approvedSha, ct).ConfigureAwait(false);
        GitCommandRunner.EnsureSuccess(
            await git.RunLockedGitAsync(lease, allowLocalFileTransport, ct, "push", "--porcelain", "--no-verify", "origin", $"{approvedSha.Value}:{targetRef}").ConfigureAwait(false),
            $"push '{approvedSha.Value}:{targetRef}' to origin");
        return targetRef;
    }

    public async Task<string?> CreateDraftPullRequestAsync(WorkTreeLease lease, string prTitle, string prBody, CancellationToken ct)
    {
        var githubRepo = lease.GitHubRepo ?? GitHubRemoteParser.ParseOwnerRepo(await inspector.TryGetOriginUrlAsync(lease.SourceRepoPath, ct).ConfigureAwait(false));
        if (string.IsNullOrWhiteSpace(githubRepo)) { return null; }
        var branch = BranchName.Parse(lease.BranchName);
        var baseBranch = BranchName.Parse(lease.BaseBranch);
        var cleanTitle = ChangePolicy.SanitizeCommitText(prTitle);
        if (cleanTitle.Length == 0) { cleanTitle = "Automated change"; }

        var existingResult = await git.RunGhFromEmptyDirAsync(ct, "pr", "list", "--repo", githubRepo, "--head", branch.Value, "--state", "all", "--json", "url", "--limit", "1").ConfigureAwait(false);
        if (existingResult.ExitCode == 0 && WorkTreeGitDiffParser.TryExtractExistingPrUrl(existingResult.StdOut) is { } existingUrl) { return existingUrl; }

        var createResult = await git.RunGhFromEmptyDirAsync(ct, "pr", "create", "--draft", "--repo", githubRepo, "--head", branch.Value, "--base", baseBranch.Value, "--title", cleanTitle, "--body", prBody ?? string.Empty).ConfigureAwait(false);
        GitCommandRunner.EnsureSuccess(createResult, $"create draft PR on '{githubRepo}'");
        return createResult.StdOut.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .LastOrDefault(static line => line.StartsWith("https://", StringComparison.OrdinalIgnoreCase)) ?? createResult.StdOut.Trim();
    }

    public async Task<CommitSha> MergeLocalAsync(WorkTreeLease lease, CommitSha approvedSha, string targetBranch, CancellationToken ct)
    {
        _ = RequireFeatureBranch(lease.BranchName, "merge");
        var parsedTarget = BranchName.Parse(targetBranch);
        await VerifyCleanApprovedHeadAsync(lease, approvedSha, "local merge", ct).ConfigureAwait(false);
        var gate = volumes.GateFor(lease.SourceRepoPath);
        await gate.WaitAsync(ct).ConfigureAwait(false);
        try { return await FastForwardTargetBranchAsync(lease.SourceRepoPath, parsedTarget, approvedSha, ct).ConfigureAwait(false); }
        finally { gate.Release(); }
    }

    private async Task<CommitSha> FastForwardTargetBranchAsync(string sourceRepoPath, BranchName target, CommitSha approvedSha, CancellationToken ct)
    {
        var targetRef = $"refs/heads/{target.Value}";
        var oldTargetResult = await git.RunSourceGitAsync(sourceRepoPath, false, ct, "rev-parse", "--verify", $"{targetRef}^{{commit}}").ConfigureAwait(false);
        GitCommandRunner.EnsureSuccess(oldTargetResult, $"resolve local target branch '{target.Value}'");
        var oldTargetSha = CommitSha.Parse(oldTargetResult.StdOut);
        if (oldTargetSha == approvedSha) { return approvedSha; }

        var ancestorCheck = await git.RunSourceGitAsync(sourceRepoPath, false, ct, "merge-base", "--is-ancestor", oldTargetSha.Value, approvedSha.Value).ConfigureAwait(false);
        if (ancestorCheck.ExitCode != 0)
        {
            throw new InvalidOperationException($"Refusing non-fast-forward local merge: target branch '{target.Value}' ('{oldTargetSha.Value}') is not an ancestor of '{approvedSha.Value}'.");
        }

        var currentBranchResult = await git.RunSourceGitAsync(sourceRepoPath, false, ct, "symbolic-ref", "-q", "HEAD").ConfigureAwait(false);
        var currentHeadRef = currentBranchResult.ExitCode == 0 ? currentBranchResult.StdOut.Trim() : string.Empty;
        if (string.Equals(currentHeadRef, targetRef, StringComparison.Ordinal))
        {
            GitCommandRunner.EnsureSuccess(await git.RunSourceGitAsync(sourceRepoPath, false, ct, "merge", "--ff-only", approvedSha.Value).ConfigureAwait(false), $"fast-forward checked-out branch '{target.Value}' to '{approvedSha.Value}'");
        }
        else
        {
            GitCommandRunner.EnsureSuccess(await git.RunSourceGitAsync(sourceRepoPath, false, ct, "update-ref", targetRef, approvedSha.Value, oldTargetSha.Value).ConfigureAwait(false), $"fast-forward branch '{target.Value}' to '{approvedSha.Value}'");
        }
        return approvedSha;
    }

    private async Task VerifyCleanApprovedHeadAsync(WorkTreeLease lease, CommitSha approvedSha, string op, CancellationToken ct)
    {
        await WorkTreeGitGuards.VerifyTripleGitLockAsync(lease, ct).ConfigureAwait(false);
        var headSha = await ReadHeadShaAsync(lease, $"verify HEAD before {op}", ct).ConfigureAwait(false);
        if (headSha != approvedSha) { throw new SecurityException($"Approved commit SHA mismatch: person approved '{approvedSha.Value}', but worktree HEAD is '{headSha.Value}'."); }
        var dirtyCheck = await git.RunLockedGitAsync(lease, false, ct, "status", "--porcelain=v1", "-z", "-uall").ConfigureAwait(false);
        GitCommandRunner.EnsureSuccess(dirtyCheck, $"verify clean worktree before {op}");
        if (!string.IsNullOrEmpty(dirtyCheck.StdOut)) { throw new SecurityException($"Refusing to {op}: worktree contains uncommitted modifications after commit verification."); }
    }

    private async Task<CommitSha> ReadHeadShaAsync(WorkTreeLease lease, string action, CancellationToken ct)
    {
        var headResult = await git.RunLockedGitAsync(lease, false, ct, "rev-parse", "--verify", "HEAD").ConfigureAwait(false);
        GitCommandRunner.EnsureSuccess(headResult, action);
        return CommitSha.Parse(headResult.StdOut);
    }

    private async Task<IReadOnlyList<string>> ReadPorcelainPathsAsync(WorkTreeLease lease, CancellationToken ct)
    {
        var statusResult = await git.RunLockedGitAsync(lease, false, ct, "status", "-z", "--porcelain=v1", "--no-renames", "-uall").ConfigureAwait(false);
        GitCommandRunner.EnsureSuccess(statusResult, "inspect worktree status");
        return WorkTreeGitDiffParser.ParsePorcelainZPaths(statusResult.StdOut);
    }

    private async Task<string[]> ListCommittedFilesAsync(WorkTreeLease lease, CommitSha baseSha, CommitSha headSha, string action, CancellationToken ct)
    {
        var filesResult = await git.RunLockedGitAsync(lease, false, ct, "diff", "--name-only", "-z", "--no-renames", $"{baseSha.Value}..{headSha.Value}").ConfigureAwait(false);
        GitCommandRunner.EnsureSuccess(filesResult, action);
        return filesResult.StdOut.Split('\0', StringSplitOptions.RemoveEmptyEntries);
    }

    private static BranchName RequireFeatureBranch(string rawBranch, string op)
    {
        var branch = BranchName.Parse(rawBranch);
        return branch.IsFeatureBranch ? branch : throw new SecurityException($"Refusing to {op} branch '{branch.Value}': branch name must start with 'ino/'.");
    }

    private ChangePolicy ResolvePolicy(WorkTreeLease lease)
        => ReferenceEquals(options.Policy, ChangePolicy.Default) ? ChangePolicy.ForRepository(lease.RepositoryId) : options.Policy;
}
