using IntoChat.OS.Modules.Apps.DevBox;

namespace IntoChat.OS.Sandbox.DevBox;

internal sealed class DevBoxGitOperations(TimeProvider clock, ILogger logger)
{
    private readonly DevBoxGitProcess _git = new(logger);

    public async Task<DevBoxAgentResponse> StatusAsync(string repoRoot, string targetRoot, CancellationToken ct)
    {
        string? branch = null;
        string? headSha = null;
        if (Directory.Exists(Path.Combine(targetRoot, ".git")) || File.Exists(Path.Combine(targetRoot, ".git")))
        {
            var branchRes = await _git.RunAsync(targetRoot, ["rev-parse", "--abbrev-ref", "HEAD"], ct: ct).ConfigureAwait(false);
            if (branchRes.ExitCode == 0)
            {
                branch = branchRes.Output.Trim();
            }

            var shaRes = await _git.RunAsync(targetRoot, ["rev-parse", "HEAD"], ct: ct).ConfigureAwait(false);
            if (shaRes.ExitCode == 0)
            {
                headSha = shaRes.Output.Trim();
            }
        }

        return new DevBoxAgentResponse(Ok: true, WorkspaceRoot: repoRoot, ActiveBranch: branch, HeadSha: headSha);
    }

    public async Task<DevBoxAgentResponse> GitInitAsync(string repoRoot, string defaultBranch, CancellationToken ct)
    {
        var branch = DevBoxWorkspacePaths.ValidateGitRef(defaultBranch);
        if (await TryInitRepoAsync(repoRoot, branch, ct).ConfigureAwait(false) is { } failure)
        {
            return failure;
        }

        await _git.EnsureAuthorAsync(repoRoot, ct).ConfigureAwait(false);
        _git.EnsureBuildExcludes(repoRoot);
        var headCheck = await _git.RunAsync(repoRoot, ["rev-parse", "--verify", "HEAD"], ct: ct).ConfigureAwait(false);
        if (headCheck.ExitCode != 0)
        {
            _ = await _git.RunAsync(repoRoot, ["commit", "--allow-empty", "-m", "chore: initialize repository"], ct: ct).ConfigureAwait(false);
            headCheck = await _git.RunAsync(repoRoot, ["rev-parse", "HEAD"], ct: ct).ConfigureAwait(false);
        }

        var headSha = headCheck.ExitCode == 0 ? headCheck.Output.Trim() : null;
        return new DevBoxAgentResponse(Ok: true, WorkspaceRoot: repoRoot, ActiveBranch: branch, HeadSha: headSha);
    }

    public async Task<DevBoxAgentResponse> GitCloneAsync(
        string repoRoot,
        string? repoSlugOrUrl,
        string? branch,
        string? gitToken,
        CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(repoSlugOrUrl))
        {
            throw new ArgumentException("Repository slug or URL is required.", nameof(repoSlugOrUrl));
        }

        var args = new List<string> { "clone" };
        if (!string.IsNullOrWhiteSpace(branch))
        {
            args.Add("--branch");
            args.Add(DevBoxWorkspacePaths.ValidateGitRef(branch));
        }

        args.Add(DevBoxWorkspacePaths.NormalizeRepoUrl(repoSlugOrUrl.Trim()));
        args.Add(".");
        var res = await _git.RunWithAskPassAsync(repoRoot, args, gitToken, 600, ct).ConfigureAwait(false);
        if (res.ExitCode != 0)
        {
            return new DevBoxAgentResponse(Ok: false, Error: res.Detail);
        }

