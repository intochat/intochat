using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text.Json;
using DigitalBrain;
using DigitalBrain.Capabilities.Mesh;
using DigitalBrain.Capabilities.Storage;
using DigitalBrain.Runtime.Http.Mesh;
using IntoChat.Mesh;

namespace IntoChat.OS.Modules.Infrastructure.Cloud.Vfs;

public sealed class MeshPeerCasVfsBackend : ICloudVfsBackend
{
    public const string DefaultBackendId = "sovereign-mesh-cas";
    public const string BackendKind = "mesh-p2p-cas";

    private readonly BrainId _brainId;
    private readonly Func<IReadOnlyList<MeshPeerTarget>> _peersSource;
    private readonly Func<HttpClient> _httpClientFactory;
    private readonly byte[] _encryptionKey32;
    private readonly Func<ECDsa> _signingKeyFactory;
    private readonly TimeProvider _clock;
    private readonly ConcurrentDictionary<string, string> _chunkToCipherCid = new(StringComparer.OrdinalIgnoreCase);

    public MeshPeerCasVfsBackend(
        BrainId brainId,
        Func<IReadOnlyList<MeshPeerTarget>> peersSource,
        Func<HttpClient> httpClientFactory,
        ReadOnlySpan<byte> encryptionKey32,
        Func<ECDsa> signingKeyFactory,
        TimeProvider? clock = null)
    {
        ArgumentNullException.ThrowIfNull(peersSource);
        ArgumentNullException.ThrowIfNull(httpClientFactory);
        ArgumentNullException.ThrowIfNull(signingKeyFactory);
        if (encryptionKey32.Length < 32)
        {
            throw new ArgumentException("Encryption key must be at least 32 bytes.", nameof(encryptionKey32));
        }

        _brainId = brainId;
        _peersSource = peersSource;
        _httpClientFactory = httpClientFactory;
        _encryptionKey32 = encryptionKey32[..32].ToArray();
        _signingKeyFactory = signingKeyFactory;
        _clock = clock ?? TimeProvider.System;
    }

    public string BackendId => DefaultBackendId;
    public string Kind => BackendKind;
    public bool IsConnected => _peersSource().Count > 0;

    public Task PutChunkAsync(string chunkSha256, ReadOnlyMemory<byte> bytes, CancellationToken ct = default)
        => PutChunkWithCidAsync(chunkSha256, bytes, ct);

