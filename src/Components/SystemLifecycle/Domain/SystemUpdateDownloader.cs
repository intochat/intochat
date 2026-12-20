using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using DigitalBrain.Capabilities.Http;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace IntoChat.SystemLifecycle.Domain;

public sealed class SystemUpdateDownloader
{
    public const string PublicUpdateEgressClient = "system-lifecycle.public-update";

    private readonly IEgress _egress;
    private readonly ILogger _logger;

    public SystemUpdateDownloader(IEgress egress, ILogger<SystemUpdateDownloader>? logger = null)
    {
        _egress = egress ?? throw new ArgumentNullException(nameof(egress));
        _logger = (ILogger?)logger ?? NullLogger<SystemUpdateDownloader>.Instance;
    }

    public async Task<SignedOsReleaseManifest?> FetchReleaseManifestAsync(Uri manifestUri, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(manifestUri);
        using var client = _egress.Client(PublicUpdateEgressClient);
        using var resp = await client.GetAsync(manifestUri, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
        if (resp.StatusCode == HttpStatusCode.NotFound)
        {
            return null;
        }

        _ = resp.EnsureSuccessStatusCode();
        using var stream = await resp.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
        return await JsonSerializer.DeserializeAsync(
            stream,
            SystemLifecycleJsonContext.Default.SignedOsReleaseManifest,
            ct).ConfigureAwait(false);
    }

    public async Task<byte[]> DownloadBytesVerifiedAsync(
        Uri publicCdnUri,
        string expectedSha256Hex,
        IReadOnlyList<Uri>? peerCacheUris = null,
        HttpMessageInvoker? peerMtlsInvoker = null,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(publicCdnUri);
        ArgumentException.ThrowIfNullOrWhiteSpace(expectedSha256Hex);

        if (peerCacheUris is { Count: > 0 } && peerMtlsInvoker is not null)
        {
            foreach (var peerUri in peerCacheUris)
            {
                var peerBytes = await TryFetchVerifiedBytesAsync(peerUri, expectedSha256Hex, peerMtlsInvoker.SendAsync, ct).ConfigureAwait(false);
                if (peerBytes is not null) { return peerBytes; }
            }
        }

        using var publicClient = _egress.Client(PublicUpdateEgressClient);
        var cdnBytes = await TryFetchVerifiedBytesAsync(
            publicCdnUri,
            expectedSha256Hex,
            (req, token) => publicClient.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, token),
            ct).ConfigureAwait(false);
        return cdnBytes ?? throw new IOException($"Failed to download verified payload '{publicCdnUri}' matching SHA-256 '{expectedSha256Hex}'.");
    }

