using System.Globalization;
using System.Text;
using DigitalBrain.Capabilities.Storage.Confinement;
using IntoChat.OS.Host.Execution;
using IntoChat.OS.Modules.Apps.DevBox;
using Microsoft.Extensions.Logging;

namespace IntoChat.OS.Modules.Workspace.DevBox;

internal sealed class DevBoxGitOperations(DevBoxProcessRunner runProcess, TimeProvider clock, ILogger logger)
{
    public async Task<DevBoxAgentResponse> StatusAsync(string repoRoot, string targetRoot, CancellationToken ct)
    {
        string? branch = null;
        string? headSha = null;
        if (Directory.Exists(Path.Combine(targetRoot, ".git")) || File.Exists(Path.Combine(targetRoot, ".git")))
        {
            var branchRes = await RunGitAsync(targetRoot, ["rev-parse", "--abbrev-ref", "HEAD"], ct: ct).ConfigureAwait(false);
            if (branchRes.ExitCode == 0) { branch = branchRes.Output.Trim(); }
            var shaRes = await RunGitAsync(targetRoot, ["rev-parse", "HEAD"], ct: ct).ConfigureAwait(false);
            if (shaRes.ExitCode == 0) { headSha = shaRes.Output.Trim(); }
        }
        return new DevBoxAgentResponse(Ok: true, WorkspaceRoot: repoRoot, ActiveBranch: branch, HeadSha: headSha);
    }

    public async Task<DevBoxAgentResponse> GitInitAsync(string repoRoot, string defaultBranch, CancellationToken ct)
    {
        var branch = ValidateGitRef(defaultBranch);
        var init = await RunGitAsync(repoRoot, ["init", "-b", branch], ct: ct).ConfigureAwait(false);
        if (init.ExitCode != 0)
        {
            init = await RunGitAsync(repoRoot, ["init"], ct: ct).ConfigureAwait(false);
            if (init.ExitCode != 0) { return new DevBoxAgentResponse(Ok: false, Error: init.Detail); }
            var checkout = await RunGitAsync(repoRoot, ["checkout", "-B", branch], ct: ct).ConfigureAwait(false);
            if (checkout.ExitCode != 0) { return new DevBoxAgentResponse(Ok: false, Error: checkout.Detail); }
        }
        await EnsureGitAuthorAsync(repoRoot, ct).ConfigureAwait(false);
        EnsureGitBuildExcludes(repoRoot);
        var headCheck = await RunGitAsync(repoRoot, ["rev-parse", "--verify", "HEAD"], ct: ct).ConfigureAwait(false);
        if (headCheck.ExitCode != 0)
        {
            _ = await RunGitAsync(repoRoot, ["commit", "--allow-empty", "-m", "chore: initialize repository"], ct: ct).ConfigureAwait(false);
            headCheck = await RunGitAsync(repoRoot, ["rev-parse", "HEAD"], ct: ct).ConfigureAwait(false);
        }
        return new DevBoxAgentResponse(Ok: true, WorkspaceRoot: repoRoot, ActiveBranch: branch, HeadSha: headCheck.ExitCode == 0 ? headCheck.Output.Trim() : null);
    }

