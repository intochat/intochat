using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text.Json;
using DigitalBrain;
using DigitalBrain.Capabilities.Mesh;
using DigitalBrain.Capabilities.Storage;
using DigitalBrain.Runtime.Http.Mesh;

namespace IntoChat.OS.Modules.Infrastructure.Cloud.Vfs;

public sealed class CloudMeshShardVfsBackend : ICloudVfsBackend
{
    public const string BackendKind = "intochat-cloud-shards";

    private readonly string _backendId;
    private readonly Uri _cloudBaseUri;
    private readonly BrainId _brainId;
    private readonly Func<HttpClient> _httpClientFactory;
    private readonly byte[] _encryptionKey32;
    private readonly Func<ECDsa> _signingKeyFactory;
    private readonly string? _bearerToken;
    private readonly TimeProvider _clock;
    private readonly ConcurrentDictionary<string, string> _chunkToCid = new(StringComparer.OrdinalIgnoreCase);

    public CloudMeshShardVfsBackend(
        string backendId,
        Uri cloudBaseUri,
        BrainId brainId,
        Func<HttpClient> httpClientFactory,
        ReadOnlySpan<byte> encryptionKey32,
        Func<ECDsa> signingKeyFactory,
        string? bearerToken = null,
        TimeProvider? clock = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(backendId);
        ArgumentNullException.ThrowIfNull(cloudBaseUri);
        ArgumentNullException.ThrowIfNull(httpClientFactory);
        ArgumentNullException.ThrowIfNull(signingKeyFactory);
        if (encryptionKey32.Length < 32)
        {
            throw new ArgumentException("Encryption key must be at least 32 bytes.", nameof(encryptionKey32));
        }

        _backendId = backendId;
        _cloudBaseUri = cloudBaseUri;
        _brainId = brainId;
        _httpClientFactory = httpClientFactory;
        _encryptionKey32 = encryptionKey32[..32].ToArray();
        _signingKeyFactory = signingKeyFactory;
        _bearerToken = bearerToken;
        _clock = clock ?? TimeProvider.System;
    }

    public string BackendId => _backendId;

    public string Kind => BackendKind;

    public bool IsConnected => true;

    public Task PutChunkAsync(string chunkSha256, ReadOnlyMemory<byte> bytes, CancellationToken ct = default)
        => PutChunkWithCidAsync(chunkSha256, bytes, ct);

