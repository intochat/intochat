using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace IntoChat.Architecture.Tests.Unit;

internal static partial class ArchitectureSourceScanner
{
    private const string SolutionFile = "IntoChat.slnx";

    [GeneratedRegex(@"^\s*namespace\s+IntoChat\.Modules\.", RegexOptions.Multiline | RegexOptions.CultureInvariant)]
    private static partial Regex LegacyModulesNamespaceRegex();

    [GeneratedRegex(@"\bglobal::", RegexOptions.CultureInvariant)]
    private static partial Regex GlobalAliasRegex();

    [GeneratedRegex(@"\bDateTime(?:Offset)?\.(?:UtcNow|Now)\b", RegexOptions.CultureInvariant)]
    private static partial Regex WallClockRegex();

    [GeneratedRegex(@"\bnew\s+HttpClient\s*[\(\{]", RegexOptions.CultureInvariant)]
    private static partial Regex AdHocNewHttpClientRegex();

    public static string FindRepoRoot()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            if (File.Exists(Path.Combine(dir.FullName, SolutionFile)))
            {
                return dir.FullName;
            }
        }

        throw new InvalidOperationException($"{SolutionFile} not found above {AppContext.BaseDirectory}.");
    }

    public static bool IsIgnoredPath(string path)
        => path.Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
            .Any(static part => part is "bin" or "obj" or "artifacts");

    public static bool IsTestProjectPath(string path)
        => path.Contains(".Tests.", StringComparison.OrdinalIgnoreCase)
            || path.EndsWith(".Tests.csproj", StringComparison.OrdinalIgnoreCase);

    public static IEnumerable<string> EnumerateHandwrittenCs(string root, params string[] folders)
    {
        foreach (var folder in folders)
        {
            var full = Path.Combine(root, folder);
            if (!Directory.Exists(full)) { continue; }

            foreach (var file in Directory.EnumerateFiles(full, "*.cs", SearchOption.AllDirectories))
            {
                if (IsIgnoredPath(file)
                    || file.EndsWith(".g.cs", StringComparison.OrdinalIgnoreCase)
                    || file.EndsWith(".feature.cs", StringComparison.OrdinalIgnoreCase)
                    || IsTestProjectPath(file))
                {
                    continue;
                }

                yield return file;
            }
        }
    }

    public static List<string> FindSoftwareToIntoChatOsReferences(string root)
    {
        var softwareDir = Path.Combine(root, "software");
        var hits = new List<string>();
        foreach (var csproj in Directory.EnumerateFiles(softwareDir, "*.csproj", SearchOption.AllDirectories))
        {
            if (IsIgnoredPath(csproj) || IsTestProjectPath(csproj)) { continue; }
            var doc = XDocument.Load(csproj);
            var hasOsRef = doc.Descendants("ProjectReference")
                .Select(static e => e.Attribute("Include")?.Value ?? string.Empty)
                .Any(static inc => inc.Replace('\\', '/').EndsWith("os/IntoChat.OS/IntoChat.OS.csproj", StringComparison.OrdinalIgnoreCase));
            if (hasOsRef)
            {
                hits.Add(Path.GetRelativePath(root, csproj));
            }
        }

        return hits;
    }

    public static List<string> FindPeerSoftwareImplementationReferences(string root)
    {
        var softwareDir = Path.Combine(root, "software");
        var hits = new List<string>();
        foreach (var csproj in Directory.EnumerateFiles(softwareDir, "*.csproj", SearchOption.AllDirectories))
        {
            if (IsIgnoredPath(csproj) || IsTestProjectPath(csproj) || csproj.EndsWith(".Contracts.csproj", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            var selfDir = Path.GetDirectoryName(csproj)!;
            var doc = XDocument.Load(csproj);
            foreach (var inc in doc.Descendants("ProjectReference").Select(static e => e.Attribute("Include")?.Value ?? string.Empty))
            {
                if (string.IsNullOrWhiteSpace(inc)) { continue; }
                var resolved = Path.GetFullPath(Path.Combine(selfDir, inc));
                if (!resolved.StartsWith(softwareDir, StringComparison.OrdinalIgnoreCase)
                    || resolved.EndsWith(".Contracts.csproj", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                hits.Add($"{Path.GetRelativePath(root, csproj)} -> {Path.GetRelativePath(root, resolved)}");
            }
        }

        return hits;
    }

    public static List<string> FindPatternHits(string root, string[] folders, Func<string, bool> predicate)
    {
        var hits = new List<string>();
        foreach (var file in EnumerateHandwrittenCs(root, folders))
        {
            if (predicate(File.ReadAllText(file)))
            {
                hits.Add(Path.GetRelativePath(root, file));
            }
        }

        return hits;
    }

    public static bool HasLegacyModulesNamespace(string text) => LegacyModulesNamespaceRegex().IsMatch(text);
    public static bool HasGlobalAliasOrWallClock(string text) => GlobalAliasRegex().IsMatch(text) || WallClockRegex().IsMatch(text);
    public static bool HasAdHocNewHttpClient(string text) => AdHocNewHttpClientRegex().IsMatch(text);

    public static List<string> FindSoftwarePackagesMissingContractsOrUnitTests(string root)
    {
        var softwareDir = Path.Combine(root, "software");
        var missing = new List<string>();
        foreach (var ownerDir in Directory.EnumerateDirectories(softwareDir))
        {
            foreach (var pkgDir in Directory.EnumerateDirectories(ownerDir))
            {
                var csprojs = Directory.EnumerateFiles(pkgDir, "*.csproj", SearchOption.AllDirectories)
                    .Where(static p => !IsIgnoredPath(p))
                    .ToList();
                if (csprojs.Count == 0 || csprojs.All(static p => p.Contains(".Tests.", StringComparison.OrdinalIgnoreCase))) { continue; }

                var isSingleProjectSoftware = csprojs.Count == 1
                    && XDocument.Load(csprojs[0]).Descendants("IntoChatOSSoftware")
                        .Any(static e => string.Equals(e.Value.Trim(), "true", StringComparison.OrdinalIgnoreCase));

                bool hasContracts;
                bool hasUnitTests;
                if (isSingleProjectSoftware)
                {
                    hasContracts = Directory.Exists(Path.Combine(pkgDir, "Contracts"));
                    hasUnitTests = Directory.Exists(Path.Combine(pkgDir, "Specs"));
                }
                else
                {
                    hasContracts = csprojs.Any(static p => p.EndsWith(".Contracts.csproj", StringComparison.OrdinalIgnoreCase));
                    hasUnitTests = csprojs.Any(static p => p.EndsWith(".Tests.Unit.csproj", StringComparison.OrdinalIgnoreCase));
                }

                if (!hasContracts || !hasUnitTests)
                {
                    missing.Add($"{Path.GetRelativePath(root, pkgDir)} (Contracts={hasContracts}, UnitTests={hasUnitTests})");
                }
            }
        }

        return missing;
    }

    public static List<string> FindSoftwareFilesOutsideSpecsContaining(string root, string[] banned)
    {
        var softwareDir = Path.Combine(root, "software");
        var hits = new List<string>();
        foreach (var file in Directory.EnumerateFiles(softwareDir, "*.cs", SearchOption.AllDirectories))
        {
            if (IsIgnoredPath(file)
                || IsTestProjectPath(file)
                || file.EndsWith(".g.cs", StringComparison.OrdinalIgnoreCase)
                || file.EndsWith(".feature.cs", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            var normalized = file.Replace('\\', '/');
            if (normalized.Contains("/Specs/", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            var text = File.ReadAllText(file);
            foreach (var token in banned)
            {
                if (text.Contains(token, StringComparison.Ordinal))
                {
                    hits.Add($"{Path.GetRelativePath(root, file)} contains '{token}'");
                }
            }
        }

        return hits;
    }
}