    public async Task<string?> PutChunkWithCidAsync(string chunkSha256, ReadOnlyMemory<byte> bytes, CancellationToken ct = default)
    {
        var (cid, sealedFrame) = SealConvergent(chunkSha256, bytes.Span);
        _chunkToCipherCid[chunkSha256.ToLowerInvariant()] = cid.Value;

        foreach (var peer in _peersSource())
        {
            if (!Uri.TryCreate(peer.EndpointUri, UriKind.Absolute, out var baseUri)) { continue; }
            using var grantKey = _signingKeyFactory();
            var grant = MintPeerGrant(peer, grantKey, [MeshScopes.ShardReadWrite, MeshScopes.ShardRead]);
            var client = _httpClientFactory();
            var shardUri = new Uri(baseUri.AbsoluteUri.TrimEnd('/') + $"/mesh/v1/shards/{cid.Value}", UriKind.Absolute);

            using var headReq = CreateGrantRequest(HttpMethod.Head, shardUri, grant);
            using var headResp = await client.SendAsync(headReq, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
            if (headResp.IsSuccessStatusCode) { continue; }

            using var putReq = CreateGrantRequest(HttpMethod.Put, shardUri, grant, sealedFrame, "application/octet-stream");
            using var putResp = await client.SendAsync(putReq, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
            putResp.EnsureSuccessStatusCode();
        }

        return cid.Value;
    }

    public Task<byte[]?> GetChunkAsync(string chunkSha256, ByteRange? range = null, CancellationToken ct = default)
        => GetChunkAsync(chunkSha256, range, cipherCid: null, ct);

    public async Task<byte[]?> GetChunkAsync(string chunkSha256, ByteRange? range, string? cipherCid, CancellationToken ct = default)
    {
        var cidHex = !string.IsNullOrWhiteSpace(cipherCid)
            ? cipherCid.Trim().ToLowerInvariant()
            : (_chunkToCipherCid.GetValueOrDefault(chunkSha256.ToLowerInvariant()) ?? chunkSha256.ToLowerInvariant());
        foreach (var peer in _peersSource())
        {
            if (!Uri.TryCreate(peer.EndpointUri, UriKind.Absolute, out var baseUri)) { continue; }
            using var grantKey = _signingKeyFactory();
            var grant = MintPeerGrant(peer, grantKey, [MeshScopes.ShardRead]);
            var getUri = new Uri(baseUri.AbsoluteUri.TrimEnd('/') + $"/mesh/v1/shards/{cidHex}", UriKind.Absolute);
            using var getReq = CreateGrantRequest(HttpMethod.Get, getUri, grant);
            using var resp = await _httpClientFactory().SendAsync(getReq, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
            if (resp.StatusCode == HttpStatusCode.NotFound) { continue; }

            resp.EnsureSuccessStatusCode();
            var cipher = await resp.Content.ReadAsByteArrayAsync(ct).ConfigureAwait(false);
            var plain = OpenConvergent(chunkSha256, ShardCid.Parse(cidHex), cipher);
            return LocalConfinedVfsBackend.SliceRange(plain, range);
        }

        return null;
    }

    public async Task<VfsCatalogManifest?> StatManifestAsync(string brainId, CancellationToken ct = default)
    {
        foreach (var peer in _peersSource())
        {
            if (!Uri.TryCreate(peer.EndpointUri, UriKind.Absolute, out var baseUri)) { continue; }
            using var grantKey = _signingKeyFactory();
            var grant = MintPeerGrant(peer, grantKey, [MeshScopes.ShardRead]);
            var client = _httpClientFactory();
            using var req = CreateGrantRequest(HttpMethod.Get, new Uri(baseUri.AbsoluteUri.TrimEnd('/') + $"/mesh/v1/manifests/{Uri.EscapeDataString(brainId)}"), grant);
            using var resp = await client.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
            if (resp.StatusCode == HttpStatusCode.NotFound) { continue; }

            resp.EnsureSuccessStatusCode();
            var encryptedManifest = JsonSerializer.Deserialize(await resp.Content.ReadAsByteArrayAsync(ct).ConfigureAwait(false), MeshJsonContext.Default.EncryptedBrainManifest);
            if (encryptedManifest is null || encryptedManifest.OrderedShardCids.Length == 0) { continue; }

            var catalogShardCid = ShardCid.Parse(encryptedManifest.OrderedShardCids[0]);
            using var shardReq = CreateGrantRequest(HttpMethod.Get, new Uri(baseUri.AbsoluteUri.TrimEnd('/') + $"/mesh/v1/shards/{catalogShardCid.Value}"), grant);
            using var shardResp = await client.SendAsync(shardReq, ct).ConfigureAwait(false);
            if (!shardResp.IsSuccessStatusCode) { continue; }

            var catalogCipher = await shardResp.Content.ReadAsByteArrayAsync(ct).ConfigureAwait(false);
            var catalogJson = ZeroKnowledgeShardSealer.OpenShard(_encryptionKey32, new BrainId(brainId), 0, catalogShardCid, catalogCipher);
            return JsonSerializer.Deserialize(catalogJson, VfsCatalogJsonContext.Default.VfsCatalogManifest);
        }

        return null;
    }

    public async Task PushManifestAsync(VfsCatalogManifest manifest, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(manifest);
        var json = JsonSerializer.SerializeToUtf8Bytes(manifest, VfsCatalogJsonContext.Default.VfsCatalogManifest);
        var bId = new BrainId(manifest.BrainId);
        var (catalogCid, catalogCipher) = ZeroKnowledgeShardSealer.SealShard(_encryptionKey32, bId, 0, json);
        using var signKey = _signingKeyFactory();
        var signed = ZeroKnowledgeShardSealer.SignManifest(bId, Math.Max(1, manifest.Sequence), [catalogCid], catalogCipher.Length, _clock.GetUtcNow(), signKey);
        var wireJson = JsonSerializer.SerializeToUtf8Bytes(signed, MeshJsonContext.Default.EncryptedBrainManifest);

        foreach (var peer in _peersSource())
        {
            if (!Uri.TryCreate(peer.EndpointUri, UriKind.Absolute, out var baseUri)) { continue; }
            var grant = MintPeerGrant(peer, signKey, [MeshScopes.ShardReadWrite, MeshScopes.ShardRead]);
            var client = _httpClientFactory();

            using (var putShard = CreateGrantRequest(HttpMethod.Put, new Uri(baseUri.AbsoluteUri.TrimEnd('/') + $"/mesh/v1/shards/{catalogCid.Value}"), grant, catalogCipher, "application/octet-stream"))
            {
                using var sResp = await client.SendAsync(putShard, ct).ConfigureAwait(false);
                sResp.EnsureSuccessStatusCode();
            }

            using var putManifest = CreateGrantRequest(HttpMethod.Put, new Uri(baseUri.AbsoluteUri.TrimEnd('/') + $"/mesh/v1/manifests/{Uri.EscapeDataString(manifest.BrainId)}"), grant, wireJson, "application/json");
            using var mResp = await client.SendAsync(putManifest, ct).ConfigureAwait(false);
            mResp.EnsureSuccessStatusCode();
        }
    }

    public async Task<IReadOnlyList<VfsEntryManifest>> ListRemoteEntriesAsync(string brainId, string? virtualFolderPrefix = null, CancellationToken ct = default)
        => (await StatManifestAsync(brainId, ct).ConfigureAwait(false))?.Entries ?? [];

    private (ShardCid Cid, byte[] Frame) SealConvergent(string chunkSha256, ReadOnlySpan<byte> plaintext)
        => ZeroKnowledgeShardSealer.SealShard(_encryptionKey32, _brainId, Math.Abs(BitConverter.ToInt64(Convert.FromHexString(chunkSha256[..16]), 0)), plaintext);

    private byte[] OpenConvergent(string chunkSha256, ShardCid cid, ReadOnlySpan<byte> ciphertext)
        => ZeroKnowledgeShardSealer.OpenShard(_encryptionKey32, _brainId, Math.Abs(BitConverter.ToInt64(Convert.FromHexString(chunkSha256[..16]), 0)), cid, ciphertext);

    private static HttpRequestMessage CreateGrantRequest(HttpMethod method, Uri uri, PeerCapabilityGrant grant, byte[]? body = null, string? contentType = null)
    {
        var req = new HttpRequestMessage(method, uri);
        req.Headers.TryAddWithoutValidation(MeshHttpEndpoints.GrantHeaderName, MeshHttpEndpoints.EncodeGrantHeader(grant));
        if (body is not null)
        {
            req.Content = new ByteArrayContent(body);
            if (!string.IsNullOrEmpty(contentType)) { req.Content.Headers.ContentType = new MediaTypeHeaderValue(contentType); }
        }

        return req;
    }

    private PeerCapabilityGrant MintPeerGrant(MeshPeerTarget peer, ECDsa signingKey, string[] scopes)
    {
        var now = _clock.GetUtcNow();
        var peerSpki = string.IsNullOrWhiteSpace(peer.PeerSigningSpkiBase64)
            ? signingKey.ExportSubjectPublicKeyInfo()
            : Convert.FromBase64String(peer.PeerSigningSpkiBase64);
        return CapabilityGrantVerifier.MintGrant(
            $"vfs-{Guid.NewGuid():N}",
            _brainId,
            signingKey,
            peer.PeerId,
            peerSpki,
            scopes,
            Math.Max(64L * 1024 * 1024, peer.MaxStorageBytes),
            Math.Max(120, peer.MaxRequestsPerMinute),
            now.AddMinutes(-1),
            now.AddMinutes(10),
            revocationEpoch: 0);
    }
}