    private void EnsureGitBuildExcludes(string repoRoot)
    {
        try
        {
            var excludePath = Path.Combine(repoRoot, ".git", "info", "exclude");
            var infoDir = Path.GetDirectoryName(excludePath);
            if (string.IsNullOrEmpty(infoDir) || !Directory.Exists(Path.Combine(repoRoot, ".git"))) { return; }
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

    public async Task<DevBoxAgentResponse> GitCloneAsync(
        string repoRoot, string? repoSlugOrUrl, string? branch, string? gitToken, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(repoSlugOrUrl)) { throw new ArgumentException("Repository slug or URL is required.", nameof(repoSlugOrUrl)); }
        var args = new List<string> { "clone" };
        if (!string.IsNullOrWhiteSpace(branch)) { args.Add("--branch"); args.Add(ValidateGitRef(branch)); }
        args.Add(NormalizeRepoUrl(repoSlugOrUrl.Trim()));
        args.Add(".");
        var res = await RunGitWithAskPassAsync(repoRoot, args, gitToken, 600, ct).ConfigureAwait(false);
        if (res.ExitCode != 0) { return new DevBoxAgentResponse(Ok: false, Error: res.Detail); }
        await EnsureGitAuthorAsync(repoRoot, ct).ConfigureAwait(false);
        return await StatusAsync(repoRoot, repoRoot, ct).ConfigureAwait(false);
    }

    public async Task<DevBoxAgentResponse> ForkWorktreeAsync(string repoRoot, string? branchName, string baseRef, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(branchName)) { throw new ArgumentException("Branch name is required.", nameof(branchName)); }
        var safeBranch = ValidateGitRef(branchName);
        var safeBase = ValidateGitRef(baseRef);
        var wtId = $"wt-{DevBoxPathResolver.SanitizeSegment(safeBranch)}-{Guid.NewGuid().ToString("N")[..6]}";
        var worktreesDir = PathConfinement.ResolveUnder(repoRoot, ".worktrees", refuseLinks: true);
        Directory.CreateDirectory(worktreesDir);
        var wtPath = PathConfinement.ResolveUnder(worktreesDir, wtId, refuseLinks: true);
        var add = await AddWorktreeAsync(repoRoot, worktreesDir, wtPath, safeBranch, safeBase, ct).ConfigureAwait(false);
        if (add.ExitCode != 0) { return new DevBoxAgentResponse(Ok: false, Error: add.Detail); }
        var shaRes = await RunGitAsync(wtPath, ["rev-parse", "HEAD"], ct: ct).ConfigureAwait(false);
        var baseSha = shaRes.ExitCode == 0 ? shaRes.Output.Trim() : string.Empty;
        var lease = new WorktreeLease(wtId, safeBranch, safeBase, baseSha, $".worktrees/{wtId}", clock.GetUtcNow());
        return new DevBoxAgentResponse(Ok: true, WorkspaceRoot: repoRoot, CreatedWorktree: lease, ActiveBranch: safeBranch, HeadSha: baseSha);
    }

    private async Task<HostProcessResult> AddWorktreeAsync(
        string repoRoot, string worktreesDir, string wtPath, string safeBranch, string safeBase, CancellationToken ct)
    {
        var add = await RunGitAsync(repoRoot, ["worktree", "add", "-b", safeBranch, wtPath, safeBase], ct: ct).ConfigureAwait(false);
        if (add.ExitCode == 0) { return add; }
        add = await RunGitAsync(repoRoot, ["worktree", "add", wtPath, safeBranch], ct: ct).ConfigureAwait(false);
        if (add.ExitCode == 0) { return add; }
        await ReleaseExistingBranchWorktreeAsync(repoRoot, worktreesDir, safeBranch, ct).ConfigureAwait(false);
        return await RunGitAsync(repoRoot, ["worktree", "add", "-f", "-B", safeBranch, wtPath, safeBase], ct: ct).ConfigureAwait(false);
    }

    private async Task ReleaseExistingBranchWorktreeAsync(string repoRoot, string worktreesDir, string safeBranch, CancellationToken ct)
    {
        var list = await RunGitAsync(repoRoot, ["worktree", "list", "--porcelain"], ct: ct).ConfigureAwait(false);
        if (list.ExitCode != 0 || string.IsNullOrWhiteSpace(list.Output)) { return; }
        var targetRef = $"refs/heads/{safeBranch}";
        string? currentPath = null;
        foreach (var rawLine in list.Output.Split('\n'))
        {
            var line = rawLine.Trim();
            if (line.StartsWith("worktree ", StringComparison.Ordinal)) { currentPath = line["worktree ".Length..].Trim(); }
            else if (line.StartsWith("branch ", StringComparison.Ordinal) && currentPath is not null
                     && string.Equals(line["branch ".Length..].Trim(), targetRef, StringComparison.OrdinalIgnoreCase))
            {
                var normalized = PathConfinement.Normalize(currentPath);
                if (PathConfinement.IsInside(normalized, worktreesDir)
                    && !string.Equals(normalized, PathConfinement.Normalize(worktreesDir), StringComparison.OrdinalIgnoreCase))
                {
                    _ = await RunGitAsync(repoRoot, ["worktree", "remove", "--force", normalized], ct: ct).ConfigureAwait(false);
                }
            }
            else if (line.Length == 0) { currentPath = null; }
        }
        _ = await RunGitAsync(repoRoot, ["worktree", "prune"], ct: ct).ConfigureAwait(false);
    }

