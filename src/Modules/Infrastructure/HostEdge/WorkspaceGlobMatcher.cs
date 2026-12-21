using System.Text.RegularExpressions;
using DigitalBrain.Capabilities.Storage.Confinement;
using Microsoft.Extensions.Configuration;

namespace IntoChat.OS.Modules.Infrastructure.HostEdge;

internal static class WorkspaceGlobMatcher
{
    public static string[] MatchFiles(string rootDir, string pattern, int limit = 500)
        => MatchFiles(rootDir, pattern, [rootDir], configuration: null, limit);

    public static string[] MatchFiles(
        string rootDir,
        string pattern,
        IReadOnlyList<string> confinedRoots,
        IConfiguration? configuration = null,
        int limit = 500)
    {
        if (!Directory.Exists(rootDir)
            || IsReparsePointOrLink(rootDir)
            || !HostEdgeStatePaths.TryResolveConfined(confinedRoots, rootDir, configuration, out var normalizedRoot))
        {
            return [];
        }

        var ignoreRules = LoadGitIgnoreRules(normalizedRoot);
        var regex = CompileGlobRegex(pattern);
        var results = new List<string>();
        CollectMatches(normalizedRoot, normalizedRoot, confinedRoots, configuration, ignoreRules, regex, results, limit);
        return [.. results];
    }

    public static bool IsReparsePointOrLink(string path)
    {
        try
        {
            var attrs = File.GetAttributes(path);
            if ((attrs & FileAttributes.ReparsePoint) != 0)
            {
                return true;
            }

            return new FileInfo(path).LinkTarget is not null || new DirectoryInfo(path).LinkTarget is not null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException or ArgumentException)
        {
            return true;
        }
    }

    private static void CollectMatches(
        string rootDir,
        string currentDir,
        IReadOnlyList<string> confinedRoots,
        IConfiguration? configuration,
        string[] ignoreRules,
        Regex globRegex,
        List<string> results,
        int limit)
    {
        if (results.Count >= limit) { return; }
        foreach (var entry in EnumerateEntriesSafe(currentDir))
        {
            if (results.Count >= limit) { return; }
            var name = Path.GetFileName(entry);
            if (IsReparsePointOrLink(entry)
                || IsDeniedOrIgnoredSegment(name, entry, rootDir, ignoreRules)
                || !HostEdgeStatePaths.TryResolveConfined(confinedRoots, entry, configuration, out var resolved))
            {
                continue;
            }
            VisitEntry(rootDir, resolved, name, confinedRoots, configuration, ignoreRules, globRegex, results, limit);
        }
    }

    private static void VisitEntry(
        string rootDir,
        string entry,
        string name,
        IReadOnlyList<string> confinedRoots,
        IConfiguration? configuration,
        string[] ignoreRules,
        Regex globRegex,
        List<string> results,
        int limit)
    {
        if (Directory.Exists(entry))
        {
            CollectMatches(rootDir, entry, confinedRoots, configuration, ignoreRules, globRegex, results, limit);
            return;
        }

        if (!File.Exists(entry))
        {
            return;
        }

        var rel = Path.GetRelativePath(rootDir, entry).Replace('\\', '/');
        if (globRegex.IsMatch(rel) || globRegex.IsMatch(name))
        {
            results.Add(entry);
        }
    }

    private static IEnumerable<string> EnumerateEntriesSafe(string currentDir)
    {
        try
        {
            return [.. Directory.EnumerateFileSystemEntries(currentDir)];
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or IOException)
        {
            return [];
        }
    }

    private static bool IsDeniedOrIgnoredSegment(string name, string fullPath, string rootDir, string[] ignoreRules)
    {
        if (string.Equals(name, ".git", StringComparison.OrdinalIgnoreCase)
            || Array.Exists(HardDenyList.Segments, denied => string.Equals(name, denied, StringComparison.OrdinalIgnoreCase)))
        {
            return true;
        }

        return ignoreRules.Length > 0 && MatchesIgnoreRule(name, fullPath, rootDir, ignoreRules);
    }

    private static bool MatchesIgnoreRule(string name, string fullPath, string rootDir, string[] ignoreRules)
    {
        var rel = Path.GetRelativePath(rootDir, fullPath).Replace('\\', '/');
        foreach (var rule in ignoreRules)
        {
            if (string.Equals(name, rule, StringComparison.OrdinalIgnoreCase)
                || string.Equals(rel, rule, StringComparison.OrdinalIgnoreCase)
                || rel.StartsWith(rule + "/", StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    private static string[] LoadGitIgnoreRules(string rootDir)
    {
        var path = Path.Combine(rootDir, ".gitignore");
        if (!File.Exists(path) || IsReparsePointOrLink(path))
        {
            return [];
        }

        return [.. File.ReadAllLines(path)
            .Select(static line => line.Trim())
            .Where(static line => line.Length > 0 && !line.StartsWith('#') && !line.StartsWith('!'))
            .Select(static line => line.Trim('/').Replace('\\', '/'))];
    }

    internal static Regex CompileGlobRegex(string pattern)
    {
        var normalized = pattern.Trim().Replace('\\', '/');
        if (normalized.StartsWith("./", StringComparison.Ordinal))
        {
            normalized = normalized[2..];
        }

        var rx = "^" + Regex.Escape(normalized)
            .Replace(@"\*\*/", "(?:.+/)?", StringComparison.Ordinal)
            .Replace(@"\*\*", ".*", StringComparison.Ordinal)
            .Replace(@"\*", "[^/]*", StringComparison.Ordinal)
            .Replace(@"\?", "[^/]", StringComparison.Ordinal) + "$";
        var options = OperatingSystem.IsWindows()
            ? RegexOptions.IgnoreCase | RegexOptions.CultureInvariant
            : RegexOptions.CultureInvariant;
        return new Regex(rx, options, TimeSpan.FromSeconds(1));
    }
}
