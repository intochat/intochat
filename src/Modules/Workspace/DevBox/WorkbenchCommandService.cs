using System.Security;
using System.Security.Cryptography;
using System.Text;
using DigitalBrain.Capabilities.Storage.Confinement;
using IntoChat.OS.Host.Execution;
using IntoChat.OS.Modules.Apps.DevBox;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;

namespace IntoChat.OS.Modules.Workspace.DevBox;

internal sealed class WorkbenchCommandService(
    IProcessRunner processes,
    IConfiguration? configuration,
    TimeProvider clock,
    ILogger? logger)
{
    public const int MaxGrainSubprocessSeconds = 100;

    public async Task<InoWorktreeSession> PrepareLocalWorktreeAsync(
        string goal, string? repositoryPath, string? baseRef, string? defaultRepoPath, CancellationToken ct)
    {
        var repoRoot = ResolveRepositoryRoot(repositoryPath, defaultRepoPath);
        var slug = WorkbenchTextAndGitHelpers.SanitizeGoalSlug(goal);
        var shortId = Guid.NewGuid().ToString("N")[..6];
        var branchName = $"ino/{slug}-{shortId}";
        var worktreeId = $"wt-{slug}-{shortId}";
        var resolvedBase = string.IsNullOrWhiteSpace(baseRef) ? await ReadCurrentBranchOrHeadAsync(repoRoot, ct).ConfigureAwait(false) : WorkbenchTextAndGitHelpers.ValidateGitRef(baseRef);
        var baseShaRes = await RunGitAsync(repoRoot, ["rev-parse", "--verify", $"{resolvedBase}^{{commit}}"], ct).ConfigureAwait(false);
        if (baseShaRes.ExitCode != 0)
        { throw new InvalidOperationException($"Could not resolve base ref '{resolvedBase}' in '{repoRoot}': {baseShaRes.Error}"); }
        var baseSha = baseShaRes.Output.Trim();
        var wtPath = await CreateLocalWorktreeDirAsync(repoRoot, worktreeId, branchName, baseSha, ct).ConfigureAwait(false);
        var originRes = await RunGitAsync(repoRoot, ["remote", "get-url", "origin"], ct).ConfigureAwait(false);
        var originUrl = originRes.ExitCode == 0 && !string.IsNullOrWhiteSpace(originRes.Output) ? WorkbenchTextAndGitHelpers.StripUrlCredentials(originRes.Output.Trim()) : null;
        return new InoWorktreeSession(worktreeId, branchName, resolvedBase, baseSha, repoRoot, wtPath, originUrl);
    }

    private async Task<string> CreateLocalWorktreeDirAsync(string repoRoot, string worktreeId, string branchName, string baseSha, CancellationToken ct)
    {
        var worktreesDir = ResolveWorktreesContainerDirectory(repoRoot);
        Directory.CreateDirectory(worktreesDir);
        var wtPath = PathConfinement.ResolveUnder(worktreesDir, worktreeId, refuseLinks: true);
        if (Directory.Exists(wtPath)) { _ = await RunGitAsync(repoRoot, ["worktree", "remove", "--force", wtPath], ct).ConfigureAwait(false); }
        _ = await RunGitAsync(repoRoot, ["worktree", "prune"], ct).ConfigureAwait(false);
        var addRes = await RunGitAsync(repoRoot, ["worktree", "add", "--no-track", "-B", branchName, wtPath, baseSha], ct).ConfigureAwait(false);
        return addRes.ExitCode == 0 ? wtPath : throw new InvalidOperationException($"Failed creating isolated worktree '{branchName}' at '{wtPath}': {addRes.Error}");
    }

    public async Task CleanupLocalWorktreeAsync(InoWorktreeSession match, CancellationToken ct)
    {
        if (Directory.Exists(match.RepositoryPath))
        {
            _ = await RunGitAsync(match.RepositoryPath, ["worktree", "remove", "--force", match.WorktreePath], ct).ConfigureAwait(false);
            _ = await RunGitAsync(match.RepositoryPath, ["worktree", "prune"], ct).ConfigureAwait(false);
        }
        if (Directory.Exists(match.WorktreePath))
        {
            try { Directory.Delete(match.WorktreePath, recursive: true); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            { logger?.LogDebug(ex, "Best-effort worktree directory delete skipped for {Path}.", match.WorktreePath); }
        }
    }

    public async Task<InoWorktreeCommitResult> CommitAndPushLocalAsync(
        InoWorktreeSession session, string commitMessage, bool pushToRemote, CancellationToken ct)
    {
        var dotGitPath = Path.Combine(session.WorktreePath, ".git");
        if (!File.Exists(dotGitPath) || (File.GetAttributes(dotGitPath) & (FileAttributes.Directory | FileAttributes.ReparsePoint)) != 0)
        { throw new SecurityException($"Worktree '{session.WorktreePath}' failed .git pointer integrity check."); }
        var commitErr = await CommitLocalChangesAsync(session, commitMessage, ct).ConfigureAwait(false);
        if (commitErr is not null) { return commitErr; }
        var commitSha = (await RunGitAsync(session.WorktreePath, ["rev-parse", "HEAD"], ct).ConfigureAwait(false)).Output.Trim();
        var filesRes = await RunGitAsync(session.WorktreePath, ["diff", "--name-only", $"{session.BaseSha}..{commitSha}"], ct).ConfigureAwait(false);
        var changedFiles = filesRes.ExitCode == 0 ? filesRes.Output.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries) : [];
        var diffRes = await RunGitAsync(session.WorktreePath, ["diff", "--stat", $"{session.BaseSha}..{commitSha}"], ct).ConfigureAwait(false);
        var diffPreview = diffRes.ExitCode == 0 ? diffRes.Output.Trim() : string.Empty;
        return !pushToRemote
            ? new InoWorktreeCommitResult(true, session.BranchName, commitSha, changedFiles, diffPreview, false, null, "Committed cleanly in isolated worktree.")
            : await PushLocalBranchAsync(session, commitSha, changedFiles, diffPreview, ct).ConfigureAwait(false);
    }

    private async Task<InoWorktreeCommitResult?> CommitLocalChangesAsync(InoWorktreeSession session, string commitMessage, CancellationToken ct)
    {
        var statusRes = await RunGitAsync(session.WorktreePath, ["status", "--porcelain=v1", "-uall"], ct).ConfigureAwait(false);
        if (statusRes.ExitCode != 0) { return new(false, session.BranchName, "", [], "", false, null, statusRes.Error); }
        var headBefore = (await RunGitAsync(session.WorktreePath, ["rev-parse", "HEAD"], ct).ConfigureAwait(false)).Output.Trim();
        if (!string.IsNullOrWhiteSpace(statusRes.Output))
        {
            var addRes = await RunGitAsync(session.WorktreePath, ["add", "-A"], ct).ConfigureAwait(false);
            if (addRes.ExitCode != 0) { return new(false, session.BranchName, "", [], "", false, null, addRes.Error); }
            var msg = commitMessage.Replace('\r', ' ').Replace('\n', ' ').Trim();
            var cRes = await RunGitAsync(session.WorktreePath, ["-c", "user.name=Ino", "-c", "user.email=ino@intochat.io", "-c", "commit.gpgsign=false", "commit", "--no-verify", "-m", msg], ct).ConfigureAwait(false);
            if (cRes.ExitCode != 0) { return new(false, session.BranchName, "", [], "", false, null, cRes.Error); }
        }
        else if (string.Equals(headBefore, session.BaseSha, StringComparison.OrdinalIgnoreCase))
        { return new(false, session.BranchName, headBefore, [], "", false, null, "No modified files in worktree to commit."); }
        return null;
    }

    private async Task<InoWorktreeCommitResult> PushLocalBranchAsync(
        InoWorktreeSession session, string commitSha, string[] changedFiles, string diffPreview, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(session.OriginUrl))
        { return new(true, session.BranchName, commitSha, changedFiles, diffPreview, false, null, "Committed in worktree; skipped remote push because repository has no 'origin' remote configured."); }
        var remoteRef = $"refs/heads/{session.BranchName}";
        string[] args = WorkbenchTextAndGitHelpers.IsLocalFilesystemRemote(session.OriginUrl)
            ? ["-c", "protocol.file.allow=always", "push", "--porcelain", "--no-verify", "origin", $"{commitSha}:{remoteRef}"]
            : ["push", "--porcelain", "--no-verify", "origin", $"{commitSha}:{remoteRef}"];
        var pushRes = await RunGitAsync(session.WorktreePath, args, ct, 180).ConfigureAwait(false);
        return pushRes.ExitCode != 0
            ? new(false, session.BranchName, commitSha, changedFiles, diffPreview, false, remoteRef, $"Commit {commitSha[..Math.Min(8, commitSha.Length)]} created, but git push failed: {pushRes.Error}")
            : new(true, session.BranchName, commitSha, changedFiles, diffPreview, true, remoteRef, $"Committed {commitSha[..Math.Min(8, commitSha.Length)]} and pushed '{session.BranchName}' to origin ({remoteRef}).");
    }

    public Task<InoDartDiagnostic[]> DartAnalyzeAsync(string root, string subDirectory, CancellationToken ct)
        => WorkbenchTextAndGitHelpers.DartAnalyzeAsync(RunProcessAsync, root, subDirectory, ct);

    public string ResolveTargetDirectory(InoWorktreeSession[] worktrees, string? defaultRepoPath, string? worktreeId, bool requireMutation)
    {
        if (string.IsNullOrWhiteSpace(worktreeId))
        {
            if (requireMutation) { throw new InvalidOperationException("Direct edits to the user's active checkout are blocked. Call PrepareWorktree first and pass its worktreeId."); }
            return ResolveRepositoryRoot(null, defaultRepoPath);
        }
        var trimmed = worktreeId.Trim();
        var match = worktrees.FirstOrDefault(w => string.Equals(w.WorktreeId, trimmed, StringComparison.OrdinalIgnoreCase) || string.Equals(w.BranchName, trimmed, StringComparison.OrdinalIgnoreCase))
            ?? throw new KeyNotFoundException($"Unknown worktreeId '{worktreeId}'. Call PrepareWorktree first.");
        return match.WorktreePath;
    }

    public string ResolveRepositoryRoot(string? explicitPath, string? defaultRepoPath)
    {
        if (!string.IsNullOrWhiteSpace(explicitPath))
        {
            var full = Path.GetFullPath(explicitPath.Trim());
            return Directory.Exists(full) ? full : throw new DirectoryNotFoundException($"Repository path '{full}' does not exist.");
        }
        if (!string.IsNullOrWhiteSpace(defaultRepoPath) && Directory.Exists(defaultRepoPath)) { return defaultRepoPath; }
        var configured = configuration?["IntoChatOS:Repositories:os"] ?? Environment.GetEnvironmentVariable("IntoChatOS__Repositories__os");
        if (!string.IsNullOrWhiteSpace(configured) && Directory.Exists(configured)) { return Path.GetFullPath(configured); }
        for (var cwd = new DirectoryInfo(Environment.CurrentDirectory); cwd is not null; cwd = cwd.Parent)
        {
            if (Directory.Exists(Path.Combine(cwd.FullName, ".git")) || File.Exists(Path.Combine(cwd.FullName, ".git"))) { return cwd.FullName; }
        }
        throw new InvalidOperationException("No local Git repository checkout was found. Pass repositoryPath explicitly.");
    }

    private string ResolveWorktreesContainerDirectory(string repoRoot)
    {
        var home = configuration?["IntoChatOS:Home"] ?? Environment.GetEnvironmentVariable("IntoChatOS__Home");
        if (string.IsNullOrWhiteSpace(home)) { home = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".intochat-aspire"); }
        var repoHash = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(Path.GetFullPath(repoRoot))))[..8];
        var repoName = WorkbenchTextAndGitHelpers.SanitizeGoalSlug(Path.GetFileName(repoRoot.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)));
        return Path.GetFullPath(Path.Combine(home, "ino-worktrees", $"{repoName}-{repoHash}"));
    }

    private async Task<string> ReadCurrentBranchOrHeadAsync(string repoRoot, CancellationToken ct)
    {
        var r = await RunGitAsync(repoRoot, ["rev-parse", "--abbrev-ref", "HEAD"], ct).ConfigureAwait(false);
        return r.ExitCode == 0 && r.Output.Trim() is { Length: > 0 } b && b != "HEAD" ? b : "HEAD";
    }

    public async Task<InoWorktreeMergeResult> MergeAndCleanupLocalAsync(InoWorktreeSession session, string? targetBranch, bool deleteBranch, CancellationToken ct)
    {
        var target = string.IsNullOrWhiteSpace(targetBranch) ? session.BaseRef : WorkbenchTextAndGitHelpers.ValidateGitRef(targetBranch);
        if (string.Equals(target, "HEAD", StringComparison.Ordinal)) { target = await ReadCurrentBranchOrHeadAsync(session.RepositoryPath, ct).ConfigureAwait(false); }
        var cur = await ReadCurrentBranchOrHeadAsync(session.RepositoryPath, ct).ConfigureAwait(false);
        if (!string.Equals(cur, target, StringComparison.Ordinal)) { return new InoWorktreeMergeResult(false, target, "", false, $"Repository is on '{cur}', expected '{target}'."); }
        var merge = await RunGitAsync(session.RepositoryPath, ["merge", "--ff-only", session.BranchName], ct).ConfigureAwait(false);
        if (merge.ExitCode != 0) { merge = await RunGitAsync(session.RepositoryPath, ["merge", "--no-edit", session.BranchName], ct).ConfigureAwait(false); }
        if (merge.ExitCode != 0)
        {
            _ = await RunGitAsync(session.RepositoryPath, ["merge", "--abort"], ct).ConfigureAwait(false);
            return new InoWorktreeMergeResult(false, target, "", false, string.IsNullOrWhiteSpace(merge.Error) ? merge.Output.Trim() : merge.Error.Trim());
        }
        var shaRes = await RunGitAsync(session.RepositoryPath, ["rev-parse", "HEAD"], ct).ConfigureAwait(false);
        var sha = shaRes.ExitCode == 0 ? shaRes.Output.Trim() : "";
        await CleanupLocalWorktreeAsync(session, ct).ConfigureAwait(false);
        if (deleteBranch && session.BranchName.StartsWith("ino/", StringComparison.Ordinal)) { _ = await RunGitAsync(session.RepositoryPath, ["branch", "-D", session.BranchName], ct).ConfigureAwait(false); }
        return new InoWorktreeMergeResult(true, target, sha, true, $"Merged {session.BranchName} into {target}.");
    }

    public async Task<(InoWorktreeSession[] Remaining, int PrunedCount)> PruneStaleLocalWorktreesAsync(InoWorktreeSession[] tracked, string? defaultRepoPath, CancellationToken ct)
    {
        var remaining = new List<InoWorktreeSession>(tracked.Length);
        var pruned = 0;
        foreach (var w in tracked)
        {
            if (!WorkbenchSlotService.IsSlotSession(w) && !Directory.Exists(w.WorktreePath)) { pruned++; }
            else { remaining.Add(w); }
        }
        var repos = tracked.Select(w => w.RepositoryPath).Append(defaultRepoPath).Where(p => !string.IsNullOrWhiteSpace(p) && Directory.Exists(p)).Distinct(StringComparer.OrdinalIgnoreCase);
        foreach (var repo in repos) { _ = await RunGitAsync(repo!, ["worktree", "prune"], ct).ConfigureAwait(false); }
        return (remaining.ToArray(), pruned);
    }

    private Task<HostProcessResult> RunGitAsync(string workDir, string[] args, CancellationToken ct, int timeoutSeconds = 120)
        => RunProcessAsync("git", args, workDir, timeoutSeconds, ct);

    private async Task<HostProcessResult> RunProcessAsync(string exe, string[] args, string workDir, int timeoutSec, CancellationToken ct)
    {
        using var timeoutCts = new CancellationTokenSource(TimeSpan.FromSeconds(Math.Clamp(timeoutSec, 5, 900)), clock);
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(ct, timeoutCts.Token);
        return await processes.RunAsync(exe, args, workDir, new Dictionary<string, string>(StringComparer.Ordinal) { ["GIT_TERMINAL_PROMPT"] = "0" }, linked.Token).ConfigureAwait(false);
    }
}