    public async Task<DevBoxAgentResponse> GitDiffAsync(string targetRoot, CancellationToken ct)
    {
        var diff = await RunGitAsync(targetRoot, ["diff", "HEAD"], ct: ct).ConfigureAwait(false);
        if (diff.ExitCode != 0) { diff = await RunGitAsync(targetRoot, ["diff"], ct: ct).ConfigureAwait(false); }
        return diff.ExitCode == 0
            ? new DevBoxAgentResponse(Ok: true, Diff: DevBoxPathResolver.Clip(diff.Output))
            : new DevBoxAgentResponse(Ok: false, Error: diff.Detail);
    }

    public async Task<DevBoxAgentResponse> GitCommitAsync(string targetRoot, string? message, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(message)) { throw new ArgumentException("Commit message is required.", nameof(message)); }
        await EnsureGitAuthorAsync(targetRoot, ct).ConfigureAwait(false);
        var add = await RunGitAsync(targetRoot, ["add", "-A"], ct: ct).ConfigureAwait(false);
        if (add.ExitCode != 0) { return new DevBoxAgentResponse(Ok: false, Error: add.Detail); }
        var commit = await RunGitAsync(targetRoot, ["commit", "-m", message.Trim()], ct: ct).ConfigureAwait(false);
        if (commit.ExitCode != 0 && !commit.Detail.Contains("nothing to commit", StringComparison.OrdinalIgnoreCase))
        {
            return new DevBoxAgentResponse(Ok: false, Error: commit.Detail);
        }
        var sha = await RunGitAsync(targetRoot, ["rev-parse", "HEAD"], ct: ct).ConfigureAwait(false);
        return sha.ExitCode == 0
            ? new DevBoxAgentResponse(Ok: true, CommitSha: sha.Output.Trim(), HeadSha: sha.Output.Trim())
            : new DevBoxAgentResponse(Ok: false, Error: sha.Detail);
    }

    public async Task<DevBoxAgentResponse> GitPushAsync(
        string targetRoot, string? branch, string? expectedCommitSha, string? gitToken, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(branch) || string.IsNullOrWhiteSpace(expectedCommitSha))
        {
            throw new ArgumentException("Branch and expectedCommitSha are required for GitPush.");
        }
        var safeBranch = ValidateGitRef(branch);
        var head = await RunGitAsync(targetRoot, ["rev-parse", "HEAD"], ct: ct).ConfigureAwait(false);
        if (head.ExitCode != 0) { return new DevBoxAgentResponse(Ok: false, Error: head.Detail); }
        var actualSha = head.Output.Trim();
        if (!string.Equals(actualSha, expectedCommitSha.Trim(), StringComparison.OrdinalIgnoreCase))
        {
            return new DevBoxAgentResponse(Ok: false, Error: $"SHA mismatch before push: expected '{expectedCommitSha}', actual HEAD is '{actualSha}'.");
        }
        var push = await RunGitWithAskPassAsync(targetRoot, ["push", "origin", $"HEAD:refs/heads/{safeBranch}"], gitToken, 300, ct).ConfigureAwait(false);
        return push.ExitCode == 0
            ? new DevBoxAgentResponse(Ok: true, CommitSha: actualSha, ActiveBranch: safeBranch)
            : new DevBoxAgentResponse(Ok: false, Error: push.Detail);
    }

    private Task<HostProcessResult> RunGitAsync(string workDir, string[] args, int timeoutSeconds = 120, CancellationToken ct = default)
        => runProcess("git", args, workDir, null, TimeSpan.FromSeconds(timeoutSeconds), ct);

    private async Task<HostProcessResult> RunGitWithAskPassAsync(
        string workDir, IReadOnlyList<string> args, string? token, int timeoutSeconds, CancellationToken ct)
    {
        var timeout = TimeSpan.FromSeconds(timeoutSeconds);
        if (string.IsNullOrWhiteSpace(token))
        {
            return await runProcess("git", [.. args], workDir, new Dictionary<string, string>(StringComparer.Ordinal) { ["GIT_TERMINAL_PROMPT"] = "0" }, timeout, ct).ConfigureAwait(false);
        }
        var tempDir = Directory.CreateTempSubdirectory("intochat-git-askpass-").FullName;
        try
        {
            var scriptPath = await WriteAskPassScriptAsync(tempDir, ct).ConfigureAwait(false);
            var env = new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["GIT_TERMINAL_PROMPT"] = "0", ["GIT_ASKPASS"] = scriptPath, ["INTOCHAT_EPHEMERAL_GIT_PASS"] = token,
            };
            return await runProcess("git", [.. args], workDir, env, timeout, ct).ConfigureAwait(false);
        }
        finally { CleanupTempAskPass(tempDir); }
    }

    private static async Task<string> WriteAskPassScriptAsync(string tempDir, CancellationToken ct)
    {
        if (OperatingSystem.IsWindows())
        {
            var winPath = Path.Combine(tempDir, "askpass.cmd");
            await File.WriteAllTextAsync(winPath, "@echo off\r\necho %INTOCHAT_EPHEMERAL_GIT_PASS%\r\n", Encoding.ASCII, ct).ConfigureAwait(false);
            return winPath;
        }
        var shPath = Path.Combine(tempDir, "askpass.sh");
        await File.WriteAllTextAsync(shPath, "#!/bin/sh\nprintf '%s\\n' \"$INTOCHAT_EPHEMERAL_GIT_PASS\"\n", Encoding.ASCII, ct).ConfigureAwait(false);
        File.SetUnixFileMode(shPath, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        return shPath;
    }

    private void CleanupTempAskPass(string tempDir)
    {
        try { if (Directory.Exists(tempDir)) { Directory.Delete(tempDir, recursive: true); } }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            logger.LogDebug(ex, "Could not clean up temporary askpass directory '{TempDir}'.", tempDir);
        }
    }

    private async Task EnsureGitAuthorAsync(string repoRoot, CancellationToken ct)
    {
        var name = await RunGitAsync(repoRoot, ["config", "--get", "user.name"], ct: ct).ConfigureAwait(false);
        if (name.ExitCode != 0 || string.IsNullOrWhiteSpace(name.Output)) { _ = await RunGitAsync(repoRoot, ["config", "user.name", "IntoChat DevBox"], ct: ct).ConfigureAwait(false); }
        var email = await RunGitAsync(repoRoot, ["config", "--get", "user.email"], ct: ct).ConfigureAwait(false);
        if (email.ExitCode != 0 || string.IsNullOrWhiteSpace(email.Output)) { _ = await RunGitAsync(repoRoot, ["config", "user.email", "devbox@intochat.local"], ct: ct).ConfigureAwait(false); }
    }

    private static string NormalizeRepoUrl(string raw)
    {
        if (raw.StartsWith("https://", StringComparison.OrdinalIgnoreCase)
            || raw.StartsWith("http://", StringComparison.OrdinalIgnoreCase)
            || raw.StartsWith("file://", StringComparison.OrdinalIgnoreCase))
        {
            if (Uri.TryCreate(raw, UriKind.Absolute, out var uri) && !string.IsNullOrEmpty(uri.UserInfo))
            {
                throw new ArgumentException("Repository URL must not embed credentials.");
            }
            return raw;
        }
        return !raw.Contains("://", StringComparison.Ordinal) && raw.Count(static c => c == '/') == 1 && !raw.Contains(' ')
            ? string.Create(CultureInfo.InvariantCulture, $"https://github.com/{raw}.git")
            : throw new ArgumentException($"Unsupported repository specification '{raw}'.");
    }

    private static string ValidateGitRef(string raw)
    {
        var trimmed = raw.Trim();
        return string.IsNullOrWhiteSpace(trimmed) || trimmed.StartsWith('-') || trimmed.Contains("..", StringComparison.Ordinal) || trimmed.Any(static c => char.IsWhiteSpace(c) || char.IsControl(c))
            ? throw new ArgumentException($"Invalid git ref '{raw}'.") : trimmed;
    }
}
