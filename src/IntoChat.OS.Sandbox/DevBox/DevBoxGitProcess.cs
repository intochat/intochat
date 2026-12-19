using System.Text;
using DigitalBrain.Capabilities.Storage.Confinement;

namespace IntoChat.OS.Sandbox.DevBox;

internal sealed class DevBoxGitProcess(ILogger logger)
{
    public Task<SandboxProcessResult> RunAsync(string workDir, string[] args, int timeoutSeconds = 120, CancellationToken ct = default)
        => SandboxProcessRunner.RunAsync(new SandboxProcessRequest("git", args, workDir, Timeout: TimeSpan.FromSeconds(timeoutSeconds)), ct);

    public async Task<SandboxProcessResult> RunWithAskPassAsync(string workDir, IReadOnlyList<string> args, string? token, int timeoutSeconds, CancellationToken ct)
    {
        var timeout = TimeSpan.FromSeconds(timeoutSeconds);
        if (string.IsNullOrWhiteSpace(token))
        {
            var promptOff = new Dictionary<string, string>(StringComparer.Ordinal) { ["GIT_TERMINAL_PROMPT"] = "0" };
            return await SandboxProcessRunner.RunAsync(new SandboxProcessRequest("git", args, workDir, promptOff, timeout), ct).ConfigureAwait(false);
        }

        var tempDir = Directory.CreateTempSubdirectory("intochat-git-askpass-").FullName;
        try
        {
            var scriptPath = await WriteAskPassScriptAsync(tempDir, ct).ConfigureAwait(false);
            var env = new Dictionary<string, string>(StringComparer.Ordinal) { ["GIT_TERMINAL_PROMPT"] = "0", ["GIT_ASKPASS"] = scriptPath, ["INTOCHAT_EPHEMERAL_GIT_PASS"] = token };
            return await SandboxProcessRunner.RunAsync(new SandboxProcessRequest("git", args, workDir, env, timeout), ct).ConfigureAwait(false);
        }
        finally
        {
            TryDeleteDir(tempDir);
        }
    }

    public async Task EnsureAuthorAsync(string repoRoot, CancellationToken ct)
    {
        var name = await RunAsync(repoRoot, ["config", "--get", "user.name"], ct: ct).ConfigureAwait(false);
        if (name.ExitCode != 0 || string.IsNullOrWhiteSpace(name.Output))
        {
            _ = await RunAsync(repoRoot, ["config", "user.name", "IntoChat DevBox"], ct: ct).ConfigureAwait(false);
        }

        var email = await RunAsync(repoRoot, ["config", "--get", "user.email"], ct: ct).ConfigureAwait(false);
        if (email.ExitCode != 0 || string.IsNullOrWhiteSpace(email.Output))
        {
            _ = await RunAsync(repoRoot, ["config", "user.email", "devbox@intochat.local"], ct: ct).ConfigureAwait(false);
        }
    }

    public void EnsureBuildExcludes(string repoRoot)
    {
        try
        {
            var excludePath = Path.Combine(repoRoot, ".git", "info", "exclude");
            var infoDir = Path.GetDirectoryName(excludePath);
            if (string.IsNullOrEmpty(infoDir) || !Directory.Exists(Path.Combine(repoRoot, ".git")))
            {
                return;
            }

            Directory.CreateDirectory(infoDir);
            var existing = File.Exists(excludePath) ? File.ReadAllText(excludePath) : string.Empty;
            if (!existing.Contains("[Bb]in/", StringComparison.Ordinal))
            {
                File.AppendAllText(excludePath, "\n[Bb]in/\n[Oo]bj/\n.worktrees/\nTestResults/\n.vs/\n");
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            logger.LogDebug(ex, "Skipped .git/info/exclude update for {RepoRoot}.", repoRoot);
        }
    }

    public async Task ReleaseBranchWorktreeAsync(string repoRoot, string worktreesDir, string safeBranch, CancellationToken ct)
    {
        var list = await RunAsync(repoRoot, ["worktree", "list", "--porcelain"], ct: ct).ConfigureAwait(false);
        if (list.ExitCode != 0 || string.IsNullOrWhiteSpace(list.Output))
        {
            return;
        }

        var targetRef = $"refs/heads/{safeBranch}";
        string? currentPath = null;
        foreach (var line in list.Output.Split('\n').Select(static l => l.Trim()))
        {
            await ProcessPorcelainLineAsync(repoRoot, worktreesDir, targetRef, line, () => currentPath, p => currentPath = p, ct).ConfigureAwait(false);
        }

        _ = await RunAsync(repoRoot, ["worktree", "prune"], ct: ct).ConfigureAwait(false);
    }

    private async Task ProcessPorcelainLineAsync(
        string repoRoot,
        string worktreesDir,
        string targetRef,
        string line,
        Func<string?> getPath,
        Action<string?> setPath,
        CancellationToken ct)
    {
        if (line.StartsWith("worktree ", StringComparison.Ordinal))
        {
            setPath(line["worktree ".Length..].Trim());
        }
        else if (line.StartsWith("branch ", StringComparison.Ordinal)
            && getPath() is { } currentPath
            && string.Equals(line["branch ".Length..].Trim(), targetRef, StringComparison.OrdinalIgnoreCase))
        {
            var norm = PathConfinement.Normalize(currentPath);
            if (PathConfinement.IsInside(norm, worktreesDir) && !string.Equals(norm, PathConfinement.Normalize(worktreesDir), StringComparison.OrdinalIgnoreCase))
            {
                _ = await RunAsync(repoRoot, ["worktree", "remove", "--force", norm], ct: ct).ConfigureAwait(false);
            }
        }
        else if (line.Length == 0)
        {
            setPath(null);
        }
    }

    private static async Task<string> WriteAskPassScriptAsync(string tempDir, CancellationToken ct)
    {
        if (OperatingSystem.IsWindows())
        {
            var winPath = Path.Combine(tempDir, "askpass.cmd");
            await File.WriteAllTextAsync(winPath, "@echo off\r\necho %INTOCHAT_EPHEMERAL_GIT_PASS%\r\n", Encoding.ASCII, ct).ConfigureAwait(false);
            return winPath;
        }

        var unixPath = Path.Combine(tempDir, "askpass.sh");
        await File.WriteAllTextAsync(unixPath, "#!/bin/sh\nprintf '%s\\n' \"$INTOCHAT_EPHEMERAL_GIT_PASS\"\n", Encoding.ASCII, ct).ConfigureAwait(false);
        File.SetUnixFileMode(unixPath, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        return unixPath;
    }

    private void TryDeleteDir(string dir)
    {
        try
        {
            if (Directory.Exists(dir))
            {
                Directory.Delete(dir, recursive: true);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            logger.LogDebug(ex, "Could not clean up temporary askpass directory '{TempDir}'.", dir);
        }
    }
}
