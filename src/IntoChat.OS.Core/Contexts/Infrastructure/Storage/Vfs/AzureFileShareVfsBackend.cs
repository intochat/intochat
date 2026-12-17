using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using DigitalBrain.Capabilities.Storage;

namespace IntoChat.OS.Modules.Infrastructure.Cloud.Vfs;

public sealed class AzureFileShareVfsBackend : ICloudVfsBackend
{
    public const string BackendKind = "azure-files";
    public const string MsVersion = "2023-11-03";

    private readonly string _backendId;
    private readonly Uri _shareBaseUri;
    private readonly string? _accountName;
    private readonly byte[]? _sharedKeyBytes;
    private readonly string? _sasQueryToken;
    private readonly Func<HttpClient> _httpClientFactory;
    private readonly TimeProvider _clock;

    public AzureFileShareVfsBackend(
        string backendId,
        Uri shareBaseUri,
        Func<HttpClient> httpClientFactory,
        string? accountName = null,
        string? accountSharedKeyBase64 = null,
        string? sasQueryToken = null,
        TimeProvider? clock = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(backendId);
        ArgumentNullException.ThrowIfNull(shareBaseUri);
        ArgumentNullException.ThrowIfNull(httpClientFactory);
        _backendId = backendId;
        _shareBaseUri = shareBaseUri;
        _httpClientFactory = httpClientFactory;
        _accountName = accountName;
        _sharedKeyBytes = !string.IsNullOrWhiteSpace(accountSharedKeyBase64) ? Convert.FromBase64String(accountSharedKeyBase64) : null;
        _sasQueryToken = sasQueryToken?.TrimStart('?');
        _clock = clock ?? TimeProvider.System;
    }

    public string BackendId => _backendId;
    public string Kind => BackendKind;
    public bool IsConnected => true;

    public async Task PutChunkAsync(string chunkSha256, ReadOnlyMemory<byte> bytes, CancellationToken ct = default)
    {
        var dirRel = $"chunks/{chunkSha256[..2]}";
        await EnsureDirectoryAsync("chunks", ct).ConfigureAwait(false);
        await EnsureDirectoryAsync(dirRel, ct).ConfigureAwait(false);
        await UploadFileWithRangeAsync($"{dirRel}/{chunkSha256}.bin", bytes, "application/octet-stream", ct).ConfigureAwait(false);
    }

    public Task<byte[]?> GetChunkAsync(string chunkSha256, ByteRange? range = null, CancellationToken ct = default)
        => GetFileBytesAsync($"chunks/{chunkSha256[..2]}/{chunkSha256}.bin", range, ct);

    public async Task<VfsCatalogManifest?> StatManifestAsync(string brainId, CancellationToken ct = default)
    {
        var bytes = await GetFileBytesAsync($"manifests/{Uri.EscapeDataString(brainId)}.json", range: null, ct).ConfigureAwait(false);
        return bytes is null ? null : JsonSerializer.Deserialize(bytes, VfsCatalogJsonContext.Default.VfsCatalogManifest);
    }

    public async Task PushManifestAsync(VfsCatalogManifest manifest, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(manifest);
        await EnsureDirectoryAsync("manifests", ct).ConfigureAwait(false);
        var json = JsonSerializer.SerializeToUtf8Bytes(manifest, VfsCatalogJsonContext.Default.VfsCatalogManifest);
        await UploadFileWithRangeAsync($"manifests/{Uri.EscapeDataString(manifest.BrainId)}.json", json, "application/json", ct).ConfigureAwait(false);
    }

    public async Task<IReadOnlyList<VfsEntryManifest>> ListRemoteEntriesAsync(string brainId, string? virtualFolderPrefix = null, CancellationToken ct = default)
        => (await StatManifestAsync(brainId, ct).ConfigureAwait(false))?.Entries ?? [];

    private async Task UploadFileWithRangeAsync(string fileRel, ReadOnlyMemory<byte> bytes, string contentType, CancellationToken ct)
    {
        var client = _httpClientFactory();
        var createHeaders = new SortedDictionary<string, string>(StringComparer.Ordinal)
        {
            ["x-ms-content-length"] = bytes.Length.ToString(CultureInfo.InvariantCulture),
            ["x-ms-type"] = "file",
        };
        using (var createReq = BuildSignedRequest(HttpMethod.Put, fileRel, query: null, createHeaders, contentLength: 0))
        {
            createReq.Content = new ByteArrayContent([]);
            using var createResp = await client.SendAsync(createReq, ct).ConfigureAwait(false);
            createResp.EnsureSuccessStatusCode();
        }

        if (bytes.Length == 0) { return; }

        var rangeHeaders = new SortedDictionary<string, string>(StringComparer.Ordinal)
        {
            ["x-ms-range"] = string.Create(CultureInfo.InvariantCulture, $"bytes=0-{bytes.Length - 1}"),
            ["x-ms-write"] = "update",
        };
        using var rangeReq = BuildSignedRequest(HttpMethod.Put, fileRel, "comp=range", rangeHeaders, bytes.Length, contentType);
        rangeReq.Content = new ReadOnlyMemoryContent(bytes);
        rangeReq.Content.Headers.ContentType = new MediaTypeHeaderValue(contentType);
        using var rangeResp = await client.SendAsync(rangeReq, ct).ConfigureAwait(false);
        rangeResp.EnsureSuccessStatusCode();
    }

