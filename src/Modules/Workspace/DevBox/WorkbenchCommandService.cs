using System.Globalization;
using System.Security;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using DigitalBrain.Capabilities.Storage.Confinement;
using IntoChat.OS.Host.Execution;
using IntoChat.OS.Modules.Apps.DevBox;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;

namespace IntoChat.OS.Modules.Workspace.DevBox;

internal sealed partial class WorkbenchCommandService(
    IProcessRunner processes,
    IConfiguration? configuration,
    TimeProvider clock,
    ILogger? logger)
{
    public const int MaxGrainSubprocessSeconds = 100;

    [GeneratedRegex(@"^(?<indent>\s*)(?:abstract\s+|sealed\s+|base\s+|final\s+|interface\s+|mixin\s+)*(?<kind>class|mixin|enum|extension|typedef)\s+(?<name>[A-Za-z_][A-Za-z0-9_]*)", RegexOptions.CultureInvariant)]
    private static partial Regex DartTypeRegex();

    [GeneratedRegex(@"^\s*(?:@override\s+)?(?:static\s+)?(?:Future<[^>]+>|Stream<[^>]+>|Widget|[A-Za-z_][A-Za-z0-9_<>,?]*)\s+(?<name>[a-z_][A-Za-z0-9_]*)\s*\(", RegexOptions.CultureInvariant)]
    private static partial Regex DartMethodRegex();

    public async Task<InoWorktreeSession> PrepareLocalWorktreeAsync(
        string goal, string? repositoryPath, string? baseRef, string? defaultRepoPath, CancellationToken ct)
    {
        var repoRoot = ResolveRepositoryRoot(repositoryPath, defaultRepoPath);
        var slug = SanitizeGoalSlug(goal);
        var shortId = Guid.NewGuid().ToString("N")[..6];
        var branchName = $"ino/{slug}-{shortId}";
        var worktreeId = $"wt-{slug}-{shortId}";
        var resolvedBase = string.IsNullOrWhiteSpace(baseRef) ? await ReadCurrentBranchOrHeadAsync(repoRoot, ct).ConfigureAwait(false) : ValidateGitRef(baseRef);
        var baseShaRes = await RunGitAsync(repoRoot, ["rev-parse", "--verify", $"{resolvedBase}^{{commit}}"], ct).ConfigureAwait(false);
        if (baseShaRes.ExitCode != 0)
        {
            throw new InvalidOperationException($"Could not resolve base ref '{resolvedBase}' in '{repoRoot}': {baseShaRes.Error}");
        }
        var baseSha = baseShaRes.Output.Trim();
        var wtPath = await CreateLocalWorktreeDirAsync(repoRoot, worktreeId, branchName, baseSha, ct).ConfigureAwait(false);
        var originRes = await RunGitAsync(repoRoot, ["remote", "get-url", "origin"], ct).ConfigureAwait(false);
        var originUrl = originRes.ExitCode == 0 && !string.IsNullOrWhiteSpace(originRes.Output) ? StripUrlCredentials(originRes.Output.Trim()) : null;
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
        return addRes.ExitCode == 0 ? wtPath
            : throw new InvalidOperationException($"Failed creating isolated worktree '{branchName}' at '{wtPath}': {addRes.Error}");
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
            {
                logger?.LogDebug(ex, "Best-effort worktree directory delete skipped for {Path}.", match.WorktreePath);
            }
        }
    }

    public async Task<InoWorktreeCommitResult> CommitAndPushLocalAsync(
        InoWorktreeSession session, string commitMessage, bool pushToRemote, CancellationToken ct)
    {
        var dotGitPath = Path.Combine(session.WorktreePath, ".git");
        if (!File.Exists(dotGitPath) || (File.GetAttributes(dotGitPath) & (FileAttributes.Directory | FileAttributes.ReparsePoint)) != 0)
        {
            throw new SecurityException($"Worktree '{session.WorktreePath}' failed .git pointer integrity check.");
        }
        var commitErr = await CommitLocalChangesAsync(session, commitMessage, ct).ConfigureAwait(false);
        if (commitErr is not null) { return commitErr; }
        var commitSha = (await RunGitAsync(session.WorktreePath, ["rev-parse", "HEAD"], ct).ConfigureAwait(false)).Output.Trim();
        var filesRes = await RunGitAsync(session.WorktreePath, ["diff", "--name-only", $"{session.BaseSha}..{commitSha}"], ct).ConfigureAwait(false);
        var changedFiles = filesRes.ExitCode == 0 ? filesRes.Output.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries) : [];
        var diffRes = await RunGitAsync(session.WorktreePath, ["diff", "--stat", $"{session.BaseSha}..{commitSha}"], ct).ConfigureAwait(false);
        var diffPreview = diffRes.ExitCode == 0 ? diffRes.Output.Trim() : string.Empty;
        if (!pushToRemote)
        {
            return new InoWorktreeCommitResult(true, session.BranchName, commitSha, changedFiles, diffPreview, false, null, "Committed cleanly in isolated worktree.");
        }
        return await PushLocalBranchAsync(session, commitSha, changedFiles, diffPreview, ct).ConfigureAwait(false);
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
        {
            return new(false, session.BranchName, headBefore, [], "", false, null, "No modified files in worktree to commit.");
        }
        return null;
    }

    private async Task<InoWorktreeCommitResult> PushLocalBranchAsync(
        InoWorktreeSession session, string commitSha, string[] changedFiles, string diffPreview, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(session.OriginUrl))
        {
            return new(true, session.BranchName, commitSha, changedFiles, diffPreview, false, null, "Committed in worktree; skipped remote push because repository has no 'origin' remote configured.");
        }
        var remoteRef = $"refs/heads/{session.BranchName}";
        string[] args = IsLocalFilesystemRemote(session.OriginUrl)
            ? ["-c", "protocol.file.allow=always", "push", "--porcelain", "--no-verify", "origin", $"{commitSha}:{remoteRef}"]
            : ["push", "--porcelain", "--no-verify", "origin", $"{commitSha}:{remoteRef}"];
        var pushRes = await RunGitAsync(session.WorktreePath, args, ct, 180).ConfigureAwait(false);
        if (pushRes.ExitCode != 0)
        {
            return new(false, session.BranchName, commitSha, changedFiles, diffPreview, false, remoteRef,
                $"Commit {commitSha[..Math.Min(8, commitSha.Length)]} created, but git push failed: {pushRes.Error}");
        }
        return new(true, session.BranchName, commitSha, changedFiles, diffPreview, true, remoteRef,
            $"Committed {commitSha[..Math.Min(8, commitSha.Length)]} and pushed '{session.BranchName}' to origin ({remoteRef}).");
    }

    public static InoDartOutlineItem[] ParseDartOutline(string text)
    {
        var lines = text.Split('\n');
        var items = new List<InoDartOutlineItem>();
        for (var i = 0; i < lines.Length; i++)
        {
            var rawLine = lines[i].TrimEnd('\r');
            var typeMatch = DartTypeRegex().Match(rawLine);
            if (typeMatch.Success) { items.Add(new(typeMatch.Groups["kind"].Value, typeMatch.Groups["name"].Value, rawLine.Trim().TrimEnd('{').Trim(), i + 1)); continue; }
            var methodMatch = DartMethodRegex().Match(rawLine);
            if (methodMatch.Success && methodMatch.Groups["name"].Value is var name and not ("if" or "for" or "while" or "switch" or "catch" or "return"))
            {
                items.Add(new("method", name, rawLine.Trim().TrimEnd('{').Trim(), i + 1));
            }
        }
        return [.. items];
    }

    public async Task<InoDartDiagnostic[]> DartAnalyzeAsync(string root, string subDirectory, CancellationToken ct)
    {
        var targetDir = string.IsNullOrWhiteSpace(subDirectory) || subDirectory == "."
            ? root : PathConfinement.ResolveUnder(root, NormalizeRelative(subDirectory), refuseLinks: true);
        if (!Directory.Exists(targetDir)) { return []; }
        var dartExe = ExecutableLocator.Resolve("dart");
        var isBatch = dartExe.EndsWith(".bat", StringComparison.OrdinalIgnoreCase) || dartExe.EndsWith(".cmd", StringComparison.OrdinalIgnoreCase);
        var cmdRes = await RunProcessAsync(isBatch ? "cmd.exe" : dartExe, isBatch ? ["/c", dartExe, "analyze", "--format=machine"] : ["analyze", "--format=machine"], targetDir, MaxGrainSubprocessSeconds, ct).ConfigureAwait(false);
        return ParseDartDiagnostics(root, cmdRes.Output + "\n" + cmdRes.Error);
    }

    private static InoDartDiagnostic[] ParseDartDiagnostics(string root, string combined)
    {
        var diags = new List<InoDartDiagnostic>();
        foreach (var line in combined.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var p = line.Split('|');
            if (p.Length >= 8 && int.TryParse(p[4], NumberStyles.Integer, CultureInfo.InvariantCulture, out var ln) && int.TryParse(p[5], NumberStyles.Integer, CultureInfo.InvariantCulture, out var col))
            {
                var rel = Path.IsPathRooted(p[3]) ? Path.GetRelativePath(root, p[3]).Replace('\\', '/') : p[3].Replace('\\', '/');
                diags.Add(new InoDartDiagnostic(p[2], p[0], string.Join("|", p.Skip(7)), rel, ln, col));
            }
        }
        return [.. diags];
    }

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
        var repoName = SanitizeGoalSlug(Path.GetFileName(repoRoot.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)));
        return Path.GetFullPath(Path.Combine(home, "ino-worktrees", $"{repoName}-{repoHash}"));
    }

    private async Task<string> ReadCurrentBranchOrHeadAsync(string repoRoot, CancellationToken ct)
    {
        var r = await RunGitAsync(repoRoot, ["rev-parse", "--abbrev-ref", "HEAD"], ct).ConfigureAwait(false);
        return r.ExitCode == 0 && r.Output.Trim() is { Length: > 0 } b && b != "HEAD" ? b : "HEAD";
    }

    private Task<HostProcessResult> RunGitAsync(string workDir, string[] args, CancellationToken ct, int timeoutSeconds = 120)
        => RunProcessAsync("git", args, workDir, timeoutSeconds, ct);

    private async Task<HostProcessResult> RunProcessAsync(string exe, string[] args, string workDir, int timeoutSec, CancellationToken ct)
    {
        using var timeoutCts = new CancellationTokenSource(TimeSpan.FromSeconds(Math.Clamp(timeoutSec, 5, 900)), clock);
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(ct, timeoutCts.Token);
        return await processes.RunAsync(exe, args, workDir, new Dictionary<string, string>(StringComparer.Ordinal) { ["GIT_TERMINAL_PROMPT"] = "0" }, linked.Token).ConfigureAwait(false);
    }

    public static string ApplySingleReplacement(string original, string target, string replacement, string relPath)
    {
        if (original.Contains(target, StringComparison.Ordinal)) { return ReplaceFirst(original, target, replacement); }
        var normOrig = original.Replace("\r\n", "\n", StringComparison.Ordinal);
        var normTarget = target.Replace("\r\n", "\n", StringComparison.Ordinal);
        if (!normOrig.Contains(normTarget, StringComparison.Ordinal))
        {
            throw new InvalidOperationException($"Target text was not found in '{relPath}'. Read the file first to confirm exact lines.");
        }
        var updatedNorm = ReplaceFirst(normOrig, normTarget, replacement.Replace("\r\n", "\n", StringComparison.Ordinal));
        return original.Contains("\r\n", StringComparison.Ordinal) ? updatedNorm.Replace("\n", "\r\n", StringComparison.Ordinal) : updatedNorm;
    }

    public static void EnsureRelativeNotGitMetadata(string rel)
    {
        if (string.Equals(rel, ".git", StringComparison.OrdinalIgnoreCase) || rel.StartsWith(".git/", StringComparison.OrdinalIgnoreCase))
        {
            throw new SecurityException("Direct modification of .git metadata is prohibited.");
        }
    }

    public static void EnsureNotGitPointerOrRestricted(string fullTarget, string worktreeRoot)
        => EnsureRelativeNotGitMetadata(Path.GetRelativePath(worktreeRoot, fullTarget).Replace('\\', '/'));

    public static string NormalizeRelative(string raw) => raw.Trim().Replace('\\', '/').TrimStart('/');
    private static string ReplaceFirst(string src, string target, string repl)
        => src.IndexOf(target, StringComparison.Ordinal) is >= 0 and var pos ? string.Concat(src.AsSpan(0, pos), repl, src.AsSpan(pos + target.Length)) : src;

    public static string SanitizeGoalSlug(string raw)
    {
        var sb = new StringBuilder(raw.Length);
        var prevDash = true;
        foreach (var ch in raw)
        {
            if (char.IsAsciiLetterOrDigit(ch)) { sb.Append(char.ToLowerInvariant(ch)); prevDash = false; }
            else if (!prevDash) { sb.Append('-'); prevDash = true; }
        }
        var slug = sb.ToString().Trim('-');
        if (slug.Length == 0) { slug = "change"; }
        return slug.Length <= 36 ? slug : slug[..36].TrimEnd('-');
    }

    public static string ValidateGitRef(string raw)
    {
        var trimmed = raw.Trim();
        return string.IsNullOrWhiteSpace(trimmed) || trimmed.StartsWith('-') || trimmed.Contains("..", StringComparison.Ordinal) || trimmed.Any(static c => char.IsWhiteSpace(c) || char.IsControl(c))
            ? throw new ArgumentException($"Invalid git ref '{raw}'.", nameof(raw)) : trimmed;
    }

    public static string StripUrlCredentials(string rawUrl)
        => Uri.TryCreate(rawUrl, UriKind.Absolute, out var uri) && !string.IsNullOrEmpty(uri.UserInfo)
            ? new UriBuilder(uri) { UserName = string.Empty, Password = string.Empty }.Uri.ToString() : rawUrl;

    private static bool IsLocalFilesystemRemote(string remoteUrl)
    {
        var u = remoteUrl.Trim();
        return !(u.StartsWith("https://", StringComparison.OrdinalIgnoreCase) || u.StartsWith("http://", StringComparison.OrdinalIgnoreCase)
            || u.StartsWith("ssh://", StringComparison.OrdinalIgnoreCase) || u.StartsWith("git@", StringComparison.OrdinalIgnoreCase))
            && (u.StartsWith("file://", StringComparison.OrdinalIgnoreCase) || Path.IsPathRooted(u) || Directory.Exists(u));
    }

    public static string NormalizeTargetExperience(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) { return "software-engineering"; }
        var trimmed = raw.Trim().TrimStart('@').ToLowerInvariant();
        return trimmed switch
        {
            "" or "intochat/software-engineering" or "into-chat/software-engineering" => "software-engineering",
            "intochat/creative-studio" or "into-chat/creative-studio" => "creative-studio",
            _ => trimmed,
        };
    }

    public static string NormalizeConversationId(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) { return "main"; }
        var trimmed = raw.Trim().TrimStart('/');
        if (trimmed.StartsWith("conversations/", StringComparison.OrdinalIgnoreCase)) { trimmed = trimmed["conversations/".Length..].Trim(); }
        return string.IsNullOrWhiteSpace(trimmed) ? "main" : trimmed.Replace('/', '-');
    }

    public static string FormatCommandTitle(string executable, string[] args)
    {
        var joined = args.Length == 0 ? executable.Trim() : $"{executable.Trim()} {string.Join(' ', args)}";
        return joined.Length <= 80 ? joined : joined[..80] + "…";
    }
}
