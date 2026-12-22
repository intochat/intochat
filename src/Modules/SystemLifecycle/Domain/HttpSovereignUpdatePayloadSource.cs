using System.IO.Compression;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text.Json;
using IntoChat.OS.Contracts.Platform;
using IntoChat.OS.Host.Strategies;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace IntoChat.SystemLifecycle.Domain;

public sealed class HttpSovereignUpdatePayloadSource : ISystemUpdatePayloadSource
{
    private readonly SystemUpdateDownloader _downloader;
    private readonly Ed25519ReleaseVerifier _verifier;
    private readonly SystemLifecycleOptions _options;
    private readonly string _cacheRootDir;
    private readonly string _architecture;
    private readonly HttpMessageInvoker? _peerMtlsInvoker;
    private readonly ILogger _logger;

    public HttpSovereignUpdatePayloadSource(
        SystemUpdateDownloader downloader,
        Ed25519ReleaseVerifier verifier,
        SovereignHome home,
        SystemLifecycleOptions? options = null,
        string? architectureOverride = null,
        HttpMessageInvoker? peerMtlsInvoker = null,
        ILogger<HttpSovereignUpdatePayloadSource>? logger = null)
    {
        _downloader = downloader ?? throw new ArgumentNullException(nameof(downloader));
        _verifier = verifier ?? throw new ArgumentNullException(nameof(verifier));
        ArgumentNullException.ThrowIfNull(home);
        _options = options ?? new SystemLifecycleOptions();
        _cacheRootDir = Path.GetFullPath(Path.Combine(home.RootPath, "cache", "updates", "sovereign"));
        _architecture = !string.IsNullOrWhiteSpace(architectureOverride)
            ? architectureOverride.Trim()
            : (RuntimeInformation.OSArchitecture == Architecture.Arm64 ? "arm64" : "x86_64");
        _peerMtlsInvoker = peerMtlsInvoker;
        _logger = (ILogger?)logger ?? NullLogger<HttpSovereignUpdatePayloadSource>.Instance;
    }

    public string ArchCacheDirectory => Path.Combine(_cacheRootDir, _architecture);

    public async Task<(SignedOsReleaseManifest? Manifest, Func<CancellationToken, Task<Stream>>? OpenImageStream, byte[]? SignedUkiBytes)> FetchLatestAsync(
        IReadOnlyList<Uri> peerCacheUris,
        CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(peerCacheUris);
        var manifestResult = await DiscoverLatestManifestAsync(peerCacheUris, ct).ConfigureAwait(false);
        if (manifestResult is not var (manifest, sourceBaseUri))
        {
            return (null, null, null);
        }

        _verifier.VerifyOrThrow(manifest, minimumAcceptedSecurityEpoch: 0, expectedArchitecture: _architecture);
        _ = Directory.CreateDirectory(ArchCacheDirectory);
        await PersistManifestCacheAsync(manifest, ct).ConfigureAwait(false);

        var ukiBytes = await EnsureVerifiedUkiAsync(manifest, sourceBaseUri, peerCacheUris, ct).ConfigureAwait(false);
        var erofsPath = await EnsureVerifiedErofsPayloadAsync(manifest, sourceBaseUri, peerCacheUris, ct).ConfigureAwait(false);
        Task<Stream> OpenStream(CancellationToken _)
            => Task.FromResult<Stream>(new FileStream(erofsPath, FileMode.Open, FileAccess.Read, FileShare.Read, 65536, useAsync: true));
        return (manifest, OpenStream, ukiBytes);
    }

