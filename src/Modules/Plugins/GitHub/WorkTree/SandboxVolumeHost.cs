using System.Collections.Concurrent;
using Microsoft.Extensions.Logging;

namespace IntoChat.OS.Modules.Microsoft.GitHub.WorkTree;

internal sealed partial class SandboxVolumeHost(WorkTreeOptions options, ILogger logger)
{
    private readonly ConcurrentDictionary<string, SemaphoreSlim> _repoGates = new(
        OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal);

    public string GetVolumeRoot(string homeDirectory)
        => !string.IsNullOrWhiteSpace(options.VolumeMountRoot)
            ? Path.GetFullPath(options.VolumeMountRoot)
            : Path.GetFullPath(Path.Combine(homeDirectory, "volumes"));

    public string GetLeaseRoot(string homeDirectory, string leaseId)
        => Path.GetFullPath(Path.Combine(GetVolumeRoot(homeDirectory), "leases", BranchName.SanitizeSegment(leaseId)));

    public SemaphoreSlim GateFor(string repoPath)
        => _repoGates.GetOrAdd(
            Path.GetFullPath(repoPath).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar),
            static _ => new SemaphoreSlim(1, 1));

    public async Task<string> EnsureMirrorAsync(RegisteredRepository repo, string homeDirectory, GitCommandRunner git, CancellationToken ct)
    {
        var mirrorPath = Path.GetFullPath(Path.Combine(GetVolumeRoot(homeDirectory), "mirrors", BranchName.SanitizeSegment(repo.Id) + ".git"));
        var gate = GateFor(mirrorPath);
        await gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            var (fetchUrl, pushUrls) = await ResolveUpstreamUrlsAsync(repo, git, ct).ConfigureAwait(false);
            Directory.CreateDirectory(mirrorPath);
            await ConfigureMirrorOriginAsync(repo, mirrorPath, fetchUrl, git, ct).ConfigureAwait(false);
            await ConfigureMirrorPushUrlsAsync(repo, mirrorPath, pushUrls, git, ct).ConfigureAwait(false);
            return mirrorPath;
        }
        finally { gate.Release(); }
    }

    private static async Task ConfigureMirrorOriginAsync(
        RegisteredRepository repo, string mirrorPath, string fetchUrl, GitCommandRunner git, CancellationToken ct)
    {
        if (!File.Exists(Path.Combine(mirrorPath, "HEAD")))
        {
            GitCommandRunner.EnsureSuccess(await git.RunSourceGitAsync(mirrorPath, true, ct, "init", "--bare", "--initial-branch=main").ConfigureAwait(false), $"initialize bare sandbox mirror for '{repo.Id}'");
            GitCommandRunner.EnsureSuccess(await git.RunSourceGitAsync(mirrorPath, true, ct, "remote", "add", "origin", fetchUrl).ConfigureAwait(false), $"configure origin remote on bare sandbox mirror for '{repo.Id}'");
            GitCommandRunner.EnsureSuccess(await git.RunSourceGitAsync(mirrorPath, true, ct, "config", "remote.origin.fetch", "+refs/heads/*:refs/remotes/origin/*").ConfigureAwait(false), $"configure origin fetch refspec on bare sandbox mirror for '{repo.Id}'");
        }
        else
        {
            GitCommandRunner.EnsureSuccess(await git.RunSourceGitAsync(mirrorPath, true, ct, "remote", "set-url", "origin", fetchUrl).ConfigureAwait(false), $"sync origin fetch url on bare sandbox mirror for '{repo.Id}'");
        }
    }

    private static async Task ConfigureMirrorPushUrlsAsync(
        RegisteredRepository repo, string mirrorPath, string[] pushUrls, GitCommandRunner git, CancellationToken ct)
    {
        _ = await git.RunSourceGitAsync(mirrorPath, true, ct, "config", "--unset-all", "remote.origin.pushurl").ConfigureAwait(false);
        for (var i = 0; i < pushUrls.Length; i++)
        {
            string[] pushArgs = i == 0 ? ["remote", "set-url", "--push", "origin", pushUrls[i]] : ["remote", "set-url", "--add", "--push", "origin", pushUrls[i]];
            GitCommandRunner.EnsureSuccess(await git.RunSourceGitAsync(mirrorPath, true, ct, pushArgs).ConfigureAwait(false), $"sync origin push url on bare sandbox mirror for '{repo.Id}'");
        }
    }

    public void CleanupLeaseVolumeDirectory(WorkTreeLease lease)
    {
        if (lease.Backend != WorkTreeBackendKind.ContainerVolume) { return; }
        var leaseDir = Path.GetDirectoryName(Path.GetFullPath(lease.TreePath));
        if (string.IsNullOrWhiteSpace(leaseDir) || !Directory.Exists(leaseDir)) { return; }
        try { Directory.Delete(leaseDir, recursive: true); }
        catch (Exception ex) when (ex is not OperationCanceledException) { WarnContainerVolumeCleanupFailed(logger, ex); }
    }

    private static async Task<(string FetchUrl, string[] PushUrls)> ResolveUpstreamUrlsAsync(
        RegisteredRepository repo, GitCommandRunner git, CancellationToken ct)
    {
        if (!string.IsNullOrWhiteSpace(repo.RemoteCloneUrl))
        {
            var url = repo.RemoteCloneUrl.Trim();
            return (url, [url]);
        }

        var localPath = Path.GetFullPath(repo.LocalPath);
        if (!Directory.Exists(localPath))
        {
            throw new DirectoryNotFoundException($"Registered repository '{repo.Id}' has no RemoteCloneUrl and local path does not exist: {localPath}");
        }

        var fetchRes = await git.RunSourceGitAsync(localPath, false, ct, "remote", "get-url", "origin").ConfigureAwait(false);
        if (fetchRes.ExitCode != 0 || string.IsNullOrWhiteSpace(fetchRes.StdOut))
        {
            throw new InvalidOperationException($"Repository '{repo.Id}' has no 'origin' remote configured.");
        }

        var pushRes = await git.RunSourceGitAsync(localPath, false, ct, "remote", "get-url", "--push", "--all", "origin").ConfigureAwait(false);
        var pushUrls = pushRes.ExitCode == 0 && !string.IsNullOrWhiteSpace(pushRes.StdOut)
            ? pushRes.StdOut.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            : [fetchRes.StdOut.Trim()];
        return (fetchRes.StdOut.Trim(), pushUrls);
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Best-effort delete of empty container volume lease directory failed.")]
    private static partial void WarnContainerVolumeCleanupFailed(ILogger logger, Exception exception);
}
