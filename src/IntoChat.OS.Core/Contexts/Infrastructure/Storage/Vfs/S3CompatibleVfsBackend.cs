using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using DigitalBrain.Capabilities.Storage;

namespace IntoChat.OS.Modules.Infrastructure.Cloud.Vfs;

public sealed class S3CompatibleVfsBackend : ICloudVfsBackend
{
    public const string BackendKind = "s3-compatible";

    private readonly string _backendId;
    private readonly Uri _bucketBaseUri;
    private readonly string _region;
    private readonly string _accessKeyId;
    private readonly byte[] _secretAccessKeyBytes;
    private readonly Func<HttpClient> _httpClientFactory;
    private readonly TimeProvider _clock;

    public S3CompatibleVfsBackend(
        string backendId,
        Uri bucketBaseUri,
        string accessKeyId,
        string secretAccessKey,
        Func<HttpClient> httpClientFactory,
        string region = "auto",
        TimeProvider? clock = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(backendId);
        ArgumentNullException.ThrowIfNull(bucketBaseUri);
        ArgumentException.ThrowIfNullOrWhiteSpace(accessKeyId);
        ArgumentException.ThrowIfNullOrWhiteSpace(secretAccessKey);
        ArgumentNullException.ThrowIfNull(httpClientFactory);

        _backendId = backendId;
        _bucketBaseUri = bucketBaseUri;
        _accessKeyId = accessKeyId;
        _secretAccessKeyBytes = Encoding.UTF8.GetBytes("AWS4" + secretAccessKey);
        _region = string.IsNullOrWhiteSpace(region) ? "auto" : region.Trim();
        _httpClientFactory = httpClientFactory;
        _clock = clock ?? TimeProvider.System;
    }

    public string BackendId => _backendId;

    public string Kind => BackendKind;

    public bool IsConnected => true;

    public async Task PutChunkAsync(string chunkSha256, ReadOnlyMemory<byte> bytes, CancellationToken ct = default)
    {
        var key = $"chunks/{chunkSha256[..2]}/{chunkSha256}.bin";
        using var req = BuildSigV4Request(HttpMethod.Put, key, bytes.Span, "application/octet-stream");
        var client = _httpClientFactory();
        using var resp = await client.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
        resp.EnsureSuccessStatusCode();
    }

    public async Task<byte[]?> GetChunkAsync(string chunkSha256, ByteRange? range = null, CancellationToken ct = default)
    {
        var key = $"chunks/{chunkSha256[..2]}/{chunkSha256}.bin";
        string? rangeHeader = null;
        if (range is { } r)
        {
            rangeHeader = r.Length is { } len && len > 0
                ? string.Create(CultureInfo.InvariantCulture, $"bytes={r.Offset}-{r.Offset + len - 1}")
                : string.Create(CultureInfo.InvariantCulture, $"bytes={r.Offset}-");
        }

        using var req = BuildSigV4Request(HttpMethod.Get, key, ReadOnlySpan<byte>.Empty, contentType: null, rangeHeader: rangeHeader);
        var client = _httpClientFactory();
        using var resp = await client.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
        if (resp.StatusCode == HttpStatusCode.NotFound)
        {
            return null;
        }

        resp.EnsureSuccessStatusCode();
        return await resp.Content.ReadAsByteArrayAsync(ct).ConfigureAwait(false);
    }

    public async Task<VfsCatalogManifest?> StatManifestAsync(string brainId, CancellationToken ct = default)
    {
        var key = $"manifests/{Uri.EscapeDataString(brainId)}.json";
        using var req = BuildSigV4Request(HttpMethod.Get, key, ReadOnlySpan<byte>.Empty);
        var client = _httpClientFactory();
        using var resp = await client.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
        if (resp.StatusCode == HttpStatusCode.NotFound)
        {
            return null;
        }

        resp.EnsureSuccessStatusCode();
        var bytes = await resp.Content.ReadAsByteArrayAsync(ct).ConfigureAwait(false);
        return JsonSerializer.Deserialize(bytes, VfsCatalogJsonContext.Default.VfsCatalogManifest);
    }

    public async Task PushManifestAsync(VfsCatalogManifest manifest, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(manifest);
        var json = JsonSerializer.SerializeToUtf8Bytes(manifest, VfsCatalogJsonContext.Default.VfsCatalogManifest);
        var key = $"manifests/{Uri.EscapeDataString(manifest.BrainId)}.json";
        using var req = BuildSigV4Request(HttpMethod.Put, key, json, "application/json");
        var client = _httpClientFactory();
        using var resp = await client.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
        resp.EnsureSuccessStatusCode();
    }