    private async Task<(SignedOsReleaseManifest Manifest, Uri BaseUri)?> DiscoverLatestManifestAsync(
        IReadOnlyList<Uri> peerCacheUris,
        CancellationToken ct)
    {
        var manifestFile = $"intochat-os-{_architecture}.manifest.json";
        foreach (var baseUri in EnumerateFeedBaseUris(peerCacheUris))
        {
            try
            {
                var uri = new Uri(EnsureTrailingSlash(baseUri), manifestFile);
                var fetched = await _downloader.FetchReleaseManifestAsync(uri, ct).ConfigureAwait(false);
                if (fetched is not null)
                {
                    return (fetched, EnsureTrailingSlash(baseUri));
                }
            }
            catch (Exception ex) when (ex is HttpRequestException or IOException or JsonException)
            {
                _logger.LogDebug(ex, "Sovereign OS manifest discovery skipped unreachable feed '{BaseUri}'.", baseUri);
            }
        }

        return null;
    }

    private IEnumerable<Uri> EnumerateFeedBaseUris(IReadOnlyList<Uri> peerCacheUris)
    {
        foreach (var peer in peerCacheUris)
        {
            yield return NormalizePeerSovereignBaseUri(peer, _architecture);
        }

        if (Uri.TryCreate(_options.ReleaseManifestUrl, UriKind.Absolute, out var primary))
        {
            yield return primary;
        }

        if (!string.IsNullOrWhiteSpace(_options.GitHubFallbackFeedUrl)
            && Uri.TryCreate(_options.GitHubFallbackFeedUrl, UriKind.Absolute, out var fallback))
        {
            yield return fallback;
        }
    }

    internal static Uri NormalizePeerSovereignBaseUri(Uri peerUri, string arch)
    {
        var authority = peerUri.GetLeftPart(UriPartial.Authority);
        return new Uri($"{authority}/mesh/v1/os-image/sovereign/{arch}/");
    }

    private static Uri EnsureTrailingSlash(Uri uri)
        => uri.AbsoluteUri.EndsWith('/') ? uri : new Uri(uri.AbsoluteUri + "/");

    private async Task<byte[]> EnsureVerifiedUkiAsync(
        SignedOsReleaseManifest manifest,
        Uri sourceBaseUri,
        IReadOnlyList<Uri> peerCacheUris,
        CancellationToken ct)
    {
        var ukiFile = $"intochat-a-{_architecture}.efi";
        var localUkiPath = Path.Combine(ArchCacheDirectory, ukiFile);
        if (File.Exists(localUkiPath))
        {
            var cached = await File.ReadAllBytesAsync(localUkiPath, ct).ConfigureAwait(false);
            if (MatchesSha256(cached, manifest.SignedUkiSha256))
            {
                return cached;
            }

            File.Delete(localUkiPath);
        }

        var downloaded = await _downloader.DownloadBytesVerifiedAsync(
            new Uri(sourceBaseUri, ukiFile),
            manifest.SignedUkiSha256,
            BuildPeerAssetUris(peerCacheUris, ukiFile),
            _peerMtlsInvoker,
            ct).ConfigureAwait(false);
        await VelopackUpdateTransport.AtomicWriteFileAsync(localUkiPath, downloaded, ct).ConfigureAwait(false);
        return downloaded;
    }

    private async Task<string> EnsureVerifiedErofsPayloadAsync(
        SignedOsReleaseManifest manifest,
        Uri sourceBaseUri,
        IReadOnlyList<Uri> peerCacheUris,
        CancellationToken ct)
    {
        var erofsCachePath = Path.Combine(ArchCacheDirectory, $"intochat-os-{_architecture}-{manifest.Version}.erofs");
        if (File.Exists(erofsCachePath) && await FileMatchesSha256Async(erofsCachePath, manifest.RootfsImageSha256, ct).ConfigureAwait(false))
        {
            return erofsCachePath;
        }

        var archiveName = $"intochat-os-{_architecture}.img.zst";
        var archivePath = Path.Combine(ArchCacheDirectory, archiveName);
        var publicUri = !string.IsNullOrWhiteSpace(manifest.DownloadUrl) && Uri.TryCreate(manifest.DownloadUrl, UriKind.Absolute, out var explicitUri)
            ? explicitUri
            : new Uri(sourceBaseUri, archiveName);

        await _downloader.DownloadResumableToFileAsync(
            archivePath,
            manifest.CompressedBytes,
            publicUri,
            BuildPeerAssetUris(peerCacheUris, archiveName),
            _peerMtlsInvoker,
            percentProgress: null,
            ct).ConfigureAwait(false);

        await ExtractAndVerifyErofsSliceAsync(archivePath, erofsCachePath, manifest.RootfsImageSha256, ct).ConfigureAwait(false);
        return erofsCachePath;
    }

