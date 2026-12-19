using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using DigitalBrain.Capabilities.Storage;

namespace IntoChat.OS.Modules.Infrastructure.Cloud.Vfs;

public sealed class AzureFileShareVfsBackend : HttpChunkedVfsBackendBase
{
    public const string BackendKind = "azure-files";
    public const string MsVersion = "2023-11-03";

    private readonly Uri _shareBaseUri;
    private readonly string? _accountName;
    private readonly byte[]? _sharedKeyBytes;
    private readonly string? _sasQueryToken;

    public AzureFileShareVfsBackend(
        string backendId,
        Uri shareBaseUri,
        Func<HttpClient> httpClientFactory,
        string? accountName = null,
        string? accountSharedKeyBase64 = null,
        string? sasQueryToken = null,
        TimeProvider? clock = null)
        : base(backendId, BackendKind, httpClientFactory, clock)
    {
        ArgumentNullException.ThrowIfNull(shareBaseUri);
        _shareBaseUri = shareBaseUri;
        _accountName = accountName;
        _sharedKeyBytes = !string.IsNullOrWhiteSpace(accountSharedKeyBase64) ? Convert.FromBase64String(accountSharedKeyBase64) : null;
        _sasQueryToken = sasQueryToken?.TrimStart('?');
    }

    public override async Task PutChunkAsync(string chunkSha256, ReadOnlyMemory<byte> bytes, CancellationToken ct = default)
    {
        var dirRel = $"chunks/{chunkSha256[..2]}";
        await EnsureDirectoryAsync("chunks", ct).ConfigureAwait(false);
        await EnsureDirectoryAsync(dirRel, ct).ConfigureAwait(false);
        await UploadFileWithRangeAsync($"{dirRel}/{chunkSha256}.bin", bytes, "application/octet-stream", ct).ConfigureAwait(false);
    }

    public override Task<byte[]?> GetChunkAsync(string chunkSha256, ByteRange? range = null, CancellationToken ct = default)
        => GetFileBytesAsync($"chunks/{chunkSha256[..2]}/{chunkSha256}.bin", range, ct);

    public override async Task<VfsCatalogManifest?> StatManifestAsync(string brainId, CancellationToken ct = default)
        => DeserializeManifest(await GetFileBytesAsync($"manifests/{Uri.EscapeDataString(brainId)}.json", range: null, ct).ConfigureAwait(false));

    public override async Task PushManifestAsync(VfsCatalogManifest manifest, CancellationToken ct = default)
    {
        var json = SerializeManifest(manifest);
        await EnsureDirectoryAsync("manifests", ct).ConfigureAwait(false);
        await UploadFileWithRangeAsync($"manifests/{Uri.EscapeDataString(manifest.BrainId)}.json", json, "application/json", ct).ConfigureAwait(false);
    }

    private async Task UploadFileWithRangeAsync(string fileRel, ReadOnlyMemory<byte> bytes, string contentType, CancellationToken ct)
    {
        var createHeaders = new SortedDictionary<string, string>(StringComparer.Ordinal)
        {
            ["x-ms-content-length"] = bytes.Length.ToString(CultureInfo.InvariantCulture),
            ["x-ms-type"] = "file",
        };
        using (var createReq = BuildSignedRequest(HttpMethod.Put, fileRel, query: null, createHeaders, contentLength: 0))
        {
            createReq.Content = new ByteArrayContent([]);
            await SendPutBytesAsync(createReq, ct).ConfigureAwait(false);
        }

        if (bytes.Length == 0)
        {
            return;
        }

        var rangeHeaders = new SortedDictionary<string, string>(StringComparer.Ordinal)
        {
            ["x-ms-range"] = string.Create(CultureInfo.InvariantCulture, $"bytes=0-{bytes.Length - 1}"),
            ["x-ms-write"] = "update",
        };
        using var rangeReq = BuildSignedRequest(HttpMethod.Put, fileRel, "comp=range", rangeHeaders, bytes.Length, contentType);
        rangeReq.Content = new ReadOnlyMemoryContent(bytes);
        rangeReq.Content.Headers.ContentType = new MediaTypeHeaderValue(contentType);
        await SendPutBytesAsync(rangeReq, ct).ConfigureAwait(false);
    }

    private Task<byte[]?> GetFileBytesAsync(string relativePath, ByteRange? range, CancellationToken ct)
    {
        var extra = new SortedDictionary<string, string>(StringComparer.Ordinal);
        var stdRange = FormatRangeHeader(range);
        if (stdRange is not null)
        {
            extra["x-ms-range"] = stdRange;
        }

        using var req = BuildSignedRequest(HttpMethod.Get, relativePath, query: null, extra, contentLength: null, rangeHeader: stdRange);
        return SendAndReadOrNullAsync(req, ct);
    }

