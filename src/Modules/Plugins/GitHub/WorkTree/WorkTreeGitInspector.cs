using System.Globalization;
using System.Security;
using Microsoft.Extensions.Logging;

namespace IntoChat.OS.Modules.Microsoft.GitHub.WorkTree;

internal sealed partial class WorkTreeGitInspector(GitCommandRunner git, ILogger logger)
{
    public async Task<(BranchName BaseBranch, string StartRef)> ResolveRemoteBaseBranchAsync(
        string sourcePath, BranchName? requestedBranch, CancellationToken ct)
    {
        if (requestedBranch is not null)
        {
            var remoteRef = $"refs/remotes/origin/{requestedBranch.Value}";
            if (await RefExistsAsync(sourcePath, remoteRef, ct).ConfigureAwait(false)) { return (requestedBranch, remoteRef); }
            throw new SecurityException(
                $"Refusing to start from base '{requestedBranch.Value}': the remote does not have branch '{requestedBranch.Value}'. Push the base first or name a branch that is on the remote.");
        }

        return await ResolveDefaultRemoteBaseAsync(sourcePath, ct).ConfigureAwait(false);
    }

    private async Task<(BranchName BaseBranch, string StartRef)> ResolveDefaultRemoteBaseAsync(string sourcePath, CancellationToken ct)
    {
        var sym = await git.RunSourceGitAsync(sourcePath, false, ct, "symbolic-ref", "-q", "refs/remotes/origin/HEAD").ConfigureAwait(false);
        const string prefix = "refs/remotes/origin/";
        if (sym.ExitCode == 0 && sym.StdOut.Trim() is { Length: > 0 } symRef
            && symRef.StartsWith(prefix, StringComparison.Ordinal)
            && await RefExistsAsync(sourcePath, symRef, ct).ConfigureAwait(false))
        {
            return (BranchName.Parse(symRef[prefix.Length..]), symRef);
        }

        foreach (var candidate in new[] { "main", "master" })
        {
            var remoteRef = prefix + candidate;
            if (await RefExistsAsync(sourcePath, remoteRef, ct).ConfigureAwait(false)) { return (BranchName.Parse(candidate), remoteRef); }
        }

        var headBranch = await git.RunSourceGitAsync(sourcePath, false, ct, "rev-parse", "--abbrev-ref", "HEAD").ConfigureAwait(false);
        if (headBranch.ExitCode == 0 && headBranch.StdOut.Trim() is { Length: > 0 } b && b != "HEAD")
        {
            var remoteRef = prefix + b;
            if (await RefExistsAsync(sourcePath, remoteRef, ct).ConfigureAwait(false)) { return (BranchName.Parse(b), remoteRef); }
        }

        throw new SecurityException("Refusing to start: origin has no remote tracking branches available as a base.");
    }

    public async Task<(BranchName BaseBranch, string StartRef)> ResolveLocalBaseBranchAsync(
        string sourcePath, BranchName? requestedBranch, CancellationToken ct)
    {
        if (requestedBranch is not null)
        {
            var localRef = $"refs/heads/{requestedBranch.Value}";
            if (await RefExistsAsync(sourcePath, localRef, ct).ConfigureAwait(false)) { return (requestedBranch, localRef); }
            throw new InvalidOperationException($"Refusing to start from local base '{requestedBranch.Value}': branch '{requestedBranch.Value}' does not exist locally.");
        }

        var headBranch = await git.RunSourceGitAsync(sourcePath, false, ct, "rev-parse", "--abbrev-ref", "HEAD").ConfigureAwait(false);
        if (headBranch.ExitCode == 0 && headBranch.StdOut.Trim() is { Length: > 0 } b && b != "HEAD")
        {
            var localRef = $"refs/heads/{b}";
            if (await RefExistsAsync(sourcePath, localRef, ct).ConfigureAwait(false)) { return (BranchName.Parse(b), localRef); }
        }

        foreach (var candidate in new[] { "main", "master" })
        {
            var localRef = $"refs/heads/{candidate}";
            if (await RefExistsAsync(sourcePath, localRef, ct).ConfigureAwait(false)) { return (BranchName.Parse(candidate), localRef); }
        }

        throw new InvalidOperationException("Refusing to start: local repository has no local branches available as a base.");
    }

    private async Task<bool> RefExistsAsync(string sourcePath, string fullRef, CancellationToken ct)
        => (await git.RunSourceGitAsync(sourcePath, false, ct, "show-ref", "--verify", "--quiet", fullRef).ConfigureAwait(false)).ExitCode == 0;