    private IReadOnlyList<Uri> BuildPeerAssetUris(IReadOnlyList<Uri> peerCacheUris, string assetName)
        => [.. peerCacheUris.Select(p => new Uri(NormalizePeerSovereignBaseUri(p, _architecture), assetName))];

    private async Task PersistManifestCacheAsync(SignedOsReleaseManifest manifest, CancellationToken ct)
    {
        var bytes = JsonSerializer.SerializeToUtf8Bytes(manifest, SystemLifecycleJsonContext.Default.SignedOsReleaseManifest);
        await VelopackUpdateTransport.AtomicWriteFileAsync(
            Path.Combine(ArchCacheDirectory, $"intochat-os-{_architecture}.manifest.json"),
            bytes,
            ct).ConfigureAwait(false);
    }

    private static async Task ExtractAndVerifyErofsSliceAsync(
        string archivePath,
        string destinationErofsPath,
        string expectedErofsSha256,
        CancellationToken ct)
    {
        byte[] rawDiskBytes;
        await using (var fs = new FileStream(archivePath, FileMode.Open, FileAccess.Read, FileShare.Read, 65536, useAsync: true))
        await using (var zst = new ZLibStream(fs, CompressionMode.Decompress))
        using (var ms = new MemoryStream())
        {
            await zst.CopyToAsync(ms, ct).ConfigureAwait(false);
            rawDiskBytes = ms.ToArray();
        }

        var erofsSlice = LocateErofsPayloadOrWhole(rawDiskBytes, expectedErofsSha256);
        await VelopackUpdateTransport.AtomicWriteFileAsync(destinationErofsPath, erofsSlice, ct).ConfigureAwait(false);
    }

    private static byte[] LocateErofsPayloadOrWhole(byte[] decompressedBytes, string expectedErofsSha256)
    {
        if (MatchesSha256(decompressedBytes, expectedErofsSha256))
        {
            return decompressedBytes;
        }

        ReadOnlySpan<byte> erofsMagic = [0xE2, 0xE1, 0xF5, 0xE0];
        var span = decompressedBytes.AsSpan();
        var searchFrom = 1024;
        while (searchFrom <= span.Length - 4)
        {
            var idx = span[searchFrom..].IndexOf(erofsMagic);
            if (idx < 0) { break; }
            var magicPos = searchFrom + idx;
            var candidateStart = magicPos - 1024;
            if (candidateStart >= 0 && string.Equals(Sha256Digest.Compute(span[candidateStart..]).Hex64, expectedErofsSha256, StringComparison.OrdinalIgnoreCase))
            {
                return span[candidateStart..].ToArray();
            }

            searchFrom = magicPos + 4;
        }

        throw new InvalidOperationException("Decompressed Sovereign OS image did not contain an EROFS partition matching the signed manifest SHA-256.");
    }

    private static bool MatchesSha256(ReadOnlySpan<byte> bytes, string expectedHex64)
        => string.Equals(Convert.ToHexStringLower(SHA256.HashData(bytes)), expectedHex64, StringComparison.OrdinalIgnoreCase);

    private static async Task<bool> FileMatchesSha256Async(string path, string expectedHex64, CancellationToken ct)
    {
        await using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 65536, useAsync: true);
        var hash = await SHA256.HashDataAsync(fs, ct).ConfigureAwait(false);
        return string.Equals(Convert.ToHexStringLower(hash), expectedHex64, StringComparison.OrdinalIgnoreCase);
    }
}
