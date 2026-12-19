using System.Security;
using System.Text;
using DigitalBrain.Capabilities.Storage.Confinement;
using IntoChat.OS.Modules.Apps.DevBox;

namespace IntoChat.OS.Modules.Workspace.DevBox;

internal static class DevBoxPathResolver
{
    private const int MaxOutputChars = 64_000;
    private static readonly UTF8Encoding Utf8NoBom = new(encoderShouldEmitUTF8Identifier: false);
    private static readonly string[] DangerousPosixPrefixes = ["/etc", "/proc", "/sys", "/root", "/dev", "/boot"];
    private static readonly string[] DangerousRootFolderNames = ["Windows", "Program Files", "Program Files (x86)"];
    private static readonly string[] DangerousSegments = [".ssh", ".aws", ".gnupg"];

    internal static string ResolveRepoRoot(DevBoxAgentRequest request, bool allowExplicitLocalOwnerRoot)
    {
        ArgumentNullException.ThrowIfNull(request);
        var normalizedBase = ResolveBaseWorkspacesRoot();
        if (string.IsNullOrWhiteSpace(request.WorkspaceRoot))
        {
            Directory.CreateDirectory(normalizedBase);
            var combined = PathConfinement.ResolveUnder(normalizedBase,
                Path.Combine(SanitizeSegment(string.IsNullOrWhiteSpace(request.BrainId) ? "default" : request.BrainId),
                    SanitizeSegment(string.IsNullOrWhiteSpace(request.DevBoxKey) ? "main" : request.DevBoxKey)),
                refuseLinks: true);
            Directory.CreateDirectory(combined);
            return combined;
        }
        var rawRoot = request.WorkspaceRoot.Trim();
        if (rawRoot.Contains('\0', StringComparison.Ordinal) || rawRoot.Any(static ch => ch < ' ' || ch == '\u007f'))
        {
            throw new SecurityException("WorkspaceRoot contains invalid control characters.");
        }
        if (!allowExplicitLocalOwnerRoot)
        {
            Directory.CreateDirectory(normalizedBase);
            return ResolveConfinedRemoteWorkspaceRoot(normalizedBase, rawRoot);
        }
        return ResolveLocalOwnerWorkspaceRoot(normalizedBase, rawRoot);
    }

    private static string ResolveBaseWorkspacesRoot()
    {
        var baseRoot = Environment.GetEnvironmentVariable("INTOCHAT_DEVBOX_WORKSPACES_ROOT");
        if (string.IsNullOrWhiteSpace(baseRoot))
        {
            baseRoot = Directory.Exists("/workspaces") ? "/workspaces" : Path.Combine(Path.GetTempPath(), "intochat-devbox-workspaces");
        }
        return PathConfinement.Normalize(baseRoot);
    }

    private static string ResolveConfinedRemoteWorkspaceRoot(string normalizedBase, string rawRoot)
    {
        if (Path.IsPathRooted(rawRoot))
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
        if (!PathConfinement.TryNormalizeRelative(rawRoot, out var safeRel))
        {
            throw new SecurityException($"WorkspaceRoot '{rawRoot}' escaped base workspaces root '{normalizedBase}'.");
        }
        var resolved = ResolveUnderConfinement(normalizedBase, safeRel);
        Directory.CreateDirectory(resolved);
        return resolved;
    }

