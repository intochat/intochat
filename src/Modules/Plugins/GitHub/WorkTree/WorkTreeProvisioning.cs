using System.Globalization;
using System.Security;
using System.Security.Cryptography;
using Microsoft.Extensions.Logging;

namespace IntoChat.OS.Modules.Microsoft.GitHub.WorkTree;

internal sealed partial class WorkTreeProvisioning(
    WorkTreeOptions options,
    RepositoryAllowlist allowlist,
    GitCommandRunner git,
    SandboxVolumeHost volumes,
    WorkTreeGitInspector inspector,
    ILogger logger)
{
    public async Task<IReadOnlyList<WorkTreeLease>> PrepareParallelAsync(
        RepositoryId repositoryId, string runId, string goal, int instanceCount, BranchName? baseBranch, CancellationToken ct)
    {
        var repo = allowlist.Resolve(repositoryId);
        var sourcePath = options.Backend == WorkTreeBackendKind.ContainerVolume
            ? await volumes.EnsureMirrorAsync(repo, allowlist.HomeDirectory, git, ct).ConfigureAwait(false)
            : ResolveLocalSourcePath(repo);
        var gate = volumes.GateFor(sourcePath);
        await gate.WaitAsync(ct).ConfigureAwait(false);
        var created = new List<WorkTreeLease>(instanceCount);
        try
        {
            var (githubRepo, resolvedBase, baseSha, sanitizedPushUrl) = await ResolveSourceStateAsync(repo, sourcePath, baseBranch, ct).ConfigureAwait(false);
            _ = await git.RunSourceGitAsync(sourcePath, false, ct, "worktree", "prune").ConfigureAwait(false);
            for (var i = 0; i < instanceCount; i++)
            {
                created.Add(await CreateLeaseAsync(repo, sourcePath, runId, goal, i, instanceCount, githubRepo, resolvedBase, baseSha, sanitizedPushUrl, ct).ConfigureAwait(false));
            }
            return created;
        }
        catch { await CleanupCreatedAsync(created).ConfigureAwait(false); throw; }
        finally { gate.Release(); }
    }

    private async Task CleanupCreatedAsync(List<WorkTreeLease> created)
    {
        foreach (var lease in created)
        {
            await inspector.RemoveWorktreeDirectoryAsync(lease.SourceRepoPath, lease.TreePath, CancellationToken.None).ConfigureAwait(false);
            volumes.CleanupLeaseVolumeDirectory(lease);
        }
    }

    private async Task<(string? GitHubRepo, BranchName BaseBranch, CommitSha BaseSha, string? SanitizedPushUrl)> ResolveSourceStateAsync(
        RegisteredRepository repo, string sourcePath, BranchName? baseBranch, CancellationToken ct)
    {
        var originUrl = await inspector.TryGetOriginUrlAsync(sourcePath, ct).ConfigureAwait(false);
        var pushUrl = await inspector.TryGetOriginUrlAsync(sourcePath, ct, push: true).ConfigureAwait(false);
        var requestedBase = baseBranch ?? (string.IsNullOrWhiteSpace(repo.DefaultBaseBranch) ? null : BranchName.FromRequestedBase(repo.DefaultBaseBranch));
        var (resolvedBase, baseSha) = repo.LocalOnly
            ? await ResolveLocalBaseCommitAsync(sourcePath, requestedBase, ct).ConfigureAwait(false)
            : await ResolveRemoteBaseCommitAsync(repo, sourcePath, originUrl, pushUrl, requestedBase, ct).ConfigureAwait(false);
        return (repo.GitHubRepo ?? GitHubRemoteParser.ParseOwnerRepo(originUrl), resolvedBase, baseSha, WorkTreeGitGuards.WithoutCredentials(pushUrl));
    }

    private async Task<(BranchName BaseBranch, CommitSha BaseSha)> ResolveLocalBaseCommitAsync(
        string sourcePath, BranchName? requestedBase, CancellationToken ct)
    {
        var (localBaseBranch, localStartRef) = await inspector.ResolveLocalBaseBranchAsync(sourcePath, requestedBase, ct).ConfigureAwait(false);
        var localBaseShaResult = await git.RunSourceGitAsync(sourcePath, false, ct, "rev-parse", "--verify", $"{localStartRef}^{{commit}}").ConfigureAwait(false);
        GitCommandRunner.EnsureSuccess(localBaseShaResult, $"resolve local base commit '{localStartRef}'");
        return (localBaseBranch, CommitSha.Parse(localBaseShaResult.StdOut));
    }

    private async Task<(BranchName BaseBranch, CommitSha BaseSha)> ResolveRemoteBaseCommitAsync(
        RegisteredRepository repo, string sourcePath, string? originUrl, string? pushUrl, BranchName? requestedBase, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(originUrl) || string.IsNullOrWhiteSpace(pushUrl))
        {
            throw new InvalidOperationException($"Repository '{repo.Id}' has no 'origin' remote configured.");
        }

        var fetch = await git.RunSourceGitAsync(sourcePath, WorkTreeGitDiffParser.IsLocalFilesystemRemote(originUrl), ct, "fetch", "origin", "--prune", "--no-tags").ConfigureAwait(false);
        if (fetch.ExitCode != 0) { WarnGitFetchFailed(logger, repo.Id, fetch.StdErr); }

        var (remoteBaseBranch, startRef) = await inspector.ResolveRemoteBaseBranchAsync(sourcePath, requestedBase, ct).ConfigureAwait(false);
        var baseShaResult = await git.RunSourceGitAsync(sourcePath, false, ct, "rev-parse", "--verify", $"{startRef}^{{commit}}").ConfigureAwait(false);
        GitCommandRunner.EnsureSuccess(baseShaResult, $"resolve base commit '{startRef}'");
        var baseSha = CommitSha.Parse(baseShaResult.StdOut);

        var unpushed = await git.RunSourceGitAsync(sourcePath, false, ct, "rev-list", "--count", baseSha.Value, "--not", "--remotes=origin").ConfigureAwait(false);
        GitCommandRunner.EnsureSuccess(unpushed, $"compare base '{remoteBaseBranch.Value}' with origin");
        if (unpushed.StdOut.Trim() != "0")
        {
            throw new SecurityException($"Refusing to start from base '{remoteBaseBranch.Value}': it has {unpushed.StdOut.Trim()} commit(s) the remote does not have. Push the base first or name a branch that is on the remote.");
        }
        return (remoteBaseBranch, baseSha);
    }

    private async Task<WorkTreeLease> CreateLeaseAsync(
        RegisteredRepository repo, string sourcePath, string runId, string goal, int index, int instanceCount,
        string? githubRepo, BranchName resolvedBaseBranch, CommitSha baseSha, string? sanitizedPushUrl, CancellationToken ct)
    {
        var leaseId = WorkTreeLease.BuildLeaseId(repo.Id, runId, index);
        var branch = instanceCount == 1 ? BranchName.CreateFeatureBranch(goal, runId) : BranchName.CreateParallelFeatureBranch(goal, runId, index);
        var (treePath, volumeId) = ResolveLeasePaths(repo.Id, runId, leaseId, index, instanceCount);
        if (Directory.Exists(treePath)) { await inspector.RemoveWorktreeDirectoryAsync(sourcePath, treePath, ct).ConfigureAwait(false); }
        Directory.CreateDirectory(Path.GetDirectoryName(treePath)!);

        GitCommandRunner.EnsureSuccess(
            await git.RunSourceGitAsync(sourcePath, false, ct, "worktree", "add", "--no-track", "-B", branch.Value, treePath, baseSha.Value).ConfigureAwait(false),
            $"create isolated worktree at '{treePath}'");

        var (pointerHashHex, realGitDir) = await ReadAndLockDotGitAsync(treePath, ct).ConfigureAwait(false);
        var instanceRunId = instanceCount == 1 ? runId : string.Create(CultureInfo.InvariantCulture, $"{runId}-w{index + 1}");
        return new WorkTreeLease(
            instanceRunId, repo.Id, sourcePath, treePath, realGitDir, pointerHashHex,
            resolvedBaseBranch.Value, baseSha.Value, branch.Value, githubRepo, sanitizedPushUrl,
            leaseId, index, options.Backend, volumeId);
    }

    private (string TreePath, string? VolumeId) ResolveLeasePaths(string repoId, string runId, string leaseId, int index, int instanceCount)
    {
        if (options.Backend == WorkTreeBackendKind.ContainerVolume)
        {
            return (Path.Combine(volumes.GetLeaseRoot(allowlist.HomeDirectory, leaseId), "workspace"), "vol-" + leaseId);
        }

        var safeRunId = BranchName.SanitizeSegment(runId);
        var runSegment = instanceCount == 1 ? safeRunId : string.Create(CultureInfo.InvariantCulture, $"{safeRunId}-w{index + 1}");
        return (Path.GetFullPath(Path.Combine(allowlist.HomeDirectory, "worktrees", BranchName.SanitizeSegment(repoId), runSegment)), null);
    }

    private static async Task<(string PointerHashHex, string RealGitDir)> ReadAndLockDotGitAsync(string treePath, CancellationToken ct)
    {
        var dotGitFile = Path.Combine(treePath, ".git");
        var attr = File.GetAttributes(dotGitFile);
        if ((attr & FileAttributes.Directory) != 0 || (attr & FileAttributes.ReparsePoint) != 0)
        {
            throw new SecurityException($"Expected '{dotGitFile}' to be a regular gitdir pointer file.");
        }

        var pointerBytes = await File.ReadAllBytesAsync(dotGitFile, ct).ConfigureAwait(false);
        var realGitDir = WorkTreeGitDiffParser.ParseRealGitDirPath(treePath, pointerBytes);
        WorkTreeGitDiffParser.LockDotGitPointer(dotGitFile, attr);
        return (Convert.ToHexStringLower(SHA256.HashData(pointerBytes)), realGitDir);
    }

    private static string ResolveLocalSourcePath(RegisteredRepository repo)
    {
        var sourcePath = Path.GetFullPath(repo.LocalPath);
        if (!Directory.Exists(sourcePath)) { throw new DirectoryNotFoundException($"Registered repository '{repo.Id}' path does not exist: {sourcePath}"); }
        return sourcePath;
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Non-fatal git fetch warning on {Repo}: {StdErr}")]
    private static partial void WarnGitFetchFailed(ILogger logger, string repo, string stdErr);
}