    public async Task EnsureSingleCommitAheadAsync(WorkTreeLease lease, CommitSha commitSha, CancellationToken ct)
    {
        var countResult = await git.RunLockedGitAsync(lease, false, ct, "rev-list", "--count", $"{lease.BaseCommitSha}..{commitSha.Value}").ConfigureAwait(false);
        GitCommandRunner.EnsureSuccess(countResult, "verify commit count ahead of base");
        if (!int.TryParse(countResult.StdOut.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var count) || count != 1)
        {
            throw new SecurityException($"Expected exactly 1 commit ahead of base '{lease.BaseCommitSha}', but found {countResult.StdOut.Trim()}.");
        }
    }

    public async Task EnsureSingleUnpushedCommitAgainstOriginAsync(WorkTreeLease lease, CommitSha commitSha, CancellationToken ct)
    {
        var unpushedResult = await git.RunLockedGitAsync(lease, false, ct, "rev-list", "--count", commitSha.Value, "--not", "--remotes=origin").ConfigureAwait(false);
        GitCommandRunner.EnsureSuccess(unpushedResult, "verify unpushed commit count against origin");
        if (!int.TryParse(unpushedResult.StdOut.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var count) || count != 1)
        {
            throw new SecurityException($"Expected exactly 1 unpushed commit against origin, but found {unpushedResult.StdOut.Trim()}.");
        }
    }

    public async Task<string> RenderUnifiedDiffAsync(WorkTreeLease lease, CommitSha commitSha, CancellationToken ct)
    {
        var diffResult = await git.RunLockedGitAsync(
            lease, false, ct, "diff", "--no-color", "--no-ext-diff", "--no-textconv", "--no-renames", "--unified=3", $"{lease.BaseCommitSha}..{commitSha.Value}").ConfigureAwait(false);
        GitCommandRunner.EnsureSuccess(diffResult, "render host unified diff");
        return diffResult.StdOut;
    }

    public async Task<string?> TryGetOriginUrlAsync(string sourcePath, CancellationToken ct, bool push = false)
    {
        string[] getUrl = push ? ["remote", "get-url", "--push", "--all", "origin"] : ["remote", "get-url", "origin"];
        var res = await git.RunSourceGitAsync(sourcePath, false, ct, getUrl).ConfigureAwait(false);
        return res.ExitCode == 0 && !string.IsNullOrWhiteSpace(res.StdOut) ? res.StdOut.Trim() : null;
    }

    public async Task RemoveWorktreeDirectoryAsync(string sourceRepoPath, string treePath, CancellationToken ct)
    {
        if (Directory.Exists(sourceRepoPath))
        {
            _ = await git.RunSourceGitAsync(sourceRepoPath, false, ct, "worktree", "remove", "--force", treePath).ConfigureAwait(false);
            _ = await git.RunSourceGitAsync(sourceRepoPath, false, ct, "worktree", "prune").ConfigureAwait(false);
        }

        if (!Directory.Exists(treePath)) { return; }
        try
        {
            ClearReadOnlyAttributes(treePath);
            Directory.Delete(treePath, recursive: true);
        }
        catch (Exception ex) when (ex is not OperationCanceledException) { WarnWorktreeDeleteFailed(logger, ex); }
    }

    private void ClearReadOnlyAttributes(string directory)
    {
        foreach (var file in Directory.EnumerateFiles(directory, "*", SearchOption.AllDirectories))
        {
            try
            {
                if (!OperatingSystem.IsWindows()) { File.SetUnixFileMode(file, UnixFileMode.UserRead | UnixFileMode.UserWrite); }
                File.SetAttributes(file, FileAttributes.Normal);
            }
            catch (IOException ex) { WarnClearReadOnlyIoFailed(logger, ex); }
            catch (UnauthorizedAccessException ex) { WarnClearReadOnlyAclFailed(logger, ex); }
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Best-effort directory delete during worktree cleanup failed.")]
    private static partial void WarnWorktreeDeleteFailed(ILogger logger, Exception exception);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Best-effort clear ReadOnly attribute failed with I/O error.")]
    private static partial void WarnClearReadOnlyIoFailed(ILogger logger, Exception exception);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Best-effort clear ReadOnly attribute failed with ACL error.")]
    private static partial void WarnClearReadOnlyAclFailed(ILogger logger, Exception exception);
}
