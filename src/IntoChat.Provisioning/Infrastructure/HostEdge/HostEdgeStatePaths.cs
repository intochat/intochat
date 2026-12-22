using IntoChat.Capabilities.Storage.Confinement;
using IntoChat.Host.Strategies;
using Microsoft.Extensions.Configuration;

namespace IntoChat.Modules.Infrastructure.HostEdge;

internal static class HostEdgeStatePaths
{
    public static string ResolveConfined(IReadOnlyList<string> roots, string path, IConfiguration? configuration)
    {
        var (osStateDir, secretsDir, extraDenied) = ResolveDeniedDirectories(configuration);
        var resolved = PathConfinement.Resolve(roots, path, PathConfinement.Current, osStateDir, secretsDir);
        foreach (var denied in extraDenied)
        {
            if (PathConfinement.IsInside(resolved, denied, PathConfinement.Current))
            {
                throw new ConfinementDenied(ConfinementReason.HardDeny);
            }
        }

        return resolved;
    }

    public static bool TryResolveConfined(
        IReadOnlyList<string> roots,
        string path,
        IConfiguration? configuration,
        out string resolved)
    {
        try
        {
            resolved = ResolveConfined(roots, path, configuration);
            return true;
        }
        catch (ConfinementDenied)
        {
            resolved = string.Empty;
            return false;
        }
    }

    public static (string? OsStateDir, string? SecretsDir, string[] ExtraDenied) ResolveDeniedDirectories(IConfiguration? configuration)
    {
        var userProfile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        var defaultHome = Path.Combine(userProfile, ".intochat");
        var legacyHome = Path.Combine(userProfile, ".digitalbrain");
        var denied = new HashSet<string>(OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal);
        var osStateDir = Path.Combine(defaultHome, "state");
        var secretsDir = Path.Combine(defaultHome, "secrets");
        AddIfNonEmpty(denied, defaultHome);
        AddIfNonEmpty(denied, secretsDir);
        AddIfNonEmpty(denied, legacyHome);
        AddIfNonEmpty(denied, Path.Combine(legacyHome, "secrets"));

        if (configuration is not null)
        {
            AddSovereignHomeDirectories(configuration, denied, ref osStateDir, ref secretsDir);
        }

        return (osStateDir, secretsDir, [.. denied]);
    }

    private static void AddSovereignHomeDirectories(
        IConfiguration configuration,
        HashSet<string> denied,
        ref string osStateDir,
        ref string secretsDir)
    {
        var home = SovereignHome.Resolve(configuration);
        if (home.IsInMemory || string.IsNullOrWhiteSpace(home.RootPath))
        {
            return;
        }

        var homeSecrets = Path.Combine(home.RootPath, "secrets");
        AddIfNonEmpty(denied, home.RootPath);
        AddIfNonEmpty(denied, homeSecrets);
        if (string.IsNullOrWhiteSpace(osStateDir))
        {
            osStateDir = home.RootPath;
        }

        if (string.IsNullOrWhiteSpace(secretsDir))
        {
            secretsDir = homeSecrets;
        }
    }

    private static void AddIfNonEmpty(HashSet<string> set, string? value)
    {
        if (!string.IsNullOrWhiteSpace(value))
        {
            _ = set.Add(PathConfinement.Normalize(value));
        }
    }
}
