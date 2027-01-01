using System.Diagnostics;
using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using IntoChat.Sdk.AI;
using IntoChat.Sdk.Connectors.Http;
using IntoChat.Sdk.Secrets;
using IntoChat.Sdk.Storage.Cas;
using IntoChat.Software.Assistant.Contracts;
using IntoChat.Telemetry;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Options;

namespace IntoChat.Software.Assistant.Internal.Provisioning;

internal sealed class ArtifactDownloadHttpClient(HttpClient http)
{
    public HttpClient Http { get; } = http;
}

internal sealed class HuggingFaceArtifactHttpClient(HttpClient http)
{
    public HttpClient Http { get; } = http;
}

internal interface IModelDownloadProgressSink
{
    ValueTask OnProgressAsync(
        long bytesReceived,
        long totalBytes,
        string? etag,
        long speedBytesPerSec,
        int? etaSeconds,
        CancellationToken ct);

    ValueTask OnVerifyingAsync(long totalBytes, string? etag, CancellationToken ct);
}

internal sealed class ResumableCasDownloader(
    ArtifactDownloadHttpClient downloadClient,
    IConfiguration? configuration = null,
    IOptions<AssistantOptions>? options = null,
    IFastCdcInformationStore? cas = null,
    IPeerModelBlobSource? peerBlobSource = null,
    HuggingFaceArtifactHttpClient? hfClient = null,
    ISecretStatus? secretStatus = null)
{
    private const int BufferSize = 524_288;
    private const long FlushIntervalBytes = 32L * 1024L * 1024L;

    public string ResolveModelCacheRoot()
    {
        var configured = options?.Value.ModelCacheDirectory
            ?? Environment.GetEnvironmentVariable("INTOCHAT_MODEL_CACHE_DIR");
        if (!string.IsNullOrWhiteSpace(configured))
        {
            return Path.GetFullPath(configured.Trim());
        }

        var pfn = Environment.GetEnvironmentVariable("PACKAGE_FAMILY_NAME");
        if (OperatingSystem.IsWindows() && !string.IsNullOrWhiteSpace(pfn))
        {
            var localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            if (!string.IsNullOrWhiteSpace(localAppData))
            {
                return Path.Combine(localAppData, "Packages", pfn.Trim(), "LocalCache", "IntoChat", "models");
            }
        }

        var home = configuration?["IntoChatOS:Home"]
            ?? Environment.GetEnvironmentVariable("INTOCHAT_HOME")
            ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".intochat");
        return Path.Combine(home.Trim(), "models", "cache");
    }

    public string ResolveModelDirectory(ModelId modelId)
    {
        var safeId = SanitizeModelId(modelId.Value);
        return Path.Combine(ResolveModelCacheRoot(), safeId);
    }

    public async Task<string> DownloadAndVerifyManifestAsync(
        ModelManifest manifest,
        string? knownETag,
        IModelDownloadProgressSink progressSink,
        CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(manifest);
        ArgumentNullException.ThrowIfNull(progressSink);

        var modelDir = ResolveModelDirectory(manifest.Id);
        Directory.CreateDirectory(modelDir);

        var totalManifestBytes = manifest.Artifacts.Sum(static a => Math.Max(0L, a.Bytes));
        long completedPriorBytes = 0L;

        foreach (var artifact in manifest.Artifacts)
        {
            ct.ThrowIfCancellationRequested();
            var finalPath = Path.Combine(modelDir, artifact.FileName);
            var partPath = finalPath + ".part";

            if (File.Exists(finalPath) && await VerifySha256Async(finalPath, artifact.Sha256, ct))
            {
                completedPriorBytes += new FileInfo(finalPath).Length;
                await progressSink.OnProgressAsync(completedPriorBytes, Math.Max(totalManifestBytes, completedPriorBytes), knownETag, 0, 0, ct);
                continue;
            }

            if (peerBlobSource is not null)
            {
                var swLan = Stopwatch.StartNew();
                var lanMatch = await peerBlobSource.TryFindLanPeerWithHashAsync(artifact.Sha256, ct);
                if (lanMatch is not null)
                {
                    var lanBytes = await peerBlobSource.FetchVerifiedBlobAsync(lanMatch, artifact.Sha256, null, ct);
                    if (lanBytes is { Length: > 0 })
                    {
                        await File.WriteAllBytesAsync(partPath, lanBytes, ct);
                        var lanETag = $"iroh-lan:{lanMatch.PeerName}";
                        var effectiveLanTotal = Math.Max(totalManifestBytes, completedPriorBytes + lanBytes.LongLength);
                        var elapsedSec = Math.Max(0.05, swLan.Elapsed.TotalSeconds);
                        var speed = (long)(lanBytes.LongLength / elapsedSec);
                        IntoChatTelemetry.ProvisionerDownloadBytes.Add(lanBytes.LongLength);
                        await progressSink.OnProgressAsync(completedPriorBytes + lanBytes.LongLength, effectiveLanTotal, lanETag, speed, 0, ct);
                        await progressSink.OnVerifyingAsync(effectiveLanTotal, lanETag, ct);

                        var lanSha = await ComputeSha256HexAsync(partPath, ct);
                        if (string.Equals(lanSha, artifact.Sha256, StringComparison.OrdinalIgnoreCase))
                        {
                            IntoChatTelemetry.ProvisionerSha256Verified.Add(1);
                            File.Move(partPath, finalPath, overwrite: true);
                            completedPriorBytes += new FileInfo(finalPath).Length;
                            continue;
                        }

                        TryDeleteFile(partPath);
                    }
                }
            }

            var uri = ResolveDownloadUri(manifest.Id, artifact);
            var existingPartBytes = File.Exists(partPath) ? new FileInfo(partPath).Length : 0L;

            using var response = await SendArtifactGetWithRedirectsAsync(uri, existingPartBytes, artifact.Bytes, knownETag, ct);
            if (response.StatusCode != HttpStatusCode.PartialContent && !response.IsSuccessStatusCode)
            {
                if (IsHuggingFaceUri(uri) && response.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden)
                {
                    throw new HttpRequestException(
                        "huggingface_auth_required: Accept the model license on huggingface.co and set your Hugging Face token in Settings -> AI & Providers (or dotnet user-secrets).",
                        null,
                        response.StatusCode);
                }

                throw new HttpRequestException($"Artifact download failed with HTTP {(int)response.StatusCode} ({response.ReasonPhrase}) for '{artifact.FileName}'.");
            }

            var responseETag = response.Headers.ETag?.ToString() ?? knownETag;
            var isPartial = response.StatusCode == HttpStatusCode.PartialContent && existingPartBytes > 0;
            var artifactReceived = isPartial ? existingPartBytes : 0L;
            var expectedArtifactTotal = artifact.Bytes > 0
                ? artifact.Bytes
                : (response.Content.Headers.ContentLength ?? 0L) + (isPartial ? existingPartBytes : 0L);
            var effectiveTotal = Math.Max(totalManifestBytes, completedPriorBytes + expectedArtifactTotal);

            var sw = Stopwatch.StartNew();
            long sessionReadBytes = 0;

            await using (var remoteStream = await response.Content.ReadAsStreamAsync(ct))
            await using (var fileStream = new FileStream(
                partPath,
                isPartial ? FileMode.Append : FileMode.Create,
                FileAccess.Write,
                FileShare.Read,
                BufferSize,
                FileOptions.Asynchronous | FileOptions.SequentialScan))
            {
                var buffer = new byte[BufferSize];
                long bytesSinceFlush = 0;
                int read;
                while ((read = await remoteStream.ReadAsync(buffer, ct)) > 0)
                {
                    await fileStream.WriteAsync(buffer.AsMemory(0, read), ct);
                    bytesSinceFlush += read;
                    if (bytesSinceFlush >= FlushIntervalBytes || read < buffer.Length)
                    {
                        await fileStream.FlushAsync(ct);
                        bytesSinceFlush = 0;
                    }

                    artifactReceived += read;
                    sessionReadBytes += read;
                    IntoChatTelemetry.ProvisionerDownloadBytes.Add(read);

                    var elapsedSec = Math.Max(0.05, sw.Elapsed.TotalSeconds);
                    var speed = (long)(sessionReadBytes / elapsedSec);
                    var totalReceived = completedPriorBytes + artifactReceived;
                    var remaining = Math.Max(0L, effectiveTotal - totalReceived);
                    int? eta = speed > 0 ? (int)Math.Ceiling(remaining / (double)speed) : null;

                    await progressSink.OnProgressAsync(totalReceived, effectiveTotal, responseETag, speed, eta, ct);
                }

                await fileStream.FlushAsync(ct);
            }

            await progressSink.OnVerifyingAsync(effectiveTotal, responseETag, ct);

            var actualSha = await ComputeSha256HexAsync(partPath, ct);
            if (!string.Equals(actualSha, artifact.Sha256, StringComparison.OrdinalIgnoreCase))
            {
                TryDeleteFile(partPath);
                throw new InvalidDataException($"sha256_mismatch: '{artifact.FileName}' expected {artifact.Sha256}, got {actualSha}.");
            }

            IntoChatTelemetry.ProvisionerSha256Verified.Add(1);
            File.Move(partPath, finalPath, overwrite: true);

            if (cas is not null && new FileInfo(finalPath).Length <= 8 * 1024 * 1024)
            {
                var casBytes = await File.ReadAllBytesAsync(finalPath, ct);
                _ = await cas.PutAsync(casBytes, "application/octet-stream", ct);
            }

            completedPriorBytes += new FileInfo(finalPath).Length;
        }

        return modelDir;
    }

    public void DeleteCachedModel(ModelId modelId)
    {
        var dir = ResolveModelDirectory(modelId);
        if (Directory.Exists(dir))
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    internal static async Task<string> ComputeSha256HexAsync(string filePath, CancellationToken ct)
    {
        await using var stream = File.OpenRead(filePath);
        var hash = await SHA256.HashDataAsync(stream, ct);
        return Convert.ToHexStringLower(hash);
    }

    internal static async Task<bool> VerifySha256Async(string filePath, string expectedHex, CancellationToken ct)
    {
        var actual = await ComputeSha256HexAsync(filePath, ct);
        return string.Equals(actual, expectedHex, StringComparison.OrdinalIgnoreCase);
    }

    private Uri ResolveDownloadUri(ModelId modelId, ModelArtifact artifact)
    {
        if (artifact.DownloadUri.IsLoopback)
        {
            return artifact.DownloadUri;
        }

        if (options?.Value.ArtifactMirrorBaseUri is { } mirror)
        {
            var baseUri = mirror.AbsoluteUri.EndsWith('/') ? mirror : new Uri(mirror.AbsoluteUri + "/");
            return new Uri(baseUri, $"{Uri.EscapeDataString(modelId.Value)}/{Uri.EscapeDataString(artifact.FileName)}");
        }

        return artifact.DownloadUri;
    }

    private static string SanitizeModelId(string raw)
    {
        var chars = raw.Trim().ToCharArray();
        for (var i = 0; i < chars.Length; i++)
        {
            if (chars[i] is '/' or '\\' or ':' or '*' or '?' or '"' or '<' or '>' or '|')
            {
                chars[i] = '_';
            }
        }

        return new string(chars);
    }

    private async Task<HttpResponseMessage> SendArtifactGetWithRedirectsAsync(
        Uri initialUri,
        long existingPartBytes,
        long expectedArtifactBytes,
        string? knownETag,
        CancellationToken ct)
    {
        var hasHfSecret = hfClient is not null
            && secretStatus is not null
            && await HasHuggingFaceTokenAsync(ct);

        var currentUri = initialUri;
        for (var hop = 0; hop < 6; hop++)
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, currentUri);
            if (existingPartBytes > 0 && (expectedArtifactBytes <= 0 || existingPartBytes < expectedArtifactBytes))
            {
                request.Headers.Range = new RangeHeaderValue(existingPartBytes, null);
                if (!string.IsNullOrWhiteSpace(knownETag) && EntityTagHeaderValue.TryParse(knownETag, out var parsedTag))
                {
                    request.Headers.IfRange = new RangeConditionHeaderValue(parsedTag);
                }
            }

            var client = hasHfSecret && IsPinnedHuggingFaceAuthHost(currentUri)
                ? hfClient!.Http
                : downloadClient.Http;

            var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct);
            if (!Egress.IsRedirect(response.StatusCode))
            {
                return response;
            }

            var next = Egress.RedirectTarget(currentUri, response);
            response.Dispose();
            if (next is null)
            {
                throw new HttpRequestException($"Artifact download redirect from '{currentUri.Host}' did not include a valid Location header.");
            }

            currentUri = next;
        }

        throw new HttpRequestException($"Artifact download exceeded maximum redirects starting from '{initialUri}'.");
    }

    private async Task<bool> HasHuggingFaceTokenAsync(CancellationToken ct)
    {
        if (secretStatus is null)
        {
            return false;
        }

        try
        {
            return await secretStatus.IsConfiguredAsync(new BrainId("local"), "provider.huggingface.api_key", ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return false;
        }
    }

    private static bool IsHuggingFaceUri(Uri uri)
    {
        var host = uri.Host;
        return host.Equals("huggingface.co", StringComparison.OrdinalIgnoreCase)
            || host.EndsWith(".huggingface.co", StringComparison.OrdinalIgnoreCase)
            || host.EndsWith(".hf.co", StringComparison.OrdinalIgnoreCase);
    }

    private static bool IsPinnedHuggingFaceAuthHost(Uri uri)
    {
        var host = uri.Host;
        return host.Equals("huggingface.co", StringComparison.OrdinalIgnoreCase)
            || host.Equals("cdn-lfs.huggingface.co", StringComparison.OrdinalIgnoreCase)
            || host.Equals("cdn-lfs-us-1.huggingface.co", StringComparison.OrdinalIgnoreCase)
            || host.Equals("cdn-lfs-eu-1.huggingface.co", StringComparison.OrdinalIgnoreCase)
            || host.Equals("cas-bridge.xethub.hf.co", StringComparison.OrdinalIgnoreCase);
    }

    private static void TryDeleteFile(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
        catch (IOException)
        {
        }
    }
}
