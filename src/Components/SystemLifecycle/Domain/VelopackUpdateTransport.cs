using System.Net;
using System.Security.Cryptography;
using System.Text.Json;
using DigitalBrain.Capabilities.Http;
using IntoChat.OS.Host.Execution;
using IntoChat.OS.Host.Strategies;
using Microsoft.Extensions.Logging;

namespace IntoChat.SystemLifecycle.Domain;

internal sealed class VelopackUpdateTransport(
    Func<Uri, bool, CancellationToken, Task<byte[]?>> fetchBytesAsync,
    string runtimeIdentifier,
    string channel,
    Uri publicFeedBaseUri,
    Uri? fallbackFeedBaseUri,
    ILogger logger)
{
    public async Task<(byte[]? FeedJson, SignedOsReleaseManifest? Manifest, Uri? BaseUri)> DiscoverSignedFeedAsync(
        IReadOnlyList<Uri> peerCacheUris, CancellationToken ct)
    {
        foreach (var peerBase in VelopackReleaseFeedCatalog.NormalizePeerBaseUris(peerCacheUris, runtimeIdentifier))
        {
            var res = await TryFetchFeedPairAsync(peerBase, isPeer: true, ct).ConfigureAwait(false);
            if (res.Manifest is not null) { return res; }
        }

        var publicRes = await TryFetchFeedPairAsync(
            VelopackReleaseFeedCatalog.BuildPublicRidBaseUri(publicFeedBaseUri, runtimeIdentifier), isPeer: false, ct).ConfigureAwait(false);
        if (publicRes.Manifest is not null || fallbackFeedBaseUri is null || Uri.Equals(fallbackFeedBaseUri, publicFeedBaseUri))
        {
            return publicRes;
        }

        return await TryFetchFeedPairAsync(
            VelopackReleaseFeedCatalog.BuildPublicRidBaseUri(fallbackFeedBaseUri, runtimeIdentifier), isPeer: false, ct).ConfigureAwait(false);
    }

    public async Task<byte[]?> TryDownloadPackageFromPeersAsync(IReadOnlyList<Uri> peerCacheUris, string pkgName, string expectedSha256, CancellationToken ct)
    {
        foreach (var peerBase in VelopackReleaseFeedCatalog.NormalizePeerBaseUris(peerCacheUris, runtimeIdentifier))
        {
            var candidate = await SafeFetchAsync(VelopackReleaseFeedCatalog.BuildAssetUri(peerBase, pkgName), isPeer: true, ct).ConfigureAwait(false);
            if (candidate is { Length: > 0 } && MatchesSha256(candidate, expectedSha256))
            {
                return candidate;
            }
        }

        return null;
    }

    public Task<byte[]?> SafeFetchAsync(Uri uri, bool isPeer, CancellationToken ct) => SafeFetchCoreAsync(uri, isPeer, ct);

    private async Task<(byte[]? FeedJson, SignedOsReleaseManifest? Manifest, Uri? BaseUri)> TryFetchFeedPairAsync(Uri baseUri, bool isPeer, CancellationToken ct)
    {
        var manifest = await TryFetchManifestAsync(VelopackReleaseFeedCatalog.BuildAssetUri(baseUri, $"releases.{channel}.manifest.json"), isPeer, ct).ConfigureAwait(false);
        if (manifest is null)
        {
            return (null, null, null);
        }

        var feed = await SafeFetchCoreAsync(VelopackReleaseFeedCatalog.BuildAssetUri(baseUri, $"releases.{channel}.json"), isPeer, ct).ConfigureAwait(false);
        return (feed, manifest, baseUri);
    }

    private async Task<SignedOsReleaseManifest?> TryFetchManifestAsync(Uri uri, bool isPeer, CancellationToken ct)
    {
        var bytes = await SafeFetchCoreAsync(uri, isPeer, ct).ConfigureAwait(false);
        if (bytes is not { Length: > 0 })
        {
            return null;
        }

        try
        {
            return JsonSerializer.Deserialize(bytes, SystemLifecycleJsonContext.Default.SignedOsReleaseManifest);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private async Task<byte[]?> SafeFetchCoreAsync(Uri uri, bool isPeer, CancellationToken ct)
    {
        try
        {
            return await fetchBytesAsync(uri, isPeer, ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException or TaskCanceledException && !ct.IsCancellationRequested)
        {
            logger.LogDebug(ex, "Update feed source {Uri} unavailable.", uri);
            return null;
        }
    }

    public static bool MatchesSha256(byte[] payload, string expectedHex)
        => string.Equals(Convert.ToHexStringLower(SHA256.HashData(payload)), expectedHex, StringComparison.OrdinalIgnoreCase);

    public static async Task AtomicWriteFileAsync(string targetPath, byte[] content, CancellationToken ct)
    {
        _ = Directory.CreateDirectory(Path.GetDirectoryName(targetPath)!);
        var tmp = $"{targetPath}.{Guid.NewGuid():N}.tmp";
        await File.WriteAllBytesAsync(tmp, content, ct).ConfigureAwait(false);
        File.Move(tmp, targetPath, overwrite: true);
    }

    public static Func<Uri, bool, CancellationToken, Task<byte[]?>> CreateEgressFetcher(IEgress egress)
    {
        ArgumentNullException.ThrowIfNull(egress);
        return async (uri, isPeer, ct) =>
        {
            using var client = egress.Client(isPeer ? "digitalbrain.mesh.peer" : SystemUpdateDownloader.PublicUpdateEgressClient);
            using var resp = await client.GetAsync(uri, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
            if (resp.StatusCode == HttpStatusCode.NotFound)
            {
                return null;
            }

            _ = resp.EnsureSuccessStatusCode();
            return await resp.Content.ReadAsByteArrayAsync(ct).ConfigureAwait(false);
        };
    }

    public static Task DefaultLaunchUpdaterAsync(string exe, IReadOnlyList<string> args, CancellationToken ct)
        => HostProcess.RunCheckedAsync(new HostProcessRequest(exe, args) { CreateNoWindow = true }, ct);

    public static string ResolveHomeCacheRoot(SovereignHome home)
        => Path.Combine((home ?? throw new ArgumentNullException(nameof(home))).RootPath, "cache", "updates", "velopack");

    public static Uri ResolvePublicFeedBaseUri(SystemLifecycleOptions? options)
        => Uri.TryCreate(options?.ReleaseManifestUrl, UriKind.Absolute, out var u) ? u : new Uri(VelopackDesktopUpdateApplier.DefaultPublicFeedUrl, UriKind.Absolute);

    public static Uri? ResolveFallbackFeedBaseUri(SystemLifecycleOptions? options)
        => Uri.TryCreate(options?.GitHubFallbackFeedUrl, UriKind.Absolute, out var u) ? u : new Uri(VelopackDesktopUpdateApplier.DefaultGitHubFallbackFeedUrl, UriKind.Absolute);
}
