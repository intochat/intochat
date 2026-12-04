namespace IntoChat.OS.Modules.Sqlite;

internal static class SqlitePathGuard
{
    private static readonly string[] AllowedExtensions = [".sqlite", ".db", ".sqlite3"];

    public static string ValidateAndCanonicalize(string rawPath, IReadOnlyList<string> allowedRoots)
    {
        if (string.IsNullOrWhiteSpace(rawPath))
        {
            throw new UnauthorizedAccessException("SQLite database path is required.");
        }

        var trimmed = rawPath.Trim();

        // Reject UNC, device paths, and explicit parent traversal segments.
        if (trimmed.StartsWith(@"\\", StringComparison.Ordinal) ||
            trimmed.StartsWith("//", StringComparison.Ordinal) ||
            trimmed.StartsWith(@"\\?\", StringComparison.Ordinal) ||
            trimmed.StartsWith(@"\\.\", StringComparison.Ordinal))
        {
            throw new UnauthorizedAccessException("UNC and device paths are not permitted for SQLite connections.");
        }

        var segments = trimmed.Split(['/', '\\'], StringSplitOptions.RemoveEmptyEntries);
        if (segments.Any(s => s == ".."))
        {
            throw new UnauthorizedAccessException("Path traversal ('..') is not permitted for SQLite connections.");
        }

        var extension = Path.GetExtension(trimmed);
        if (!AllowedExtensions.Contains(extension, StringComparer.OrdinalIgnoreCase))
        {
            throw new UnauthorizedAccessException($"SQLite file must have one of the allowed extensions ({string.Join(", ", AllowedExtensions)}).");
        }

        var fullPath = Path.GetFullPath(trimmed);
        var resolvedPath = ResolveSymlinkIfExists(fullPath);

        if (allowedRoots is null || allowedRoots.Count == 0)
        {
            throw new UnauthorizedAccessException("No allowed SQLite roots are configured.");
        }

        foreach (var root in allowedRoots)
        {
            if (string.IsNullOrWhiteSpace(root))
            {
                continue;
            }

            var canonicalRoot = EnsureTrailingSeparator(ResolveSymlinkIfExists(Path.GetFullPath(root)));
            if (resolvedPath.StartsWith(canonicalRoot, GetPathComparison()))
            {
                return resolvedPath;
            }
        }

        throw new UnauthorizedAccessException($"SQLite path '{Path.GetFileName(resolvedPath)}' is outside all allowed brain and import roots.");
    }

    private static string ResolveSymlinkIfExists(string fullPath)
    {
        try
        {
            if (File.Exists(fullPath))
            {
                var target = File.ResolveLinkTarget(fullPath, returnFinalTarget: true);
                if (target is not null)
                {
                    return Path.GetFullPath(target.FullName);
                }
            }

            var directory = Path.GetDirectoryName(fullPath);
            if (!string.IsNullOrEmpty(directory) && Directory.Exists(directory))
            {
                var dirTarget = Directory.ResolveLinkTarget(directory, returnFinalTarget: true);
                if (dirTarget is not null)
                {
                    return Path.GetFullPath(Path.Combine(dirTarget.FullName, Path.GetFileName(fullPath)));
                }
            }
        }
        catch (IOException)
        {
            // Fall through to fullPath if link target cannot be inspected.
        }

        return fullPath;
    }

    private static string EnsureTrailingSeparator(string path)
        => path.EndsWith(Path.DirectorySeparatorChar) || path.EndsWith(Path.AltDirectorySeparatorChar)
            ? path
            : path + Path.DirectorySeparatorChar;

    private static StringComparison GetPathComparison()
        => OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
}