    private async Task EnsureDirectoryAsync(string relativeDir, CancellationToken ct)
    {
        using var req = BuildSignedRequest(HttpMethod.Put, relativeDir, "restype=directory", extraHeaders: null, contentLength: 0);
        req.Content = new ByteArrayContent([]);
        using var resp = await HttpClientFactory().SendAsync(req, ct).ConfigureAwait(false);
        if (resp.StatusCode != HttpStatusCode.Conflict)
        {
            _ = resp.EnsureSuccessStatusCode();
        }
    }

    internal HttpRequestMessage BuildSignedRequest(
        HttpMethod method,
        string relativePath,
        string? query,
        SortedDictionary<string, string>? extraHeaders,
        int? contentLength,
        string? contentType = null,
        string? rangeHeader = null)
    {
        var uri = BuildEndpointUri(relativePath, query);
        var req = new HttpRequestMessage(method, uri);
        var msHeaders = BuildMsHeaders(extraHeaders);
        foreach (var (k, v) in msHeaders)
        {
            _ = req.Headers.TryAddWithoutValidation(k, v);
        }

        if (!string.IsNullOrEmpty(rangeHeader))
        {
            _ = req.Headers.TryAddWithoutValidation("Range", rangeHeader);
        }

        SignSharedKeyIfConfigured(req, method, uri, query, msHeaders, contentLength, contentType, rangeHeader);
        return req;
    }

    private Uri BuildEndpointUri(string relativePath, string? query)
    {
        var baseStr = _shareBaseUri.GetLeftPart(UriPartial.Path).TrimEnd('/');
        var fullPath = $"{baseStr}/{relativePath.TrimStart('/')}";
        var combinedQuery = string.IsNullOrEmpty(query)
            ? (_sasQueryToken ?? string.Empty)
            : string.IsNullOrEmpty(_sasQueryToken) ? query : $"{query}&{_sasQueryToken}";
        return new Uri(string.IsNullOrEmpty(combinedQuery) ? fullPath : $"{fullPath}?{combinedQuery}", UriKind.Absolute);
    }

    private SortedDictionary<string, string> BuildMsHeaders(SortedDictionary<string, string>? extraHeaders)
    {
        var msHeaders = new SortedDictionary<string, string>(StringComparer.Ordinal)
        {
            ["x-ms-date"] = Clock.GetUtcNow().ToString("R", CultureInfo.InvariantCulture),
            ["x-ms-version"] = MsVersion,
        };
        if (extraHeaders is not null)
        {
            foreach (var (k, v) in extraHeaders)
            {
                msHeaders[k.ToLowerInvariant()] = v;
            }
        }

        return msHeaders;
    }

    private void SignSharedKeyIfConfigured(
        HttpRequestMessage req, HttpMethod method, Uri uri, string? query, SortedDictionary<string, string> msHeaders, int? contentLength, string? contentType, string? rangeHeader)
    {
        if (_sharedKeyBytes is not { Length: > 0 } || string.IsNullOrWhiteSpace(_accountName)) { return; }
        var lenStr = contentLength is > 0 ? contentLength.Value.ToString(CultureInfo.InvariantCulture) : string.Empty;
        var canonicalHeaders = string.Concat(msHeaders.Select(kv => $"{kv.Key}:{kv.Value}\n"));
        var prefix = $"{method.Method.ToUpperInvariant()}\n\n\n{lenStr}\n\n{contentType ?? string.Empty}\n\n\n\n\n\n{rangeHeader ?? string.Empty}";
        var stringToSign = prefix + "\n" + canonicalHeaders + BuildCanonicalResource(_accountName!, uri, query);
        var sig = Convert.ToBase64String(HMACSHA256.HashData(_sharedKeyBytes, Encoding.UTF8.GetBytes(stringToSign)));
        req.Headers.Authorization = new AuthenticationHeaderValue("SharedKey", $"{_accountName}:{sig}");
    }

    private static string BuildCanonicalResource(string accountName, Uri uri, string? signingQuery)
    {
        var sb = new StringBuilder().Append('/').Append(accountName).Append(uri.AbsolutePath);
        if (!string.IsNullOrWhiteSpace(signingQuery))
        {
            var pairs = signingQuery.Split('&', StringSplitOptions.RemoveEmptyEntries)
                .Select(static p => p.IndexOf('=') is > 0 and var eq
                    ? (Key: p[..eq].ToLowerInvariant(), Val: Uri.UnescapeDataString(p[(eq + 1)..]))
                    : (Key: p.ToLowerInvariant(), Val: string.Empty))
                .OrderBy(static p => p.Key, StringComparer.Ordinal);
            foreach (var (k, v) in pairs)
            {
                _ = sb.Append('\n').Append(k).Append(':').Append(v);
            }
        }

        return sb.ToString();
    }
}
