using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using DigitalBrain;
using DigitalBrain.Capabilities.Storage;

namespace IntoChat.OS.Modules.Infrastructure.Cloud.Vfs;

public abstract class HttpChunkedVfsBackendBase : ICloudVfsBackend
{
    protected Func<HttpClient> HttpClientFactory { get; }

    protected TimeProvider Clock { get; }

    protected HttpChunkedVfsBackendBase(
        string backendId,
        string kind,
        Func<HttpClient> httpClientFactory,
        TimeProvider? clock)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(backendId);
        ArgumentException.ThrowIfNullOrWhiteSpace(kind);
        ArgumentNullException.ThrowIfNull(httpClientFactory);
        BackendId = backendId;
        Kind = kind;
        HttpClientFactory = httpClientFactory;
        Clock = clock ?? TimeProvider.System;
    }

    public string BackendId { get; }

    public string Kind { get; }

    public virtual bool IsConnected => true;

    public abstract Task PutChunkAsync(string chunkSha256, ReadOnlyMemory<byte> bytes, CancellationToken ct = default);

    public virtual async Task<string?> PutChunkWithCidAsync(string chunkSha256, ReadOnlyMemory<byte> bytes, CancellationToken ct = default)
    {
        await PutChunkAsync(chunkSha256, bytes, ct).ConfigureAwait(false);
        return null;
    }

    public abstract Task<byte[]?> GetChunkAsync(string chunkSha256, ByteRange? range = null, CancellationToken ct = default);

    public virtual Task<byte[]?> GetChunkAsync(string chunkSha256, ByteRange? range, string? cipherCid, CancellationToken ct = default)
        => GetChunkAsync(chunkSha256, range, ct);

    public abstract Task<VfsCatalogManifest?> StatManifestAsync(string brainId, CancellationToken ct = default);

    public abstract Task PushManifestAsync(VfsCatalogManifest manifest, CancellationToken ct = default);

    public async Task<IReadOnlyList<VfsEntryManifest>> ListRemoteEntriesAsync(
        string brainId,
        string? virtualFolderPrefix = null,
        CancellationToken ct = default)
        => (await StatManifestAsync(brainId, ct).ConfigureAwait(false))?.Entries ?? [];

    protected static string? FormatRangeHeader(ByteRange? range)
    {
        if (range is not { } r)
        {
            return null;
        }

        return r.Length is { } len && len > 0
            ? string.Create(CultureInfo.InvariantCulture, $"bytes={r.Offset}-{r.Offset + len - 1}")
            : string.Create(CultureInfo.InvariantCulture, $"bytes={r.Offset}-");
    }

    protected async Task<byte[]?> SendAndReadOrNullAsync(HttpRequestMessage request, CancellationToken ct)
    {
        using var resp = await HttpClientFactory().SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
        if (resp.StatusCode == HttpStatusCode.NotFound)
        {
            return null;
        }

        _ = resp.EnsureSuccessStatusCode();
        return await resp.Content.ReadAsByteArrayAsync(ct).ConfigureAwait(false);
    }

    protected async Task SendPutBytesAsync(HttpRequestMessage request, CancellationToken ct)
    {
        using var resp = await HttpClientFactory().SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
        _ = resp.EnsureSuccessStatusCode();
    }

    protected static VfsCatalogManifest? DeserializeManifest(byte[]? bytes)
        => bytes is null ? null : JsonSerializer.Deserialize(bytes, VfsCatalogJsonContext.Default.VfsCatalogManifest);

    protected static byte[] SerializeManifest(VfsCatalogManifest manifest)
    {
        ArgumentNullException.ThrowIfNull(manifest);
        return JsonSerializer.SerializeToUtf8Bytes(manifest, VfsCatalogJsonContext.Default.VfsCatalogManifest);
    }

    protected static Uri CombineEndpointUri(Uri baseUri, string relativePath)
        => new(baseUri.AbsoluteUri.TrimEnd('/') + "/" + relativePath.TrimStart('/'), UriKind.Absolute);

    protected static long DeriveShardIndex(string chunkSha256)
        => Math.Abs(BitConverter.ToInt64(Convert.FromHexString(chunkSha256[..16]), 0));

    protected static void AttachBinaryOrJsonContent(HttpRequestMessage req, byte[]? body, string? contentType)
    {
        if (body is null)
        {
            return;
        }

        req.Content = new ByteArrayContent(body);
        if (!string.IsNullOrEmpty(contentType))
        {
            req.Content.Headers.ContentType = new MediaTypeHeaderValue(contentType);
        }
    }
}