    public async Task<string?> PutChunkWithCidAsync(string chunkSha256, ReadOnlyMemory<byte> bytes, CancellationToken ct = default)
    {
        var idx = Math.Abs(BitConverter.ToInt64(Convert.FromHexString(chunkSha256[..16]), 0));
        var (cid, cipher) = ZeroKnowledgeShardSealer.SealShard(_encryptionKey32, _brainId, idx, bytes.Span);
        _chunkToCid[chunkSha256.ToLowerInvariant()] = cid.Value;

        var shardUri = new Uri(_cloudBaseUri.AbsoluteUri.TrimEnd('/') + $"/mesh/v1/shards/{cid.Value}", UriKind.Absolute);
        var client = _httpClientFactory();

        using (var headReq = CreateAuthenticatedRequest(HttpMethod.Head, shardUri, [MeshScopes.ShardRead]))
        {
            using var headResp = await client.SendAsync(headReq, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
            if (headResp.IsSuccessStatusCode)
            {
                return cid.Value;
            }
        }

        using var putReq = CreateAuthenticatedRequest(HttpMethod.Put, shardUri, [MeshScopes.ShardReadWrite]);
        putReq.Content = new ByteArrayContent(cipher);
        putReq.Content.Headers.ContentType = new MediaTypeHeaderValue("application/octet-stream");
        using var putResp = await client.SendAsync(putReq, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
        putResp.EnsureSuccessStatusCode();
        return cid.Value;
    }

    public Task<byte[]?> GetChunkAsync(string chunkSha256, ByteRange? range = null, CancellationToken ct = default)
        => GetChunkAsync(chunkSha256, range, cipherCid: null, ct);

    public async Task<byte[]?> GetChunkAsync(string chunkSha256, ByteRange? range, string? cipherCid, CancellationToken ct = default)
    {
        var cidHex = !string.IsNullOrWhiteSpace(cipherCid)
            ? cipherCid.Trim().ToLowerInvariant()
            : (_chunkToCid.GetValueOrDefault(chunkSha256.ToLowerInvariant()) ?? chunkSha256.ToLowerInvariant());
        var shardUri = new Uri(_cloudBaseUri.AbsoluteUri.TrimEnd('/') + $"/mesh/v1/shards/{cidHex}", UriKind.Absolute);
        var client = _httpClientFactory();

        using var req = CreateAuthenticatedRequest(HttpMethod.Get, shardUri, [MeshScopes.ShardRead]);
        using var resp = await client.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
        if (resp.StatusCode == HttpStatusCode.NotFound)
        {
            return null;
        }

        resp.EnsureSuccessStatusCode();
        var cipher = await resp.Content.ReadAsByteArrayAsync(ct).ConfigureAwait(false);
        var idx = Math.Abs(BitConverter.ToInt64(Convert.FromHexString(chunkSha256[..16]), 0));
        var plain = ZeroKnowledgeShardSealer.OpenShard(_encryptionKey32, _brainId, idx, ShardCid.Parse(cidHex), cipher);
        return LocalConfinedVfsBackend.SliceRange(plain, range);
    }

    public async Task<VfsCatalogManifest?> StatManifestAsync(string brainId, CancellationToken ct = default)
    {
        var client = _httpClientFactory();
        var manifestUri = new Uri(_cloudBaseUri.AbsoluteUri.TrimEnd('/') + $"/mesh/v1/manifests/{Uri.EscapeDataString(brainId)}", UriKind.Absolute);
        using var req = CreateAuthenticatedRequest(HttpMethod.Get, manifestUri, [MeshScopes.ShardRead]);
        using var resp = await client.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
        if (resp.StatusCode == HttpStatusCode.NotFound)
        {
            return null;
        }

        resp.EnsureSuccessStatusCode();
        var signed = JsonSerializer.Deserialize(await resp.Content.ReadAsByteArrayAsync(ct).ConfigureAwait(false), MeshJsonContext.Default.EncryptedBrainManifest);
        if (signed is null || signed.OrderedShardCids.Length == 0)
        {
            return null;
        }

        var catalogCid = ShardCid.Parse(signed.OrderedShardCids[0]);
        using var shardReq = CreateAuthenticatedRequest(HttpMethod.Get, new Uri(_cloudBaseUri.AbsoluteUri.TrimEnd('/') + $"/mesh/v1/shards/{catalogCid.Value}"), [MeshScopes.ShardRead]);
        using var shardResp = await client.SendAsync(shardReq, ct).ConfigureAwait(false);
        if (shardResp.StatusCode == HttpStatusCode.NotFound)
        {
            return null;
        }

        shardResp.EnsureSuccessStatusCode();
        var catalogCipher = await shardResp.Content.ReadAsByteArrayAsync(ct).ConfigureAwait(false);
        var plainJson = ZeroKnowledgeShardSealer.OpenShard(_encryptionKey32, new BrainId(brainId), 0, catalogCid, catalogCipher);
        return JsonSerializer.Deserialize(plainJson, VfsCatalogJsonContext.Default.VfsCatalogManifest);
    }

    public async Task PushManifestAsync(VfsCatalogManifest manifest, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(manifest);
        var plainJson = JsonSerializer.SerializeToUtf8Bytes(manifest, VfsCatalogJsonContext.Default.VfsCatalogManifest);
        var bId = new BrainId(manifest.BrainId);
        var (catalogCid, catalogCipher) = ZeroKnowledgeShardSealer.SealShard(_encryptionKey32, bId, 0, plainJson);
        using var key = _signingKeyFactory();
        var signed = ZeroKnowledgeShardSealer.SignManifest(bId, Math.Max(1, manifest.Sequence), [catalogCid], catalogCipher.Length, _clock.GetUtcNow(), key);

        var client = _httpClientFactory();
        using (var putShard = CreateAuthenticatedRequest(HttpMethod.Put, new Uri(_cloudBaseUri.AbsoluteUri.TrimEnd('/') + $"/mesh/v1/shards/{catalogCid.Value}"), [MeshScopes.ShardReadWrite]))
        {
            putShard.Content = new ByteArrayContent(catalogCipher);
            putShard.Content.Headers.ContentType = new MediaTypeHeaderValue("application/octet-stream");
            using var sResp = await client.SendAsync(putShard, ct).ConfigureAwait(false);
            sResp.EnsureSuccessStatusCode();
        }

        using var putManifest = CreateAuthenticatedRequest(HttpMethod.Put, new Uri(_cloudBaseUri.AbsoluteUri.TrimEnd('/') + $"/mesh/v1/manifests/{Uri.EscapeDataString(manifest.BrainId)}"), [MeshScopes.ShardReadWrite]);
        putManifest.Content = new ByteArrayContent(JsonSerializer.SerializeToUtf8Bytes(signed, MeshJsonContext.Default.EncryptedBrainManifest));
        putManifest.Content.Headers.ContentType = new MediaTypeHeaderValue("application/json");
        using var mResp = await client.SendAsync(putManifest, ct).ConfigureAwait(false);
        mResp.EnsureSuccessStatusCode();
    }

    public async Task<IReadOnlyList<VfsEntryManifest>> ListRemoteEntriesAsync(string brainId, string? virtualFolderPrefix = null, CancellationToken ct = default)
    {
        var manifest = await StatManifestAsync(brainId, ct).ConfigureAwait(false);
        return manifest?.Entries ?? [];
    }

    private HttpRequestMessage CreateAuthenticatedRequest(HttpMethod method, Uri uri, string[] scopes)
    {
        var req = new HttpRequestMessage(method, uri);
        if (!string.IsNullOrWhiteSpace(_bearerToken))
        {
            req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", _bearerToken);
        }

        using var key = _signingKeyFactory();
        var now = _clock.GetUtcNow();
        var spki = key.ExportSubjectPublicKeyInfo();
        var grant = CapabilityGrantVerifier.MintGrant(
            grantId: $"cloud-vfs-{Guid.NewGuid():N}",
            issuerBrainId: _brainId,
            issuerSigningKey: key,
            subjectPeerId: "intochat-cloud",
            subjectPublicKeySpki: spki,
            allowedScopes: scopes,
            maxStorageBytes: 100L * 1024 * 1024 * 1024,
            maxRequestsPerMinute: 600,
            issuedAtUtc: now.AddMinutes(-1),
            expiresAtUtc: now.AddMinutes(15),
            revocationEpoch: 0);
        req.Headers.TryAddWithoutValidation(MeshHttpEndpoints.GrantHeaderName, MeshHttpEndpoints.EncodeGrantHeader(grant));
        return req;
    }
}