        await _git.EnsureAuthorAsync(repoRoot, ct).ConfigureAwait(false);
        return await StatusAsync(repoRoot, repoRoot, ct).ConfigureAwait(false);
    }

    public async Task<DevBoxAgentResponse> ForkWorktreeAsync(string repoRoot, string? branchName, string baseRef, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(branchName))
        {
            throw new ArgumentException("Branch name is required.", nameof(branchName));
        }

        var safeBranch = DevBoxWorkspacePaths.ValidateGitRef(branchName);
        var safeBase = DevBoxWorkspacePaths.ValidateGitRef(baseRef);
        var wtId = $"wt-{DevBoxWorkspacePaths.SanitizeSegment(safeBranch)}-{Guid.NewGuid().ToString("N")[..6]}";
        var worktreesDir = DevBoxWorkspacePaths.ResolveUnderConfinement(repoRoot, ".worktrees");
        Directory.CreateDirectory(worktreesDir);
        var wtPath = DevBoxWorkspacePaths.ResolveUnderConfinement(worktreesDir, wtId);
        if (await AddWorktreeAsync(repoRoot, worktreesDir, wtPath, safeBranch, safeBase, ct).ConfigureAwait(false) is { } addError)
        {
            return addError;
        }

        var shaRes = await _git.RunAsync(wtPath, ["rev-parse", "HEAD"], ct: ct).ConfigureAwait(false);
        var baseSha = shaRes.ExitCode == 0 ? shaRes.Output.Trim() : string.Empty;
        var lease = new WorktreeLease(wtId, safeBranch, safeBase, baseSha, $".worktrees/{wtId}", clock.GetUtcNow());
        return new DevBoxAgentResponse(Ok: true, WorkspaceRoot: repoRoot, CreatedWorktree: lease, ActiveBranch: safeBranch, HeadSha: baseSha);
    }

    public async Task<DevBoxAgentResponse> GitDiffAsync(string targetRoot, CancellationToken ct)
    {
        var diff = await _git.RunAsync(targetRoot, ["diff", "HEAD"], ct: ct).ConfigureAwait(false);
        if (diff.ExitCode != 0)
        {
            diff = await _git.RunAsync(targetRoot, ["diff"], ct: ct).ConfigureAwait(false);
        }

        return diff.ExitCode == 0
            ? new DevBoxAgentResponse(Ok: true, Diff: DevBoxWorkspacePaths.Clip(diff.Output))
            : new DevBoxAgentResponse(Ok: false, Error: diff.Detail);
    }

    public async Task<DevBoxAgentResponse> GitCommitAsync(string targetRoot, string? message, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(message))
        {
            throw new ArgumentException("Commit message is required.", nameof(message));
        }

        await _git.EnsureAuthorAsync(targetRoot, ct).ConfigureAwait(false);
        var add = await _git.RunAsync(targetRoot, ["add", "-A"], ct: ct).ConfigureAwait(false);
        if (add.ExitCode != 0)
        {
            return new DevBoxAgentResponse(Ok: false, Error: add.Detail);
        }

        var commit = await _git.RunAsync(targetRoot, ["commit", "-m", message.Trim()], ct: ct).ConfigureAwait(false);
        if (commit.ExitCode != 0 && !commit.Detail.Contains("nothing to commit", StringComparison.OrdinalIgnoreCase))
        {
            return new DevBoxAgentResponse(Ok: false, Error: commit.Detail);
        }

        var sha = await _git.RunAsync(targetRoot, ["rev-parse", "HEAD"], ct: ct).ConfigureAwait(false);
        return sha.ExitCode == 0
            ? new DevBoxAgentResponse(Ok: true, CommitSha: sha.Output.Trim(), HeadSha: sha.Output.Trim())
            : new DevBoxAgentResponse(Ok: false, Error: sha.Detail);
    }

    public async Task<DevBoxAgentResponse> GitPushAsync(string targetRoot, string? branch, string? expectedCommitSha, string? gitToken, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(branch) || string.IsNullOrWhiteSpace(expectedCommitSha))
        {
            throw new ArgumentException("Branch and expectedCommitSha are required for GitPush.");
        }

        var safeBranch = DevBoxWorkspacePaths.ValidateGitRef(branch);
        var head = await _git.RunAsync(targetRoot, ["rev-parse", "HEAD"], ct: ct).ConfigureAwait(false);
        if (head.ExitCode != 0)
        {
            return new DevBoxAgentResponse(Ok: false, Error: head.Detail);
        }

        var actualSha = head.Output.Trim();
        if (!string.Equals(actualSha, expectedCommitSha.Trim(), StringComparison.OrdinalIgnoreCase))
        {
            return new DevBoxAgentResponse(Ok: false, Error: $"SHA mismatch before push: expected '{expectedCommitSha}', actual HEAD is '{actualSha}'.");
        }

        var push = await _git.RunWithAskPassAsync(targetRoot, ["push", "origin", $"HEAD:refs/heads/{safeBranch}"], gitToken, 300, ct).ConfigureAwait(false);
        return push.ExitCode == 0 ? new DevBoxAgentResponse(Ok: true, CommitSha: actualSha, ActiveBranch: safeBranch) : new DevBoxAgentResponse(Ok: false, Error: push.Detail);
    }

    private async Task<DevBoxAgentResponse?> TryInitRepoAsync(string repoRoot, string branch, CancellationToken ct)
    {
        var init = await _git.RunAsync(repoRoot, ["init", "-b", branch], ct: ct).ConfigureAwait(false);
        if (init.ExitCode == 0)
        {
            return null;
        }

        init = await _git.RunAsync(repoRoot, ["init"], ct: ct).ConfigureAwait(false);
        if (init.ExitCode != 0)
        {
            return new DevBoxAgentResponse(Ok: false, Error: init.Detail);
        }

        var checkout = await _git.RunAsync(repoRoot, ["checkout", "-B", branch], ct: ct).ConfigureAwait(false);
        return checkout.ExitCode == 0 ? null : new DevBoxAgentResponse(Ok: false, Error: checkout.Detail);
    }

    private async Task<DevBoxAgentResponse?> AddWorktreeAsync(string repoRoot, string worktreesDir, string wtPath, string safeBranch, string safeBase, CancellationToken ct)
    {
        var add = await _git.RunAsync(repoRoot, ["worktree", "add", "-b", safeBranch, wtPath, safeBase], ct: ct).ConfigureAwait(false);
        if (add.ExitCode == 0)
        {
            return null;
        }

        add = await _git.RunAsync(repoRoot, ["worktree", "add", wtPath, safeBranch], ct: ct).ConfigureAwait(false);
        if (add.ExitCode == 0)
        {
            return null;
        }

        await _git.ReleaseBranchWorktreeAsync(repoRoot, worktreesDir, safeBranch, ct).ConfigureAwait(false);
        add = await _git.RunAsync(repoRoot, ["worktree", "add", "-f", "-B", safeBranch, wtPath, safeBase], ct: ct).ConfigureAwait(false);
        return add.ExitCode == 0 ? null : new DevBoxAgentResponse(Ok: false, Error: add.Detail);
    }
}
