using System.Text.RegularExpressions;
using DigitalBrain.Capabilities.Storage.Confinement;

namespace IntoChat.OS.Sandbox.DevBox;

internal static partial class DevBoxAppHostDiscovery
{
    public static string ResolveAppHostPath(string normalizedRoot, string? appHostRelativePath)
    {
        if (!string.IsNullOrWhiteSpace(appHostRelativePath))
        {
            if (!PathConfinement.TryNormalizeRelative(appHostRelativePath, out var clean))
            {
                throw new InvalidOperationException($"AppHost path '{appHostRelativePath}' must be a valid relative path inside the workspace.");
            }

            var resolved = PathConfinement.ResolveUnder(normalizedRoot, clean, refuseLinks: true);
            return File.Exists(resolved) ? resolved : throw new FileNotFoundException($"AppHost project '{clean}' was not found.", clean);
        }

        return Directory.EnumerateFiles(normalizedRoot, "*AppHost*.csproj", SearchOption.AllDirectories)
            .Where(p => !IsIgnoredBuildSubdir(Path.GetRelativePath(normalizedRoot, p).Replace('\\', '/')))
            .OrderBy(static p => p.Length)
            .FirstOrDefault()
            ?? throw new FileNotFoundException("No *AppHost*.csproj project was found in the workspace.");
    }

    public static IEnumerable<string> DiscoverDeclaredProjectNames(string appHostPath)
    {
        var dir = Path.GetDirectoryName(appHostPath);
        if (string.IsNullOrEmpty(dir) || !Directory.Exists(dir))
        {
            return [];
        }

        var found = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var file in Directory.EnumerateFiles(dir, "*.cs", SearchOption.TopDirectoryOnly))
        {
            foreach (Match match in ProjectAddRegex().Matches(File.ReadAllText(file)))
            {
                found.Add(match.Groups[1].Value);
            }
        }

        return found;
    }

    public static string? TryExtractHttpUrl(string line)
    {
        foreach (var scheme in new[] { "https://", "http://" })
        {
            var idx = line.IndexOf(scheme, StringComparison.OrdinalIgnoreCase);
            if (idx < 0)
            {
                continue;
            }

            var end = idx;
            while (end < line.Length && !char.IsWhiteSpace(line[end]) && line[end] is not (')' or ']' or '"' or '\'' or ','))
            {
                end++;
            }

            var candidate = line[idx..end].TrimEnd('.');
            if (Uri.TryCreate(candidate, UriKind.Absolute, out _))
            {
                return candidate;
            }
        }

        return null;
    }

    public static string? InferResourceNameFromLine(string line)
    {
        var trimmed = line.TrimStart();
        if (!trimmed.StartsWith('['))
        {
            return null;
        }

        var close = trimmed.IndexOf(']');
        return close is > 1 and < 64 ? trimmed[1..close].Trim() : null;
    }

    private static bool IsIgnoredBuildSubdir(string rel)
        => rel.StartsWith(".worktrees/", StringComparison.OrdinalIgnoreCase)
            || rel.Contains("/.worktrees/", StringComparison.OrdinalIgnoreCase)
            || rel.StartsWith("bin/", StringComparison.OrdinalIgnoreCase)
            || rel.Contains("/bin/", StringComparison.OrdinalIgnoreCase)
            || rel.StartsWith("obj/", StringComparison.OrdinalIgnoreCase)
            || rel.Contains("/obj/", StringComparison.OrdinalIgnoreCase);

    [GeneratedRegex(@"Add(?:Dotnet)?Project[^(]*\(\s*""([^""]+)""", RegexOptions.Compiled)]
    private static partial Regex ProjectAddRegex();
}