    private async Task<byte[]?> TryFetchVerifiedBytesAsync(
        Uri uri,
        string expectedSha256Hex,
        Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> sendAsync,
        CancellationToken ct)
    {
        try
        {
            using var req = new HttpRequestMessage(HttpMethod.Get, uri);
            using var resp = await sendAsync(req, ct).ConfigureAwait(false);
            if (!resp.IsSuccessStatusCode) { return null; }
            var bytes = await resp.Content.ReadAsByteArrayAsync(ct).ConfigureAwait(false);
            var actual = Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(bytes));
            return string.Equals(actual, expectedSha256Hex, StringComparison.OrdinalIgnoreCase) ? bytes : null;
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException)
        {
            _logger.LogDebug(ex, "Skipping failed update asset download from '{Uri}'.", uri);
            return null;
        }
    }

    public async Task DownloadResumableToFileAsync(
        string stagingFilePath, long expectedTotalBytes, Uri publicCdnUri,
        IReadOnlyList<Uri>? peerCacheUris = null, HttpMessageInvoker? peerMtlsInvoker = null,
        IProgress<int>? percentProgress = null, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(stagingFilePath);
        ArgumentNullException.ThrowIfNull(publicCdnUri);
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(expectedTotalBytes, 0);
        _ = Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(stagingFilePath))!);

        if (await TryDownloadFromPeersAsync(stagingFilePath, expectedTotalBytes, peerCacheUris, peerMtlsInvoker, percentProgress, ct).ConfigureAwait(false))
        {
            return;
        }

        using var publicClient = _egress.Client(PublicUpdateEgressClient);
        var ok = await TryStreamWithResumeAsync(
            stagingFilePath, expectedTotalBytes, publicCdnUri,
            (req, token) => publicClient.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, token),
            percentProgress, ct).ConfigureAwait(false);
        if (!ok) { throw new IOException($"Resumable OS update download from '{publicCdnUri}' ended short of {expectedTotalBytes} bytes."); }
    }

    private async Task<bool> TryDownloadFromPeersAsync(
        string stagingFilePath,
        long expectedTotalBytes,
        IReadOnlyList<Uri>? peerCacheUris,
        HttpMessageInvoker? peerMtlsInvoker,
        IProgress<int>? percentProgress,
        CancellationToken ct)
    {
        if (peerCacheUris is not { Count: > 0 } || peerMtlsInvoker is null)
        {
            return false;
        }

        foreach (var peerUri in peerCacheUris)
        {
            try
            {
                if (await TryStreamWithResumeAsync(stagingFilePath, expectedTotalBytes, peerUri, peerMtlsInvoker.SendAsync, percentProgress, ct).ConfigureAwait(false))
                {
                    return true;
                }
            }
            catch (Exception ex) when (ex is HttpRequestException or IOException)
            {
                _logger.LogDebug(ex, "Peer OS update cache '{PeerUri}' unavailable; falling back to next source.", peerUri);
            }
        }

        return false;
    }

    private static async Task<bool> TryStreamWithResumeAsync(
        string stagingFilePath,
        long expectedTotalBytes,
        Uri sourceUri,
        Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> sendAsync,
        IProgress<int>? percentProgress,
        CancellationToken ct)
    {
        var existingBytes = PrepareExistingStagingFile(stagingFilePath, expectedTotalBytes);
        if (existingBytes == expectedTotalBytes)
        {
            percentProgress?.Report(100);
            return true;
        }

        using var req = BuildRangeRequest(sourceUri, existingBytes);
        using var resp = await sendAsync(req, ct).ConfigureAwait(false);
        if (!resp.IsSuccessStatusCode)
        {
            return false;
        }

        var append = existingBytes > 0 && resp.StatusCode == HttpStatusCode.PartialContent;
        var startOffset = append ? existingBytes : 0L;
        return await CopyResponseBodyAsync(stagingFilePath, expectedTotalBytes, startOffset, append, resp.Content, percentProgress, ct).ConfigureAwait(false);
    }

    private static long PrepareExistingStagingFile(string stagingFilePath, long expectedTotalBytes)
    {
        var existingBytes = File.Exists(stagingFilePath) ? new FileInfo(stagingFilePath).Length : 0L;
        if (existingBytes > expectedTotalBytes)
        {
            File.Delete(stagingFilePath);
            return 0L;
        }

        return existingBytes;
    }

    private static HttpRequestMessage BuildRangeRequest(Uri sourceUri, long existingBytes)
    {
        var req = new HttpRequestMessage(HttpMethod.Get, sourceUri);
        if (existingBytes > 0)
        {
            req.Headers.Range = new RangeHeaderValue(existingBytes, null);
        }

        return req;
    }

    private static async Task<bool> CopyResponseBodyAsync(
        string stagingFilePath, long expectedTotalBytes, long startOffset, bool append,
        HttpContent content, IProgress<int>? percentProgress, CancellationToken ct)
    {
        await using var fileStream = new FileStream(stagingFilePath, append ? FileMode.Append : FileMode.Create, FileAccess.Write, FileShare.None, 65536, useAsync: true);
        await using var netStream = await content.ReadAsStreamAsync(ct).ConfigureAwait(false);
        var buffer = new byte[65536];
        var totalWritten = startOffset;
        while (true)
        {
            var read = await netStream.ReadAsync(buffer, ct).ConfigureAwait(false);
            if (read <= 0) { break; }
            await fileStream.WriteAsync(buffer.AsMemory(0, read), ct).ConfigureAwait(false);
            totalWritten += read;
            percentProgress?.Report((int)Math.Clamp(totalWritten * 100L / expectedTotalBytes, 0L, 100L));
        }

        await fileStream.FlushAsync(ct).ConfigureAwait(false);
        return totalWritten == expectedTotalBytes;
    }
}
