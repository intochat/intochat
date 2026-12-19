using DigitalBrain;
using IBrain = DigitalBrain.IBrain;

namespace IntoChat.OS.Modules.Microsoft.GitHub;

internal static class GitHubTwinSupport
{
    public const string DefaultConnectionKey = "connection/github/main";

    public static async Task<(IGitHubInbound Connection, GitHubRepository Coordinates)> ResolveConnectionAsync(
        IBrain brain,
        string repoOrConnectionKey,
        CancellationToken ct = default)
    {
        var resolved = await TryResolveConnectionAsync(brain, repoOrConnectionKey, ct).ConfigureAwait(true);
        return resolved ?? throw new GitHubAccessDeniedException(
            $"No connected GitHub repository matches '{repoOrConnectionKey}'. Reconnect GitHub access first.");
    }

    public static async Task<(IGitHubInbound Connection, GitHubRepository Coordinates)?> TryResolveConnectionAsync(
        IBrain brain, string repoOrConnectionKey, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(brain);
        ArgumentException.ThrowIfNullOrWhiteSpace(repoOrConnectionKey);
        ct.ThrowIfCancellationRequested();

        var trimmed = repoOrConnectionKey.Trim();
        if (trimmed.StartsWith("connection/github/", StringComparison.Ordinal))
        {
            var direct = brain.Get<IGitHubInbound>(trimmed);
            return await direct.Coordinates().ConfigureAwait(true) is { } coords ? (direct, coords) : null;
        }

        if (trimmed.Contains('/', StringComparison.Ordinal) && await TryResolveBySlugAsync(brain, trimmed).ConfigureAwait(true) is { } indexed)
        {
            return indexed;
        }

        var fallback = brain.Get<IGitHubInbound>(DefaultConnectionKey);
        if (await fallback.Coordinates().ConfigureAwait(true) is not { } fallbackCoords) { return null; }
        return string.Equals(trimmed, "default", StringComparison.OrdinalIgnoreCase)
            || string.Equals($"{fallbackCoords.Owner}/{fallbackCoords.Name}", trimmed, StringComparison.OrdinalIgnoreCase)
            ? (fallback, fallbackCoords) : null;
    }

    private static async Task<(IGitHubInbound Connection, GitHubRepository Coordinates)?> TryResolveBySlugAsync(
        IBrain brain,
        string slug)
    {
        var parts = slug.Split('/', 2, StringSplitOptions.TrimEntries);
        if (parts.Length != 2 || parts[0].Length == 0 || parts[1].Length == 0)
        {
            return null;
        }

        var indexKeys = await brain.Get<IGitHubRepositoryIndex>(
            IGitHubRepositoryIndex.RepoOwnerRelativeKey(parts[0], parts[1]))
            .Read()
            .ConfigureAwait(true);

        foreach (var fullKey in indexKeys)
        {
            var candidate = brain.Get<IGitHubInbound>(StripBrainPrefix(brain.Id, fullKey));
            var coords = await candidate.Coordinates().ConfigureAwait(true);
            if (coords is not null
                && string.Equals(coords.Owner, parts[0], StringComparison.OrdinalIgnoreCase)
                && string.Equals(coords.Name, parts[1], StringComparison.OrdinalIgnoreCase))
            {
                return (candidate, coords);
            }
        }

        return null;
    }

    private static string StripBrainPrefix(BrainId brain, string fullKey)
    {
        var prefix = brain.Value + "/";
        return fullKey.StartsWith(prefix, StringComparison.Ordinal) && fullKey.Length > prefix.Length
            ? fullKey[prefix.Length..]
            : fullKey;
    }
}