    private async Task<byte[]?> GetFileBytesAsync(string relativePath, ByteRange? range, CancellationToken ct)
    {
        var extra = new SortedDictionary<string, string>(StringComparer.Ordinal);
        string? stdRange = null;
        if (range is { } r)
        {
            stdRange = r.Length is { } len && len > 0
                ? string.Create(CultureInfo.InvariantCulture, $"bytes={r.Offset}-{r.Offset + len - 1}")
                : string.Create(CultureInfo.InvariantCulture, $"bytes={r.Offset}-");
            extra["x-ms-range"] = stdRange;
        }

        using var req = BuildSignedRequest(HttpMethod.Get, relativePath, query: null, extra, contentLength: null, rangeHeader: stdRange);
        using var resp = await _httpClientFactory().SendAsync(req, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
        if (resp.StatusCode == HttpStatusCode.NotFound) { return null; }
        resp.EnsureSuccessStatusCode();
        return await resp.Content.ReadAsByteArrayAsync(ct).ConfigureAwait(false);
    }

    private async Task EnsureDirectoryAsync(string relativeDir, CancellationToken ct)
    {
        using var req = BuildSignedRequest(HttpMethod.Put, relativeDir, "restype=directory", extraHeaders: null, contentLength: 0);
        req.Content = new ByteArrayContent([]);
        using var resp = await _httpClientFactory().SendAsync(req, ct).ConfigureAwait(false);
        if (resp.StatusCode != HttpStatusCode.Conflict) { resp.EnsureSuccessStatusCode(); }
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
        var baseStr = _shareBaseUri.GetLeftPart(UriPartial.Path).TrimEnd('/');
        var fullPath = $"{baseStr}/{relativePath.TrimStart('/')}";
        var combinedQuery = string.IsNullOrEmpty(query) ? (_sasQueryToken ?? string.Empty) : string.IsNullOrEmpty(_sasQueryToken) ? query : $"{query}&{_sasQueryToken}";
        var uri = new Uri(string.IsNullOrEmpty(combinedQuery) ? fullPath : $"{fullPath}?{combinedQuery}", UriKind.Absolute);

        var req = new HttpRequestMessage(method, uri);
        var msHeaders = new SortedDictionary<string, string>(StringComparer.Ordinal)
        {
            ["x-ms-date"] = _clock.GetUtcNow().ToString("R", CultureInfo.InvariantCulture),
            ["x-ms-version"] = MsVersion,
        };

        if (extraHeaders is not null)
        {
            foreach (var (k, v) in extraHeaders) { msHeaders[k.ToLowerInvariant()] = v; }
        }

        foreach (var (k, v) in msHeaders) { req.Headers.TryAddWithoutValidation(k, v); }
        if (!string.IsNullOrEmpty(rangeHeader)) { req.Headers.TryAddWithoutValidation("Range", rangeHeader); }

        if (_sharedKeyBytes is { Length: > 0 } && !string.IsNullOrWhiteSpace(_accountName))
        {
            var lenStr = contentLength is > 0 ? contentLength.Value.ToString(CultureInfo.InvariantCulture) : string.Empty;
            var canonicalHeaders = string.Concat(msHeaders.Select(kv => $"{kv.Key}:{kv.Value}\n"));
            var canonicalResource = BuildCanonicalResource(_accountName!, uri, query);
            var stringToSign = string.Join(
                "\n",
                method.Method.ToUpperInvariant(),
                string.Empty,
                string.Empty,
                lenStr,
                string.Empty,
                contentType ?? string.Empty,
                string.Empty,
                string.Empty,
                string.Empty,
                string.Empty,
                string.Empty,
                rangeHeader ?? string.Empty) + "\n" + canonicalHeaders + canonicalResource;

            var sig = Convert.ToBase64String(HMACSHA256.HashData(_sharedKeyBytes, Encoding.UTF8.GetBytes(stringToSign)));
            req.Headers.Authorization = new AuthenticationHeaderValue("SharedKey", $"{_accountName}:{sig}");
        }

        return req;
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
            foreach (var (k, v) in pairs) { sb.Append('\n').Append(k).Append(':').Append(v); }
        }

        return sb.ToString();
    }
}
