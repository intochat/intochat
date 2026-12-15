using IBrain = DigitalBrain.IBrain;
using DigitalBrain;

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
        IBrain brain,
        string repoOrConnectionKey,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(brain);
        ArgumentException.ThrowIfNullOrWhiteSpace(repoOrConnectionKey);
        ct.ThrowIfCancellationRequested();

        var trimmed = repoOrConnectionKey.Trim();
        if (trimmed.StartsWith("connection/github/", StringComparison.Ordinal))
        {
            var direct = brain.Get<IGitHubInbound>(trimmed);
            var coords = await direct.Coordinates().ConfigureAwait(true);
            return coords is null ? null : (direct, coords);
        }

        if (trimmed.Contains('/', StringComparison.Ordinal))
        {
            var parts = trimmed.Split('/', 2, StringSplitOptions.TrimEntries);
            if (parts.Length == 2 && parts[0].Length > 0 && parts[1].Length > 0)
            {
                var indexKeys = await brain.Get<IGitHubRepositoryIndex>(
                    IGitHubRepositoryIndex.RepoOwnerRelativeKey(parts[0], parts[1]))
                    .Read()
                    .ConfigureAwait(true);

                foreach (var fullKey in indexKeys)
                {
                    var relativeKey = StripBrainPrefix(brain.Id, fullKey);
                    var candidate = brain.Get<IGitHubInbound>(relativeKey);
                    var coords = await candidate.Coordinates().ConfigureAwait(true);
                    if (coords is not null
                        && string.Equals(coords.Owner, parts[0], StringComparison.OrdinalIgnoreCase)
                        && string.Equals(coords.Name, parts[1], StringComparison.OrdinalIgnoreCase))
                    {
                        return (candidate, coords);
                    }
                }
            }
        }

        var fallback = brain.Get<IGitHubInbound>(DefaultConnectionKey);
        var fallbackCoords = await fallback.Coordinates().ConfigureAwait(true);
        if (fallbackCoords is null)
        {
            return null;
        }

        if (string.Equals(trimmed, "default", StringComparison.OrdinalIgnoreCase)
            || string.Equals($"{fallbackCoords.Owner}/{fallbackCoords.Name}", trimmed, StringComparison.OrdinalIgnoreCase))
        {
            return (fallback, fallbackCoords);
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