    private static string ResolveLocalOwnerWorkspaceRoot(string normalizedBase, string rawRoot)
    {
        var backslashNormalized = rawRoot.Replace('/', '\\');
        if (backslashNormalized.StartsWith(@"\\?\", StringComparison.Ordinal) || backslashNormalized.StartsWith(@"\\.\", StringComparison.Ordinal))
        {
            throw new SecurityException($"WorkspaceRoot '{rawRoot}' cannot use an extended device path.");
        }
        var forwardRaw = rawRoot.Replace('\\', '/').TrimEnd('/');
        if (forwardRaw.Length == 0) { throw new SecurityException("WorkspaceRoot cannot be the filesystem root."); }
        if (IsDangerousPosixPath(forwardRaw)) { throw new SecurityException($"WorkspaceRoot '{rawRoot}' targets a restricted system directory."); }
        if (!Path.IsPathRooted(rawRoot))
        {
            if (!PathConfinement.TryNormalizeRelative(rawRoot, out var safeRel))
            {
                throw new SecurityException($"WorkspaceRoot '{rawRoot}' escaped base workspaces root '{normalizedBase}'.");
            }
            Directory.CreateDirectory(normalizedBase);
            var resolvedRel = ResolveUnderConfinement(normalizedBase, safeRel);
            EnsureNotDangerousLocalRoot(resolvedRel);
            Directory.CreateDirectory(resolvedRel);
            return resolvedRel;
        }
        var custom = PathConfinement.Normalize(rawRoot);
        EnsureNotDangerousLocalRoot(custom);
        PathConfinement.RequireNoLinks(custom);
        Directory.CreateDirectory(custom);
        return custom;
    }

    private static void EnsureNotDangerousLocalRoot(string normalizedPath)
    {
        var pathRoot = Path.GetPathRoot(normalizedPath);
        var comparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        if (!string.IsNullOrEmpty(pathRoot) && string.Equals(normalizedPath, PathConfinement.Normalize(pathRoot), comparison))
        {
            throw new SecurityException($"WorkspaceRoot '{normalizedPath}' cannot be a filesystem root.");
        }
        if (IsDangerousPosixPath(normalizedPath.Replace('\\', '/')))
        {
            throw new SecurityException($"WorkspaceRoot '{normalizedPath}' targets a restricted system directory.");
        }
        EnsureNotSpecialOrDangerousSegment(normalizedPath, pathRoot);
    }

    private static void EnsureNotSpecialOrDangerousSegment(string normalizedPath, string? pathRoot)
    {
        Environment.SpecialFolder[] specials =
        [
            Environment.SpecialFolder.Windows, Environment.SpecialFolder.ProgramFiles, Environment.SpecialFolder.ProgramFilesX86,
            Environment.SpecialFolder.System, Environment.SpecialFolder.SystemX86,
            Environment.SpecialFolder.CommonProgramFiles, Environment.SpecialFolder.CommonProgramFilesX86,
        ];
        foreach (var special in specials)
        {
            var folder = Environment.GetFolderPath(special);
            if (!string.IsNullOrWhiteSpace(folder) && PathConfinement.IsInside(normalizedPath, PathConfinement.Normalize(folder)))
            {
                throw new SecurityException($"WorkspaceRoot '{normalizedPath}' targets a restricted system directory.");
            }
        }
        var relative = string.IsNullOrEmpty(pathRoot) ? normalizedPath : normalizedPath[pathRoot.Length..];
        var segments = relative.Split(['\\', '/'], StringSplitOptions.RemoveEmptyEntries);
        if (segments.Length > 0 && DangerousRootFolderNames.Any(n => string.Equals(segments[0], n, StringComparison.OrdinalIgnoreCase)))
        {
            throw new SecurityException($"WorkspaceRoot '{normalizedPath}' targets a restricted system directory.");
        }
        foreach (var segment in segments)
        {
            if (DangerousSegments.Any(d => string.Equals(segment, d, StringComparison.OrdinalIgnoreCase)))
            {
                throw new SecurityException($"WorkspaceRoot '{normalizedPath}' targets a restricted directory segment '{segment}'.");
            }
        }
    }

    private static bool IsDangerousPosixPath(string forwardPath)
    {
        var trimmed = forwardPath.TrimEnd('/');
        return DangerousPosixPrefixes.Any(p => string.Equals(trimmed, p, StringComparison.OrdinalIgnoreCase) || trimmed.StartsWith(p + "/", StringComparison.OrdinalIgnoreCase));
    }

    private static string ResolveUnderConfinement(string baseRoot, string relative)
    {
        try { return PathConfinement.ResolveUnder(baseRoot, relative, refuseLinks: true); }
        catch (ConfinementDenied ex) { throw new SecurityException(ex.Message, ex); }
    }

    internal static string ResolveTargetRoot(string repoRoot, string? worktreeId)
    {
        if (string.IsNullOrWhiteSpace(worktreeId)) { return repoRoot; }
        var wtPath = PathConfinement.ResolveUnder(repoRoot, Path.Combine(".worktrees", SanitizeSegment(worktreeId)), refuseLinks: true);
        return Directory.Exists(wtPath) ? wtPath : throw new DirectoryNotFoundException($"Worktree '{worktreeId}' does not exist under workspace.");
    }

    internal static string ResolveConfinedTarget(string root, string? rawRelative, bool allowRoot)
    {
        var trimmed = (rawRelative ?? string.Empty).Trim();
        if (trimmed.Length == 0 || string.Equals(trimmed, ".", StringComparison.Ordinal))
        {
            if (!allowRoot) { throw new SecurityException("A non-root relative path is required."); }
            PathConfinement.RequireNoLinks(root);
            return root;
        }
        if (!PathConfinement.TryNormalizeRelative(trimmed, out var safeRel))
        {
            throw new SecurityException($"Path gate rejected invalid or escaping path '{rawRelative}'.");
        }
        return PathConfinement.ResolveUnder(root, safeRel, refuseLinks: true);
    }

    internal static DevBoxAgentResponse ListFiles(string targetRoot, string? relativeDir)
    {
        var dir = ResolveConfinedTarget(targetRoot, relativeDir, allowRoot: true);
        if (!Directory.Exists(dir)) { return new DevBoxAgentResponse(Ok: false, Error: "Directory does not exist inside workspace."); }
        var entries = new List<string>();
        foreach (var item in new DirectoryInfo(dir).EnumerateFileSystemInfos())
        {
            if (item.Attributes.HasFlag(FileAttributes.ReparsePoint)) { continue; }
            var rel = Path.GetRelativePath(targetRoot, item.FullName).Replace('\\', '/');
            entries.Add(item is DirectoryInfo ? rel + "/" : rel);
        }
        entries.Sort(StringComparer.Ordinal);
        return new DevBoxAgentResponse(Ok: true, Files: [.. entries]);
    }

    internal static async Task<DevBoxAgentResponse> ReadFileAsync(string targetRoot, string? relativePath, CancellationToken ct)
    {
        var full = ResolveConfinedTarget(targetRoot, relativePath, allowRoot: false);
        if (!File.Exists(full)) { return new DevBoxAgentResponse(Ok: false, Error: $"File '{relativePath}' does not exist."); }
        return new DevBoxAgentResponse(Ok: true, Content: await File.ReadAllTextAsync(full, Utf8NoBom, ct).ConfigureAwait(false));
    }

    internal static async Task<DevBoxAgentResponse> WriteFileAsync(string targetRoot, string? relativePath, string content, CancellationToken ct)
    {
        var full = ResolveConfinedTarget(targetRoot, relativePath, allowRoot: false);
        var parent = Path.GetDirectoryName(full);
        if (!string.IsNullOrEmpty(parent))
        {
            Directory.CreateDirectory(parent);
            PathConfinement.RequireNoLinksBelow(targetRoot, parent);
        }
        await File.WriteAllTextAsync(full, content, Utf8NoBom, ct).ConfigureAwait(false);
        return new DevBoxAgentResponse(Ok: true);
    }

    internal static string SanitizeSegment(string raw)
    {
        var sb = new StringBuilder(raw.Length);
        foreach (var ch in raw) { sb.Append(char.IsAsciiLetterOrDigit(ch) || ch is '-' or '_' ? char.ToLowerInvariant(ch) : '-'); }
        var cleaned = sb.ToString().Trim('-');
        return cleaned.Length == 0 ? "default" : (cleaned.Length <= 64 ? cleaned : cleaned[..64]);
    }

    internal static string Clip(string text) => text.Length <= MaxOutputChars ? text : text[..MaxOutputChars];
}
