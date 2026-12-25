using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using IntoChat.Capabilities.Http;
using Polly;
using Polly.Retry;

namespace IntoChat.Modules.Devices.Runtimes;

internal sealed record VerifiedAssetRequest(
    Uri Url,
    string FileName,
    long? ExpectedBytes,
    string? ExpectedSha256,
    bool AllowResume = true,
    int BufferSize = 262_144,
    long ProgressReportStrideCap = 4_194_304L);

public static class VerifiedAssetDownloader
{
    public const double RequiredDiskHeadroomFactor = 1.15;
    private const int MaxRedirects = 5;

    private static readonly ResiliencePipeline RetryPipeline = new ResiliencePipelineBuilder()
        .AddRetry(new RetryStrategyOptions
        {
            MaxRetryAttempts = 2,
            Delay = TimeSpan.FromSeconds(1),
            BackoffType = DelayBackoffType.Exponential,
            ShouldHandle = new PredicateBuilder().Handle<HttpRequestException>().Handle<IOException>(),
        }).Build();

    internal static async Task<long> DownloadAndVerifyAsync(
        HttpClient client, VerifiedAssetRequest asset, string destinationPath, long baseBytes, long totalBytes,
        Action<long> reportBytes, Action reportVerifying, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(client);
        ArgumentNullException.ThrowIfNull(asset);
        EnsureDiskHeadroom(destinationPath, asset.ExpectedBytes, ResolveExistingOffset(destinationPath, asset));

        var (written, remoteSha) = await RetryPipeline.ExecuteAsync(
            async token => await DownloadCoreAsync(client, asset, destinationPath, baseBytes, totalBytes, reportBytes, token).ConfigureAwait(false),
            ct).ConfigureAwait(false);

        reportVerifying();
        var effectiveSha = string.IsNullOrWhiteSpace(asset.ExpectedSha256) ? remoteSha : asset.ExpectedSha256;
        if (!string.IsNullOrWhiteSpace(effectiveSha))
        {
            await VerifySha256OrThrowAsync(destinationPath, asset.FileName, effectiveSha, ct).ConfigureAwait(false);
        }
        else if (asset.ExpectedBytes is { } expected && written != expected)
        {
            TryDeleteFile(destinationPath);
            throw new InvalidOperationException($"Size mismatch for '{asset.FileName}' (expected {expected}, got {written}).");
        }
        return baseBytes + (asset.ExpectedBytes ?? written);
    }

