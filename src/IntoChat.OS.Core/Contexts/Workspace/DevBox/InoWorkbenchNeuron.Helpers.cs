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

internal sealed partial class InoWorkbenchNeuron
{
    private static string NormalizeTargetExperience(string? rawTarget)
    {
        if (string.IsNullOrWhiteSpace(rawTarget))
        {
            return "software-engineering";
        }

        var trimmed = rawTarget.Trim().TrimStart('@').ToLowerInvariant();
        if (trimmed.Length == 0)
        {
            return "software-engineering";
        }

        return trimmed switch
        {
            "intochat/software-engineering" or "into-chat/software-engineering" => "software-engineering",
            "intochat/creative-studio" or "into-chat/creative-studio" => "creative-studio",
            _ => trimmed,
        };
    }

    private static string NormalizeConversationId(string? rawConversationId)
    {
        if (string.IsNullOrWhiteSpace(rawConversationId))
        {
            return "main";
        }

        var trimmed = rawConversationId.Trim().TrimStart('/');
        const string prefix = "conversations/";
        if (trimmed.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
        {
            trimmed = trimmed[prefix.Length..].Trim();
        }

        return string.IsNullOrWhiteSpace(trimmed) ? "main" : trimmed.Replace('/', '-');
    }

    private static string FormatCommandTitle(string executable, string[] args)
    {
        var joined = args.Length == 0 ? executable.Trim() : $"{executable.Trim()} {string.Join(' ', args)}";
        return joined.Length <= 80 ? joined : joined[..80] + "â€¦";
    }

    private async Task<string?> TryBeginWorkAsync(string key, string title, int total, CancellationToken ct)
    {
        if (Context.ClassOf("ai.work") is null)
        {
            return null;
        }

        try
        {
            var snap = await Brain.Get<IWork>(IWork.DefaultKey)
                .Begin("ino.workbench", key, title, total, "system/ino-workbench", ct)
                .ConfigureAwait(true);
            return snap.WorkId;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger.LogDebug(ex, "Optional IWork.Begin skipped in InoWorkbenchNeuron for '{Key}'.", key);
            return null;
        }
    }

    private async Task TryFinishWorkAsync(string? workId, bool succeeded, string? error, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(workId) || Context.ClassOf("ai.work") is null)
        {
            return;
        }

        try
        {
            var work = Brain.Get<IWork>(IWork.DefaultKey);
            if (succeeded)
            {
                await work.Advance(workId, 1, 1, ct).ConfigureAwait(true);
                await work.Complete(workId, ct).ConfigureAwait(true);
            }
            else
            {
                await work.Fail(workId, error ?? "Workbench command failed.", ct).ConfigureAwait(true);
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger.LogDebug(ex, "Optional IWork finish skipped in InoWorkbenchNeuron for '{WorkId}'.", workId);
        }
    }

    private void RequireOwnerOrTrustedInoCaller()
    {
        var caller = RequireSameBrain();
        if (caller.Actor is Actor.Person or Actor.Kernel or Actor.Module or Actor.Agent)
        {
            return;
        }

        throw new UnauthorizedAccessException($"InoWorkbench refuses untrusted actor '{caller.Actor.GetType().Name}'.");
    }

    private string ResolveRepositoryRoot(string? explicitPath)
    {
        if (!string.IsNullOrWhiteSpace(explicitPath))
        {
            var full = Path.GetFullPath(explicitPath.Trim());
            if (!Directory.Exists(full))
            {
                throw new DirectoryNotFoundException($"Repository path '{full}' does not exist.");
            }
            return full;
        }

        if (!string.IsNullOrWhiteSpace(State.DefaultRepositoryPath) && Directory.Exists(State.DefaultRepositoryPath))
        {
            return State.DefaultRepositoryPath;
        }

        var configuredOsRepo = configuration?["IntoChatOS:Repositories:os"]
            ?? Environment.GetEnvironmentVariable("IntoChatOS__Repositories__os");
        if (!string.IsNullOrWhiteSpace(configuredOsRepo) && Directory.Exists(configuredOsRepo))
        {
            return Path.GetFullPath(configuredOsRepo);
        }

        var cwd = new DirectoryInfo(Environment.CurrentDirectory);
        while (cwd is not null)
        {
            if (Directory.Exists(Path.Combine(cwd.FullName, ".git")) || File.Exists(Path.Combine(cwd.FullName, ".git")))
            {
                return cwd.FullName;
            }
            cwd = cwd.Parent;
        }

        throw new InvalidOperationException("No local Git repository checkout was found. Pass repositoryPath explicitly.");
    }

    private string ResolveTargetDirectory(string? worktreeId, bool requireWorktreeForMutation)
    {
        if (string.IsNullOrWhiteSpace(worktreeId))
        {
            if (requireWorktreeForMutation)
            {
                throw new InvalidOperationException("Direct edits to the user's active checkout are blocked. Call PrepareWorktree first and pass its worktreeId.");
            }

            return ResolveRepositoryRoot(null);
        }

        return RequireWorktreeSession(worktreeId).WorktreePath;
    }

    private InoWorktreeSession RequireWorktreeSession(string worktreeId)
    {
        var trimmed = worktreeId.Trim();
        var session = State.Worktrees.FirstOrDefault(w =>
            string.Equals(w.WorktreeId, trimmed, StringComparison.OrdinalIgnoreCase)
            || string.Equals(w.BranchName, trimmed, StringComparison.OrdinalIgnoreCase));
        if (session is null || (!IsSlotSession(session) && !Directory.Exists(session.WorktreePath)))
        {
            throw new KeyNotFoundException($"Worktree '{worktreeId}' is not active. Call PrepareWorktree or ListWorktrees first.");
        }

        return session;
    }

    private static string ApplySingleReplacement(string original, string targetText, string replacementText, string relativePath)
    {
        var idx = original.IndexOf(targetText, StringComparison.Ordinal);
        if (idx >= 0)
        {
            return ReplaceFirst(original, targetText, replacementText);
        }

        var normOrig = original.Replace("\r\n", "\n", StringComparison.Ordinal);
        var normTarget = targetText.Replace("\r\n", "\n", StringComparison.Ordinal);
        if (!normOrig.Contains(normTarget, StringComparison.Ordinal))
        {
            throw new InvalidOperationException($"Target text was not found in '{relativePath}'. Read the file first to confirm exact lines.");
        }

        var normRepl = replacementText.Replace("\r\n", "\n", StringComparison.Ordinal);
        var updatedNorm = ReplaceFirst(normOrig, normTarget, normRepl);
        var usesCrLf = original.Contains("\r\n", StringComparison.Ordinal);
        return usesCrLf ? updatedNorm.Replace("\n", "\r\n", StringComparison.Ordinal) : updatedNorm;
    }

    private static void EnsureRelativeNotGitMetadata(string relativePath)
    {
        if (string.Equals(relativePath, ".git", StringComparison.OrdinalIgnoreCase)
            || relativePath.StartsWith(".git/", StringComparison.OrdinalIgnoreCase))
        {
            throw new SecurityException("Direct modification of .git metadata is prohibited.");
        }
    }

    private string ResolveWorktreesContainerDirectory(string repoRoot)
    {
        var home = configuration?["IntoChatOS:Home"] ?? Environment.GetEnvironmentVariable("IntoChatOS__Home");
        if (string.IsNullOrWhiteSpace(home))
        {
            home = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".intochat-aspire");
        }

        var repoHash = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(Path.GetFullPath(repoRoot))))[..8];
        var repoName = SanitizeGoalSlug(Path.GetFileName(repoRoot.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)));
        return Path.GetFullPath(Path.Combine(home, "ino-worktrees", $"{repoName}-{repoHash}"));
    }

    private async Task<string> ReadCurrentBranchOrHeadAsync(string repoRoot, CancellationToken ct)
    {
        var branchRes = await RunGitAsync(repoRoot, ["rev-parse", "--abbrev-ref", "HEAD"], ct).ConfigureAwait(true);
        if (branchRes.ExitCode == 0 && branchRes.Output.Trim() is { Length: > 0 } b && b != "HEAD")
        {
            return b;
        }

        return "HEAD";
    }

    private Task<HostProcessResult> RunGitAsync(string workDir, string[] args, CancellationToken ct, int timeoutSeconds = 120)
        => RunProcessWithTimeoutAsync("git", args, workDir, timeoutSeconds, ct);

    private async Task<HostProcessResult> RunProcessWithTimeoutAsync(
        string executable,
        string[] args,
        string workingDirectory,
        int timeoutSeconds,
        CancellationToken ct)
    {
        var timeout = TimeSpan.FromSeconds(Math.Clamp(timeoutSeconds, 5, 900));
        using var timeoutCts = new CancellationTokenSource(timeout, _clock);
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(ct, timeoutCts.Token);
        var env = new Dictionary<string, string>(StringComparer.Ordinal) { ["GIT_TERMINAL_PROMPT"] = "0" };
        return await processes.RunAsync(executable, args, workingDirectory, env, linked.Token).ConfigureAwait(true);
    }

    private static void EnsureNotGitPointerOrRestricted(string fullTarget, string worktreeRoot)
    {
        var rel = Path.GetRelativePath(worktreeRoot, fullTarget).Replace('\\', '/');
        if (string.Equals(rel, ".git", StringComparison.OrdinalIgnoreCase)
            || rel.StartsWith(".git/", StringComparison.OrdinalIgnoreCase))
        {
            throw new SecurityException("Direct modification of .git metadata is prohibited.");
        }
    }

    private static string NormalizeRelative(string raw)
        => raw.Trim().Replace('\\', '/').TrimStart('/');

    private static string ReplaceFirst(string source, string target, string replacement)
    {
        var pos = source.IndexOf(target, StringComparison.Ordinal);
        return pos < 0 ? source : string.Concat(source.AsSpan(0, pos), replacement, source.AsSpan(pos + target.Length));
    }

    private static string SanitizeGoalSlug(string raw)
    {
        var sb = new StringBuilder(raw.Length);
        var prevDash = true;
        foreach (var ch in raw)
        {
            if (char.IsAsciiLetterOrDigit(ch))
            {
                sb.Append(char.ToLowerInvariant(ch));
                prevDash = false;
            }
            else if (!prevDash)
            {
                sb.Append('-');
                prevDash = true;
            }
        }

        var slug = sb.ToString().Trim('-');
        if (slug.Length == 0) { slug = "change"; }
        return slug.Length <= 36 ? slug : slug[..36].TrimEnd('-');
    }

    private static string ValidateGitRef(string raw)
    {
        var trimmed = raw.Trim();
        if (string.IsNullOrWhiteSpace(trimmed)
            || trimmed.StartsWith('-')
            || trimmed.Contains("..", StringComparison.Ordinal)
            || trimmed.Any(static c => char.IsWhiteSpace(c) || char.IsControl(c)))
        {
            throw new ArgumentException($"Invalid git ref '{raw}'.", nameof(raw));
        }
        return trimmed;
    }

    private static string StripUrlCredentials(string rawUrl)
    {
        if (Uri.TryCreate(rawUrl, UriKind.Absolute, out var uri) && !string.IsNullOrEmpty(uri.UserInfo))
        {
            var builder = new UriBuilder(uri) { UserName = string.Empty, Password = string.Empty };
            return builder.Uri.ToString();
        }
        return rawUrl;
    }

    private static bool IsLocalFilesystemRemote(string remoteUrl)
    {
        var u = remoteUrl.Trim();
        if (u.StartsWith("https://", StringComparison.OrdinalIgnoreCase)
            || u.StartsWith("http://", StringComparison.OrdinalIgnoreCase)
            || u.StartsWith("ssh://", StringComparison.OrdinalIgnoreCase)
            || u.StartsWith("git@", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        return u.StartsWith("file://", StringComparison.OrdinalIgnoreCase)
            || Path.IsPathRooted(u)
            || Directory.Exists(u);
    }

    private static string NewJobId() => "inowb-" + Guid.NewGuid().ToString("N")[..10];
}
