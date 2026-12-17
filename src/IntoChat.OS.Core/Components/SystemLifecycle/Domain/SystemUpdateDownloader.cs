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

    public async Task<SignedOsReleaseManifest?> FetchReleaseManifestAsync(
        Uri manifestUri,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(manifestUri);
        using var client = _egress.Client(PublicUpdateEgressClient);
        using var resp = await client.GetAsync(manifestUri, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
        if (resp.StatusCode == HttpStatusCode.NotFound)
        {
            return null;
        }

        resp.EnsureSuccessStatusCode();
        await using var stream = await resp.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
        return await JsonSerializer.DeserializeAsync(
            stream,
            SystemLifecycleJsonContext.Default.SignedOsReleaseManifest,
            ct).ConfigureAwait(false);
    }

    public async Task DownloadResumableToFileAsync(
        string stagingFilePath,
        long expectedTotalBytes,
        Uri publicCdnUri,
        IReadOnlyList<Uri>? peerCacheUris = null,
        HttpMessageInvoker? peerMtlsInvoker = null,
        IProgress<int>? percentProgress = null,
        CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(stagingFilePath);
        ArgumentNullException.ThrowIfNull(publicCdnUri);
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(expectedTotalBytes, 0);

        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(stagingFilePath))!);

        if (peerCacheUris is { Count: > 0 } && peerMtlsInvoker is not null)
        {
            foreach (var peerUri in peerCacheUris)
            {
                try
                {
                    var completed = await TryStreamWithResumeAsync(
                        stagingFilePath,
                        expectedTotalBytes,
                        peerUri,
                        peerMtlsInvoker.SendAsync,
                        percentProgress,
                        ct).ConfigureAwait(false);
                    if (completed)
                    {
                        return;
                    }
                }
                catch (Exception ex) when (ex is HttpRequestException or IOException)
                {
                    _logger.LogDebug(ex, "Peer OS update cache '{PeerUri}' unavailable; falling back to next source.", peerUri);
                }
            }
        }

        using var publicClient = _egress.Client(PublicUpdateEgressClient);
        var ok = await TryStreamWithResumeAsync(
            stagingFilePath,
            expectedTotalBytes,
            publicCdnUri,
            (req, token) => publicClient.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, token),
            percentProgress,
            ct).ConfigureAwait(false);

        if (!ok)
        {
            throw new IOException($"Resumable OS update download from '{publicCdnUri}' ended short of {expectedTotalBytes} bytes.");
        }
    }

    private static async Task<bool> TryStreamWithResumeAsync(
        string stagingFilePath,
        long expectedTotalBytes,
        Uri sourceUri,
        Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> sendAsync,
        IProgress<int>? percentProgress,
        CancellationToken ct)
    {
        var existingBytes = File.Exists(stagingFilePath) ? new FileInfo(stagingFilePath).Length : 0L;
        if (existingBytes > expectedTotalBytes)
        {
            File.Delete(stagingFilePath);
            existingBytes = 0L;
        }

        if (existingBytes == expectedTotalBytes)
        {
            percentProgress?.Report(100);
            return true;
        }

        using var req = new HttpRequestMessage(HttpMethod.Get, sourceUri);
        if (existingBytes > 0)
        {
            req.Headers.Range = new RangeHeaderValue(existingBytes, null);
        }

        using var resp = await sendAsync(req, ct).ConfigureAwait(false);
        if (!resp.IsSuccessStatusCode)
        {
            return false;
        }

        var append = existingBytes > 0 && resp.StatusCode == HttpStatusCode.PartialContent;
        if (!append)
        {
            existingBytes = 0L;
        }

        await using var fileStream = new FileStream(
            stagingFilePath,
            append ? FileMode.Append : FileMode.Create,
            FileAccess.Write,
            FileShare.None,
            bufferSize: 65536,
            useAsync: true);

        await using var netStream = await resp.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
        var buffer = new byte[65536];
        var totalWritten = existingBytes;

        while (true)
        {
            var read = await netStream.ReadAsync(buffer, ct).ConfigureAwait(false);
            if (read <= 0)
            {
                break;
            }

            await fileStream.WriteAsync(buffer.AsMemory(0, read), ct).ConfigureAwait(false);
            totalWritten += read;
            var pct = (int)Math.Clamp(totalWritten * 100L / expectedTotalBytes, 0L, 100L);
            percentProgress?.Report(pct);
        }

        await fileStream.FlushAsync(ct).ConfigureAwait(false);
        return totalWritten == expectedTotalBytes;
    }
}