    public static async Task<string> ComputeSha256Async(string path, int bufferSize, CancellationToken ct)
    {
        await using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, bufferSize, useAsync: true);
        var hash = await SHA256.HashDataAsync(stream, ct).ConfigureAwait(false);
        return Convert.ToHexStringLower(hash);
    }

    public static async Task VerifySha256OrThrowAsync(string path, string fileName, string expectedSha256, CancellationToken ct)
    {
        var actualSha = await ComputeSha256Async(path, 262_144, ct).ConfigureAwait(false);
        if (!string.Equals(actualSha, expectedSha256, StringComparison.OrdinalIgnoreCase))
        {
            TryDeleteFile(path);
            throw new InvalidOperationException($"Checksum mismatch for '{fileName}' (expected {expectedSha256}, got {actualSha}).");
        }
    }

    private static async Task<(long Written, string? RemoteSha256)> DownloadCoreAsync(
        HttpClient client, VerifiedAssetRequest asset, string destinationPath, long baseBytes, long totalBytes, Action<long> reportBytes, CancellationToken ct)
    {
        var existingOffset = ResolveExistingOffset(destinationPath, asset);
        if (asset.ExpectedBytes is { } expected && existingOffset == expected)
        {
            reportBytes(baseBytes + expected);
            return (expected, null);
        }

        using var response = await SendWithRedirectsAsync(client, asset.Url, existingOffset, ct).ConfigureAwait(false);
        existingOffset = NormalizeResponseOffset(response, existingOffset);
        await using var source = await response.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
        var mode = existingOffset > 0 ? FileMode.Append : FileMode.Create;
        await using var target = new FileStream(destinationPath, mode, FileAccess.Write, FileShare.None, asset.BufferSize, useAsync: true);
        var written = await CopyStreamAsync(source, target, asset, existingOffset, baseBytes, totalBytes, reportBytes, ct).ConfigureAwait(false);
        return (written, ExtractHexSha256(response));
    }

    private static string? ExtractHexSha256(HttpResponseMessage response)
    {
        var candidate = response.Headers.TryGetValues("X-Linked-Etag", out var linked) ? linked.FirstOrDefault() : response.Headers.ETag?.Tag;
        var clean = candidate?.Trim().Trim('"');
        return clean is { Length: 64 } && clean.All(Uri.IsHexDigit) ? clean : null;
    }

    private static long ResolveExistingOffset(string destinationPath, VerifiedAssetRequest asset)
    {
        if (!asset.AllowResume || asset.ExpectedBytes is not { } expected || !File.Exists(destinationPath))
        {
            return 0;
        }

        var length = new FileInfo(destinationPath).Length;
        if (length <= expected)
        {
            return length;
        }

        TryDeleteFile(destinationPath);
        return 0;
    }

    private static long NormalizeResponseOffset(HttpResponseMessage response, long existingOffset)
    {
        if (existingOffset > 0 && response.StatusCode == HttpStatusCode.OK)
        {
            return 0;
        }

        if (response.StatusCode != HttpStatusCode.PartialContent)
        {
            response.EnsureSuccessStatusCode();
        }

        return existingOffset;
    }

    private static async Task<long> CopyStreamAsync(
        Stream source, FileStream target, VerifiedAssetRequest asset, long existingOffset, long baseBytes, long totalBytes, Action<long> reportBytes, CancellationToken ct)
    {
        var buffer = new byte[asset.BufferSize];
        var reportStride = Math.Min(asset.ProgressReportStrideCap, Math.Max(1L, totalBytes / 50));
        long written = existingOffset;
        long lastReported = existingOffset;
        if (written > 0) { reportBytes(baseBytes + written); }

        while (true)
        {
            var read = await source.ReadAsync(buffer, ct).ConfigureAwait(false);
            if (read == 0) { break; }
            await target.WriteAsync(buffer.AsMemory(0, read), ct).ConfigureAwait(false);
            written += read;
            if (written - lastReported >= reportStride || (totalBytes > 0 && baseBytes + written == totalBytes))
            {
                lastReported = written;
                reportBytes(baseBytes + written);
            }
        }

        if (written > lastReported) { reportBytes(baseBytes + written); }
        return written;
    }

    private static async Task<HttpResponseMessage> SendWithRedirectsAsync(
        HttpClient client,
        Uri initialUrl,
        long rangeOffset,
        CancellationToken ct)
    {
        var current = initialUrl;
        for (var hop = 0; ; hop++)
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, current);
            if (rangeOffset > 0)
            {
                request.Headers.Range = new RangeHeaderValue(rangeOffset, null);
            }

            var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
            if (!Egress.IsRedirect(response.StatusCode))
            {
                return response;
            }

            current = ValidateNextRedirect(initialUrl, current, response, hop);
        }
    }

    private static Uri ValidateNextRedirect(Uri initialUrl, Uri current, HttpResponseMessage response, int hop)
    {
        try
        {
            if (hop >= MaxRedirects)
            {
                throw new HttpRequestException($"More than {MaxRedirects} redirects while downloading '{initialUrl}'.");
            }

            var next = Egress.RedirectTarget(current, response)
                ?? throw new HttpRequestException($"Redirect from '{current.Host}' named no Location header.");
            if (next.Scheme != Uri.UriSchemeHttps && next.Scheme != initialUrl.Scheme)
            {
                throw new HttpRequestException($"Refusing insecure redirect from '{current}' to '{next}'.");
            }

            return next;
        }
        finally
        {
            response.Dispose();
        }
    }

    public static void EnsureDiskHeadroom(
        string destinationPath,
        long? expectedBytes,
        long existingOffset,
        Func<string, long>? getAvailableFreeBytes = null)
    {
        if (expectedBytes is not { } expected || expected <= existingOffset) { return; }
        var remaining = expected - existingOffset;
        var required = (long)Math.Ceiling(remaining * RequiredDiskHeadroomFactor);
        var available = (getAvailableFreeBytes ?? GetDriveFreeBytes)(destinationPath);
        if (available < required)
        {
            throw new IOException(
                $"Insufficient disk space for '{Path.GetFileName(destinationPath)}': need {required} bytes (1.15x headroom), available {available} bytes.");
        }
    }

    private static long GetDriveFreeBytes(string destinationPath)
    {
        var full = Path.GetFullPath(destinationPath);
        var root = Path.GetPathRoot(full) ?? full;
        return new DriveInfo(root).AvailableFreeSpace;
    }

    internal static void TryDeleteFile(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
        catch (IOException error) { System.Diagnostics.Debug.WriteLine(error); }
        catch (UnauthorizedAccessException error) { System.Diagnostics.Debug.WriteLine(error); }
    }
}
