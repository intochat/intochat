using System.Globalization;
using System.Security;
using System.Text;
using DigitalBrain.Capabilities.Storage.Confinement;
using IntoChat.OS.Modules.Apps.DevBox;

namespace IntoChat.OS.Sandbox.DevBox;

internal static class DevBoxWorkspacePaths
{
    public const int MaxOutputChars = 64_000;

    public static string ResolveRepoRoot(DevBoxAgentRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        var normalizedBase = ResolveBaseWorkspacesRoot();
        Directory.CreateDirectory(normalizedBase);
        if (string.IsNullOrWhiteSpace(request.WorkspaceRoot))
        {
            var brainSeg = SanitizeSegment(string.IsNullOrWhiteSpace(request.BrainId) ? "default" : request.BrainId);
            var keySeg = SanitizeSegment(string.IsNullOrWhiteSpace(request.DevBoxKey) ? "main" : request.DevBoxKey);
            var combined = ResolveUnderConfinement(normalizedBase, Path.Combine(brainSeg, keySeg));
            Directory.CreateDirectory(combined);
            return combined;
        }

        var rawRoot = request.WorkspaceRoot.Trim();
        if (rawRoot.Contains('\0', StringComparison.Ordinal) || rawRoot.Any(static ch => ch < ' ' || ch == '\u007f'))
        {
            throw new SecurityException("WorkspaceRoot contains invalid control characters.");
        }

        return ResolveConfinedRemoteWorkspaceRoot(normalizedBase, rawRoot);
    }

    public static string ResolveTargetRoot(string repoRoot, string? worktreeId)
    {
        if (string.IsNullOrWhiteSpace(worktreeId))
        {
            return repoRoot;
        }

        var wtSeg = SanitizeSegment(worktreeId);
        var wtPath = ResolveUnderConfinement(repoRoot, Path.Combine(".worktrees", wtSeg));
        if (!Directory.Exists(wtPath))
        {
            throw new DirectoryNotFoundException($"Worktree '{worktreeId}' does not exist under workspace.");
        }

        return wtPath;
    }

    public static string ResolveConfinedTarget(string root, string? rawRelative, bool allowRoot)
    {
        var trimmed = (rawRelative ?? string.Empty).Trim();
        if (trimmed.Length == 0 || string.Equals(trimmed, ".", StringComparison.Ordinal))
        {
            if (!allowRoot)
            {
                throw new SecurityException("A non-root relative path is required.");
            }

            PathConfinement.RequireNoLinks(root);
            return root;
        }

        if (!PathConfinement.TryNormalizeRelative(trimmed, out var safeRel))
        {
            throw new SecurityException($"Path gate rejected invalid or escaping path '{rawRelative}'.");
        }

        return ResolveUnderConfinement(root, safeRel);
    }

    public static string ResolveUnderConfinement(string baseRoot, string relative)
    {
        try
        {
            return PathConfinement.ResolveUnder(baseRoot, relative, refuseLinks: true);
        }
        catch (ConfinementDenied ex)
        {
            throw new SecurityException(ex.Message, ex);
        }
    }

    public static string NormalizeRepoUrl(string raw)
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

        if (!raw.Contains("://", StringComparison.Ordinal) && raw.Count(static c => c == '/') == 1 && !raw.Contains(' '))
        {
            return string.Create(CultureInfo.InvariantCulture, $"https://github.com/{raw}.git");
        }

        throw new ArgumentException($"Unsupported repository specification '{raw}'.");
    }

    public static string ValidateGitRef(string raw)
    {
        var trimmed = raw.Trim();
        if (string.IsNullOrWhiteSpace(trimmed)
            || trimmed.StartsWith('-')
            || trimmed.Contains("..", StringComparison.Ordinal)
            || trimmed.Any(static c => char.IsWhiteSpace(c) || char.IsControl(c)))
        {
            throw new ArgumentException($"Invalid git ref '{raw}'.");
        }

        return trimmed;
    }

    public static string SanitizeSegment(string raw)
    {
        var sb = new StringBuilder(raw.Length);
        foreach (var ch in raw)
        {
            sb.Append(char.IsAsciiLetterOrDigit(ch) || ch is '-' or '_' ? char.ToLowerInvariant(ch) : '-');
        }

        var cleaned = sb.ToString().Trim('-');
        return cleaned.Length == 0 ? "default" : (cleaned.Length <= 64 ? cleaned : cleaned[..64]);
    }

    public static string Clip(string text)
        => text.Length <= MaxOutputChars ? text : text[..MaxOutputChars];

    private static string ResolveBaseWorkspacesRoot()
    {
        var baseRoot = Environment.GetEnvironmentVariable("INTOCHAT_DEVBOX_WORKSPACES_ROOT");
        if (string.IsNullOrWhiteSpace(baseRoot))
        {
            baseRoot = Directory.Exists("/workspaces")
                ? "/workspaces"
                : Path.Combine(Path.GetTempPath(), "intochat-devbox-workspaces");
        }

        return PathConfinement.Normalize(baseRoot);
    }

    private static string ResolveConfinedRemoteWorkspaceRoot(string normalizedBase, string rawRoot)
    {
        if (Path.IsPathRooted(rawRoot))
        {
            return ResolveRootedUnderBase(normalizedBase, rawRoot);
        }

        if (!PathConfinement.TryNormalizeRelative(rawRoot, out var safeRel))
        {
            throw new SecurityException($"WorkspaceRoot '{rawRoot}' escaped base workspaces root '{normalizedBase}'.");
        }

        var resolved = ResolveUnderConfinement(normalizedBase, safeRel);
        Directory.CreateDirectory(resolved);
        return resolved;
    }

    private static string ResolveRootedUnderBase(string normalizedBase, string rawRoot)
    {
        var candidate = PathConfinement.Normalize(rawRoot);
        if (!PathConfinement.IsInside(candidate, normalizedBase))
        {
            throw new SecurityException($"WorkspaceRoot '{rawRoot}' escapes base workspaces root '{normalizedBase}'.");
        }

        var comparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        if (string.Equals(candidate, normalizedBase, comparison))
        {
            throw new SecurityException($"WorkspaceRoot '{rawRoot}' must target a subdirectory inside '{normalizedBase}'.");
        }

        var resolvedRooted = ResolveUnderConfinement(normalizedBase, Path.GetRelativePath(normalizedBase, candidate));
        Directory.CreateDirectory(resolvedRooted);
        return resolvedRooted;
    }
}
