namespace IntoChat.Software.Marketplace.Runtime.Workspace.Agents;

internal static class SkillDirectoryPackagerGuards
{
    public static string ValidateRootDirectory(string directoryPath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(directoryPath);
        var trimmed = directoryPath.Trim();
        var root = Path.GetFullPath(trimmed);
        if (!Directory.Exists(root))
        {
            throw new DirectoryNotFoundException($"Skill directory '{root}' does not exist.");
        }

        var rootInfo = new DirectoryInfo(root);
        EnsureSafeLinkTarget(rootInfo, root);
        return root;
    }

    public static string[] EnumerateSafeFiles(string root, string subDirectory, string searchPattern)
    {
        var dirPath = Path.Combine(root, subDirectory);
        if (!Directory.Exists(dirPath))
        {
            return [];
        }

        var rootPrefix = root.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) + Path.DirectorySeparatorChar;
        EnsureSafeDirectoryChain(dirPath, rootPrefix);
        var files = new List<string>();
        foreach (var path in Directory.EnumerateFiles(dirPath, searchPattern, SearchOption.AllDirectories)
            .OrderBy(static p => p, StringComparer.OrdinalIgnoreCase))
        {
            EnsureSafeDirectoryChain(Path.GetDirectoryName(path)!, rootPrefix);
            EnsureSafeFile(path, rootPrefix);
            files.Add(path);
        }

        return [.. files];
    }

    public static void EnsureSafeSingleFile(string root, string filePath)
    {
        var rootPrefix = root.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) + Path.DirectorySeparatorChar;
        EnsureSafeFile(filePath, rootPrefix);
    }

    public static string ValidateIdentifierSegment(string raw, string fieldName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(raw, fieldName);
        var trimmed = raw.Trim().TrimStart('@');
        if (trimmed.Contains("..", StringComparison.Ordinal)
            || trimmed.Contains('\\', StringComparison.Ordinal)
            || trimmed.Contains('/', StringComparison.Ordinal)
            || trimmed is "." or ".."
            || trimmed.Any(static c => char.IsWhiteSpace(c) || char.IsControl(c) || !(char.IsAsciiLetterOrDigit(c) || c is '-' or '_' or '.')))
        {
            throw new InvalidDataException($"Skill {fieldName} '{raw}' contains invalid or traversal characters.");
        }

        return trimmed.ToLowerInvariant();
    }

    public static (string SkillId, string Publisher, string Slug) ValidateAndNormalizeIdentity(
        string? metaSkillId,
        string? metaPublisher,
        string dirName,
        string? publisherOverride)
    {
        var rawPub = string.IsNullOrWhiteSpace(publisherOverride) ? metaPublisher : publisherOverride;
        var pub = string.IsNullOrWhiteSpace(rawPub) ? "local" : ValidateIdentifierSegment(rawPub, "publisher");
        var rawId = string.IsNullOrWhiteSpace(metaSkillId) ? dirName : metaSkillId.Trim();
        if (rawId.Contains("..", StringComparison.Ordinal) || rawId.Contains('\\', StringComparison.Ordinal))
        {
            throw new InvalidDataException($"Skill identifier '{rawId}' contains path traversal sequences.");
        }

        var parts = rawId.Split('/');
        if (parts.Length == 2)
        {
            var idPub = string.IsNullOrWhiteSpace(publisherOverride)
                ? ValidateIdentifierSegment(parts[0], "skillId publisher")
                : ValidateIdentifierSegment(parts[0], "skillId publisher") is var _ ? pub : pub;
            var slug = ValidateIdentifierSegment(parts[1], "skillId slug");
            return ($"{idPub}/{slug}", idPub, slug);
        }

        if (parts.Length > 2)
        {
            throw new InvalidDataException($"Skill identifier '{rawId}' has more than one '/' separator.");
        }

        var singleSlug = ValidateIdentifierSegment(rawId, "skillId");
        return ($"{pub}/{singleSlug}", pub, singleSlug);
    }

    private static void EnsureSafeDirectoryChain(string dirPath, string rootPrefix)
    {
        var full = Path.GetFullPath(dirPath);
        if (!full.StartsWith(rootPrefix, StringComparison.OrdinalIgnoreCase) && !string.Equals(full + Path.DirectorySeparatorChar, rootPrefix, StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidDataException($"Directory '{full}' escapes skill root.");
        }

        var info = new DirectoryInfo(full);
        EnsureSafeLinkTarget(info, rootPrefix.TrimEnd(Path.DirectorySeparatorChar));
    }

    private static void EnsureSafeFile(string filePath, string rootPrefix)
    {
        var full = Path.GetFullPath(filePath);
        if (!full.StartsWith(rootPrefix, StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidDataException($"File '{full}' escapes skill root.");
        }

        EnsureSafeLinkTarget(new FileInfo(full), rootPrefix.TrimEnd(Path.DirectorySeparatorChar));
    }

    private static void EnsureSafeLinkTarget(FileSystemInfo info, string root)
    {
        if (info.Attributes.HasFlag(FileAttributes.ReparsePoint))
        {
            throw new InvalidDataException($"Symlink or reparse point '{info.FullName}' is not permitted in a skill directory.");
        }

        var resolved = info.ResolveLinkTarget(returnFinalTarget: true);
        if (resolved is null) { return; }
        var targetFull = Path.GetFullPath(resolved.FullName);
        var rootWithSep = root.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) + Path.DirectorySeparatorChar;
        if (!targetFull.StartsWith(rootWithSep, StringComparison.OrdinalIgnoreCase) && !string.Equals(targetFull, root, StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidDataException($"Link target '{targetFull}' escapes skill root '{root}'.");
        }
    }
}
