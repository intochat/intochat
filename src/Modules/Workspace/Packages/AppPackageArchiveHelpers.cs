using System.IO.Compression;
using System.Text;
using System.Text.RegularExpressions;
using IntoChat.OS.Host.Primitives;

namespace IntoChat.OS.Modules.Apps;

internal static partial class AppPackageArchiveHelpers
{
    public const string SpecFileName = "spec.md";
    public const string ScenariosFileName = "scenarios.json";
    public const string SkillFileName = "SKILL.md";

    private static readonly HashSet<string> AllowedSidecarNames = new(StringComparer.OrdinalIgnoreCase)
    {
        ScenariosFileName, SpecFileName, SkillFileName,
    };

    public static bool IsAllowedPackageFileName(string name)
        => name.EndsWith(".cs", StringComparison.OrdinalIgnoreCase) || AllowedSidecarNames.Contains(name);

    public static string CanonicalSidecarOrCodeName(string name)
    {
        if (string.Equals(name, ScenariosFileName, StringComparison.OrdinalIgnoreCase)) { return ScenariosFileName; }
        if (string.Equals(name, SpecFileName, StringComparison.OrdinalIgnoreCase)) { return SpecFileName; }
        return string.Equals(name, SkillFileName, StringComparison.OrdinalIgnoreCase) ? SkillFileName : name;
    }

    public static Dictionary<string, string> FilterPortableFiles(IReadOnlyDictionary<string, string> source)
    {
        var result = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var (rawKey, content) in source)
        {
            var leaf = ValidateSafeZipPath(rawKey);
            if (leaf.Contains('/', StringComparison.Ordinal))
            {
                throw new InvalidDataException($"Package file name '{rawKey}' must not contain directory separators.");
            }
            if (IsAllowedPackageFileName(leaf)) { result[CanonicalSidecarOrCodeName(leaf)] = content; }
        }
        return result;
    }

    public static string ValidateSafeZipPath(string fullName)
    {
        if (string.IsNullOrWhiteSpace(fullName)) { throw new InvalidDataException("Archive entry path must not be empty."); }
        var trimmed = fullName.Trim();
        if (Path.IsPathRooted(fullName) || !SafeRelativePath.TryParse(trimmed, out var safe))
        {
            throw new InvalidDataException($"Rooted, drive-qualified, or escaping path '{fullName}' is forbidden in unit archive.");
        }
        foreach (var seg in safe.Value.Split('/', StringSplitOptions.None))
        {
            if (seg.StartsWith('.')) { throw new InvalidDataException($"Unsafe path segment in archive entry '{fullName}'."); }
        }
        return safe.Value;
    }

    public static Dictionary<string, string> ExtractZipEntries(byte[] archiveBytes, int maxEntryCount, int maxSidecarChars)
    {
        using var ms = new MemoryStream(archiveBytes, writable: false);
        using var archive = new ZipArchive(ms, ZipArchiveMode.Read, leaveOpen: false);
        if (archive.Entries.Count == 0) { throw new InvalidDataException("Archive contains no files."); }
        if (archive.Entries.Count > maxEntryCount)
        {
            throw new InvalidDataException($"Archive contains {archive.Entries.Count} entries, exceeding the {maxEntryCount}-entry cap.");
        }
        var commonFolder = DetectCommonFolder(archive);
        var files = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var entry in archive.Entries)
        {
            if (string.IsNullOrEmpty(entry.Name) && entry.FullName.EndsWith('/')) { continue; }
            files[CanonicalSidecarOrCodeName(ResolveEntryName(entry.FullName, commonFolder))] = ReadEntryText(entry, maxSidecarChars);
        }
        return files;
    }

    public static string? InferStateAlias(IEnumerable<string> codeFiles)
        => codeFiles.Select(static src => StateAttributePattern().Match(src))
            .FirstOrDefault(static m => m.Success)?.Groups[1].Value;

    public static string ExtractSkillTitle(string fallbackAlias, string markdown)
    {
        var heading = markdown.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n')
            .Select(static l => l.Trim()).FirstOrDefault(static l => l.StartsWith('#'));
        return heading is not null ? heading.TrimStart('#').Trim() : fallbackAlias;
    }

    private static string? DetectCommonFolder(ZipArchive archive)
    {
        var paths = archive.Entries.Where(static e => !string.IsNullOrEmpty(e.Name)).Select(static e => ValidateSafeZipPath(e.FullName)).ToArray();
        if (paths.Length == 0 || !paths.All(static p => p.Count(static c => c == '/') == 1)) { return null; }
        var prefixes = paths.Select(static p => p[..p.IndexOf('/', StringComparison.Ordinal)]).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        return prefixes.Length == 1 ? prefixes[0] + "/" : null;
    }

    private static string ResolveEntryName(string fullName, string? commonFolder)
    {
        var safePath = ValidateSafeZipPath(fullName);
        if (commonFolder is not null && safePath.StartsWith(commonFolder, StringComparison.OrdinalIgnoreCase))
        {
            safePath = safePath[commonFolder.Length..];
        }
        if (safePath.Contains('/', StringComparison.Ordinal))
        {
            throw new InvalidDataException($"Nested subdirectories are not permitted in unit package entry '{fullName}'.");
        }
        if (!IsAllowedPackageFileName(safePath))
        {
            throw new InvalidDataException($"Disallowed file '{safePath}' in unit package archive. Only .cs, scenarios.json, SKILL.md, and spec.md are permitted.");
        }
        return safePath;
    }

    private static string ReadEntryText(ZipArchiveEntry entry, int maxSidecarChars)
    {
        if (entry.Length > maxSidecarChars * 4L) { throw new InvalidDataException($"Archive entry '{entry.FullName}' exceeds maximum allowed size."); }
        using var stream = entry.Open();
        using var reader = new StreamReader(stream, Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
        var text = reader.ReadToEnd();
        if (text.Length > maxSidecarChars) { throw new InvalidDataException($"Archive entry '{entry.FullName}' exceeds {maxSidecarChars} characters."); }
        return text;
    }

    [GeneratedRegex(@"\[\s*(?:DigitalBrain\.)?State\s*\(\s*""([^""]+)""\s*\)\s*\]")]
    private static partial Regex StateAttributePattern();
}
