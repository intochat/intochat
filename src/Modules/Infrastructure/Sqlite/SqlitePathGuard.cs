using DigitalBrain.Capabilities.Storage.Confinement;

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

        if (trimmed.StartsWith(@"\\", StringComparison.Ordinal) ||
            trimmed.StartsWith("//", StringComparison.Ordinal))
        {
            throw new UnauthorizedAccessException("UNC and device paths are not permitted for SQLite connections.");
        }

        var extension = Path.GetExtension(trimmed);
        if (!AllowedExtensions.Contains(extension, StringComparer.OrdinalIgnoreCase))
        {
            throw new UnauthorizedAccessException($"SQLite file must have one of the allowed extensions ({string.Join(", ", AllowedExtensions)}).");
        }

        if (allowedRoots is null || allowedRoots.Count == 0)
        {
            throw new UnauthorizedAccessException("No allowed SQLite roots are configured.");
        }

        var fullCandidate = Path.GetFullPath(trimmed);
        foreach (var root in allowedRoots)
        {
            if (string.IsNullOrWhiteSpace(root))
            {
                continue;
            }

            var canonicalRoot = Path.GetFullPath(root);
            var relative = Path.GetRelativePath(canonicalRoot, fullCandidate);
            if (!Path.IsPathRooted(relative) && PathConfinement.TryNormalizeRelative(relative, out var normalized))
            {
                return PathConfinement.ResolveUnder(canonicalRoot, normalized, refuseLinks: true);
            }
        }

        throw new UnauthorizedAccessException($"SQLite path '{Path.GetFileName(fullCandidate)}' is outside all allowed brain and import roots.");
    }
}
