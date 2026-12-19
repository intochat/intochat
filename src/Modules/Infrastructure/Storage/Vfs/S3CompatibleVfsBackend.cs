using System.Globalization;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using DigitalBrain.Capabilities.Storage;

namespace IntoChat.OS.Modules.Infrastructure.Cloud.Vfs;

public sealed class S3CompatibleVfsBackend : HttpChunkedVfsBackendBase
{
    public const string BackendKind = "s3-compatible";

    private readonly Uri _bucketBaseUri;
    private readonly string _region;
    private readonly string _accessKeyId;
    private readonly byte[] _secretAccessKeyBytes;

    public S3CompatibleVfsBackend(
        string backendId,
        Uri bucketBaseUri,
        string accessKeyId,
        string secretAccessKey,
        Func<HttpClient> httpClientFactory,
        string region = "auto",
        TimeProvider? clock = null)
        : base(backendId, BackendKind, httpClientFactory, clock)
    {
        ArgumentNullException.ThrowIfNull(bucketBaseUri);
        ArgumentException.ThrowIfNullOrWhiteSpace(accessKeyId);
        ArgumentException.ThrowIfNullOrWhiteSpace(secretAccessKey);
        _bucketBaseUri = bucketBaseUri;
        _accessKeyId = accessKeyId;
        _secretAccessKeyBytes = Encoding.UTF8.GetBytes("AWS4" + secretAccessKey);
        _region = string.IsNullOrWhiteSpace(region) ? "auto" : region.Trim();
    }

    public override async Task PutChunkAsync(string chunkSha256, ReadOnlyMemory<byte> bytes, CancellationToken ct = default)
    {
        using var req = BuildSigV4Request(HttpMethod.Put, $"chunks/{chunkSha256[..2]}/{chunkSha256}.bin", bytes.Span, "application/octet-stream");
        await SendPutBytesAsync(req, ct).ConfigureAwait(false);
    }

    public override Task<byte[]?> GetChunkAsync(string chunkSha256, ByteRange? range = null, CancellationToken ct = default)
    {
        using var req = BuildSigV4Request(HttpMethod.Get, $"chunks/{chunkSha256[..2]}/{chunkSha256}.bin", ReadOnlySpan<byte>.Empty, contentType: null, rangeHeader: FormatRangeHeader(range));
        return SendAndReadOrNullAsync(req, ct);
    }

    public override async Task<VfsCatalogManifest?> StatManifestAsync(string brainId, CancellationToken ct = default)
    {
        using var req = BuildSigV4Request(HttpMethod.Get, $"manifests/{Uri.EscapeDataString(brainId)}.json", ReadOnlySpan<byte>.Empty);
        return DeserializeManifest(await SendAndReadOrNullAsync(req, ct).ConfigureAwait(false));
    }

    public override async Task PushManifestAsync(VfsCatalogManifest manifest, CancellationToken ct = default)
    {
        var json = SerializeManifest(manifest);
        using var req = BuildSigV4Request(HttpMethod.Put, $"manifests/{Uri.EscapeDataString(manifest.BrainId)}.json", json, "application/json");
        await SendPutBytesAsync(req, ct).ConfigureAwait(false);
    }

    internal HttpRequestMessage BuildSigV4Request(
        HttpMethod method,
        string objectKey,
        ReadOnlySpan<byte> payload,
        string? contentType = null,
        string? rangeHeader = null)
    {
        var uri = CombineEndpointUri(_bucketBaseUri, objectKey);
        var now = Clock.GetUtcNow();
        var amzDate = now.UtcDateTime.ToString("yyyyMMdd'T'HHmmss'Z'", CultureInfo.InvariantCulture);
        var dateStamp = now.UtcDateTime.ToString("yyyyMMdd", CultureInfo.InvariantCulture);
        var payloadHash = Convert.ToHexStringLower(SHA256.HashData(payload));
        var hostHeader = uri.IsDefaultPort ? uri.Host : string.Create(CultureInfo.InvariantCulture, $"{uri.Host}:{uri.Port}");

        var headers = new SortedDictionary<string, string>(StringComparer.Ordinal) { ["host"] = hostHeader, ["x-amz-content-sha256"] = payloadHash, ["x-amz-date"] = amzDate };
        if (!string.IsNullOrEmpty(rangeHeader))
        {
            headers["range"] = rangeHeader;
        }

        var (signedHeaders, credentialScope, signature) = ComputeSigV4Signature(method, uri.AbsolutePath, headers, payloadHash, amzDate, dateStamp);
        var req = CreateSigV4Message(method, uri, hostHeader, amzDate, payloadHash, rangeHeader, credentialScope, signedHeaders, signature);
        if (method == HttpMethod.Put || method == HttpMethod.Post)
        {
            AttachBinaryOrJsonContent(req, payload.ToArray(), contentType);
        }

        return req;
    }

    private (string SignedHeaders, string CredentialScope, string Signature) ComputeSigV4Signature(
        HttpMethod method,
        string absolutePath,
        SortedDictionary<string, string> headers,
        string payloadHash,
        string amzDate,
        string dateStamp)
    {
        var canonicalHeaders = string.Concat(headers.Select(kv => $"{kv.Key}:{kv.Value.Trim()}\n"));
        var signedHeaders = string.Join(';', headers.Keys);
        var canonicalRequest = string.Join('\n', method.Method.ToUpperInvariant(), absolutePath, string.Empty, canonicalHeaders, signedHeaders, payloadHash);
        var credentialScope = $"{dateStamp}/{_region}/s3/aws4_request";
        var stringToSign = string.Join('\n', "AWS4-HMAC-SHA256", amzDate, credentialScope, Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(canonicalRequest))));

        var signingKey = DeriveSigV4SigningKey(_secretAccessKeyBytes, dateStamp, _region, "s3");
        var signature = Convert.ToHexStringLower(HMACSHA256.HashData(signingKey, Encoding.UTF8.GetBytes(stringToSign)));
        CryptographicOperations.ZeroMemory(signingKey);
        return (signedHeaders, credentialScope, signature);
    }

    private HttpRequestMessage CreateSigV4Message(
        HttpMethod method,
        Uri uri,
        string hostHeader,
        string amzDate,
        string payloadHash,
        string? rangeHeader,
        string credentialScope,
        string signedHeaders,
        string signature)
    {
        var req = new HttpRequestMessage(method, uri);
        req.Headers.Host = hostHeader;
        _ = req.Headers.TryAddWithoutValidation("x-amz-date", amzDate);
        _ = req.Headers.TryAddWithoutValidation("x-amz-content-sha256", payloadHash);
        if (!string.IsNullOrEmpty(rangeHeader))
        {
            _ = req.Headers.TryAddWithoutValidation("Range", rangeHeader);
        }

        req.Headers.Authorization = new AuthenticationHeaderValue(
            "AWS4-HMAC-SHA256",
            $"Credential={_accessKeyId}/{credentialScope}, SignedHeaders={signedHeaders}, Signature={signature}");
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
