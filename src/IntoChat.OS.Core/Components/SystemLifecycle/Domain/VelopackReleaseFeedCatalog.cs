using System.Text.Json;
using IntoChat.OS.Release.Distribution;

namespace IntoChat.SystemLifecycle.Domain;

/// <summary>
/// Pure I/O-free domain helper parsing Velopack <c>releases.{channel}.json</c> feeds, selecting delta-over-full
/// <c>.nupkg</c> packages, and normalizing peer/public feed URIs.
/// </summary>
internal static class VelopackReleaseFeedCatalog
{
    public static IEnumerable<Uri> NormalizePeerBaseUris(IReadOnlyList<Uri> peerCacheUris, string runtimeIdentifier)
    {
        foreach (var raw in peerCacheUris)
        {
            var root = $"{raw.Scheme}://{raw.Authority}";
            if (Uri.TryCreate($"{root}/mesh/v1/os-image/velopack/{runtimeIdentifier}/", UriKind.Absolute, out var normalized))
            {
                yield return normalized;
            }
        }
    }

    public static Uri BuildPublicRidBaseUri(Uri publicFeedBaseUri, string runtimeIdentifier)
    {
        var baseText = publicFeedBaseUri.AbsoluteUri;
        if (baseText.EndsWith(".json", StringComparison.OrdinalIgnoreCase))
        {
            var slash = baseText.LastIndexOf('/');
            baseText = baseText[..(slash + 1)];
        }
        else if (!baseText.EndsWith('/'))
        {
            baseText += "/";
        }

        return new Uri($"{baseText}velopack/{runtimeIdentifier}/", UriKind.Absolute);
    }

    public static Uri BuildAssetUri(Uri baseDirUri, string fileName)
        => new(baseDirUri.AbsoluteUri.TrimEnd('/') + "/" + fileName, UriKind.Absolute);

    public static string? ExtractFileNameFromDownloadUrl(string? downloadUrl)
        => !string.IsNullOrWhiteSpace(downloadUrl) && Uri.TryCreate(downloadUrl, UriKind.Absolute, out var u)
            ? Path.GetFileName(u.LocalPath) switch { { Length: > 0 } name => name, _ => null }
            : null;

    public static string ResolveBestNupkgFileName(
        byte[]? feedJson,
        string? currentVersion,
        SignedOsReleaseManifest manifest,
        string channel)
    {
        if (feedJson is { Length: > 0 })
        {
            try
            {
                using var doc = JsonDocument.Parse(feedJson);
                if (doc.RootElement.TryGetProperty("Assets", out var assets) && assets.ValueKind == JsonValueKind.Array)
                {
                    string? fullMatch = null;
                    foreach (var asset in assets.EnumerateArray())
                    {
                        var ver = asset.TryGetProperty("Version", out var v) ? v.GetString() : null;
                        var type = asset.TryGetProperty("Type", out var t) ? t.GetString() : null;
                        var file = asset.TryGetProperty("FileName", out var f) ? f.GetString() : null;
                        if (!string.Equals(ver, manifest.Version, StringComparison.OrdinalIgnoreCase) || string.IsNullOrWhiteSpace(file))
                        {
                            continue;
                        }

                        if (!string.IsNullOrWhiteSpace(currentVersion) && string.Equals(type, "Delta", StringComparison.OrdinalIgnoreCase))
                        {
                            return Path.GetFileName(file);
                        }

                        if (string.Equals(type, "Full", StringComparison.OrdinalIgnoreCase))
                        {
                            fullMatch = Path.GetFileName(file);
                        }
                    }

                    if (!string.IsNullOrWhiteSpace(fullMatch))
                    {
                        return fullMatch;
                    }
                }
            }
            catch (JsonException)
            {
            }
        }

        return $"{ClientPlatformTargets.PackId}-{manifest.Version}-{channel}-full.nupkg";
    }

    public static string? ResolveExpectedAssetSha256(byte[]? feedJson, string fileName)
    {
        if (feedJson is not { Length: > 0 })
        {
            return null;
        }

        try
        {
            using var doc = JsonDocument.Parse(feedJson);
            if (doc.RootElement.TryGetProperty("Assets", out var assets) && assets.ValueKind == JsonValueKind.Array)
            {
                foreach (var asset in assets.EnumerateArray())
                {
                    var file = asset.TryGetProperty("FileName", out var f) ? f.GetString() : null;
                    var sha = asset.TryGetProperty("SHA256", out var s) ? s.GetString() : null;
                    if (string.Equals(file, fileName, StringComparison.OrdinalIgnoreCase) && sha is { Length: 64 })
                    {
                        return sha.ToLowerInvariant();
                    }
                }
            }
        }
        catch (JsonException)
        {
        }

        return null;
    }
}