    public async Task<IReadOnlyList<VfsEntryManifest>> ListRemoteEntriesAsync(string brainId, string? virtualFolderPrefix = null, CancellationToken ct = default)
    {
        var manifest = await StatManifestAsync(brainId, ct).ConfigureAwait(false);
        return manifest?.Entries ?? [];
    }

    internal HttpRequestMessage BuildSigV4Request(
        HttpMethod method,
        string objectKey,
        ReadOnlySpan<byte> payload,
        string? contentType = null,
        string? rangeHeader = null)
    {
        var baseStr = _bucketBaseUri.AbsoluteUri.TrimEnd('/');
        var uri = new Uri($"{baseStr}/{objectKey.TrimStart('/')}", UriKind.Absolute);
        var now = _clock.GetUtcNow();
        var amzDate = now.UtcDateTime.ToString("yyyyMMdd'T'HHmmss'Z'", CultureInfo.InvariantCulture);
        var dateStamp = now.UtcDateTime.ToString("yyyyMMdd", CultureInfo.InvariantCulture);
        var payloadHash = Convert.ToHexStringLower(SHA256.HashData(payload));
        var hostHeader = uri.IsDefaultPort ? uri.Host : string.Create(CultureInfo.InvariantCulture, $"{uri.Host}:{uri.Port}");

        var headers = new SortedDictionary<string, string>(StringComparer.Ordinal)
        {
            ["host"] = hostHeader,
            ["x-amz-content-sha256"] = payloadHash,
            ["x-amz-date"] = amzDate,
        };
        if (!string.IsNullOrEmpty(rangeHeader))
        {
            headers["range"] = rangeHeader;
        }

        var canonicalHeaders = string.Concat(headers.Select(kv => $"{kv.Key}:{kv.Value.Trim()}\n"));
        var signedHeaders = string.Join(';', headers.Keys);
        var canonicalRequest = string.Join(
            '\n',
            method.Method.ToUpperInvariant(),
            uri.AbsolutePath,
            string.Empty,
            canonicalHeaders,
            signedHeaders,
            payloadHash);

        var credentialScope = $"{dateStamp}/{_region}/s3/aws4_request";
        var stringToSign = string.Join(
            '\n',
            "AWS4-HMAC-SHA256",
            amzDate,
            credentialScope,
            Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(canonicalRequest))));

        var signingKey = DeriveSigV4SigningKey(_secretAccessKeyBytes, dateStamp, _region, "s3");
        var signature = Convert.ToHexStringLower(HMACSHA256.HashData(signingKey, Encoding.UTF8.GetBytes(stringToSign)));
        CryptographicOperations.ZeroMemory(signingKey);

        var req = new HttpRequestMessage(method, uri);
        req.Headers.Host = hostHeader;
        req.Headers.TryAddWithoutValidation("x-amz-date", amzDate);
        req.Headers.TryAddWithoutValidation("x-amz-content-sha256", payloadHash);
        if (!string.IsNullOrEmpty(rangeHeader))
        {
            req.Headers.TryAddWithoutValidation("Range", rangeHeader);
        }

        req.Headers.Authorization = new AuthenticationHeaderValue(
            "AWS4-HMAC-SHA256",
            $"Credential={_accessKeyId}/{credentialScope}, SignedHeaders={signedHeaders}, Signature={signature}");

        if (method == HttpMethod.Put || method == HttpMethod.Post)
        {
            req.Content = new ByteArrayContent(payload.ToArray());
            if (!string.IsNullOrEmpty(contentType))
            {
                req.Content.Headers.ContentType = new MediaTypeHeaderValue(contentType);
            }
        }

        return req;
    }

    private static byte[] DeriveSigV4SigningKey(byte[] kSecret, string dateStamp, string region, string service)
    {
        var kDate = HMACSHA256.HashData(kSecret, Encoding.UTF8.GetBytes(dateStamp));
        var kRegion = HMACSHA256.HashData(kDate, Encoding.UTF8.GetBytes(region));
        var kService = HMACSHA256.HashData(kRegion, Encoding.UTF8.GetBytes(service));
        return HMACSHA256.HashData(kService, "aws4_request"u8);
    }
}
