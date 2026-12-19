using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text.Json;
using DigitalBrain;
using DigitalBrain.Capabilities.Mesh;
using DigitalBrain.Capabilities.Storage;
using DigitalBrain.Runtime.Http.Mesh;
using IntoChat.Mesh;

namespace IntoChat.OS.Modules.Infrastructure.Cloud.Vfs;

public sealed class MeshPeerCasVfsBackend : HttpChunkedVfsBackendBase
{
    public const string DefaultBackendId = "sovereign-mesh-cas";
    public const string BackendKind = "mesh-p2p-cas";

    private readonly BrainId _brainId;
    private readonly Func<IReadOnlyList<MeshPeerTarget>> _peersSource;
    private readonly byte[] _encryptionKey32;
    private readonly Func<ECDsa> _signingKeyFactory;
    private readonly ShardProtectionMode _protectionMode;
    private readonly ConcurrentDictionary<string, string> _chunkToCipherCid = new(StringComparer.OrdinalIgnoreCase);

    public ShardProtectionMode ProtectionMode => _protectionMode;

    public MeshPeerCasVfsBackend(
        BrainId brainId,
        Func<IReadOnlyList<MeshPeerTarget>> peersSource,
        Func<HttpClient> httpClientFactory,
        ReadOnlySpan<byte> encryptionKey32,
        Func<ECDsa> signingKeyFactory,
        TimeProvider? clock = null,
        ShardProtectionMode protectionMode = ShardProtectionMode.PersonalAeadV2)
        : base(DefaultBackendId, BackendKind, httpClientFactory, clock)
    {
        ArgumentNullException.ThrowIfNull(peersSource);
        ArgumentNullException.ThrowIfNull(signingKeyFactory);
        if (encryptionKey32.Length < 32)
        {
            throw new ArgumentException("Encryption key must be at least 32 bytes.", nameof(encryptionKey32));
        }

        _brainId = brainId;
        _peersSource = peersSource;
        _encryptionKey32 = encryptionKey32[..32].ToArray();
        _signingKeyFactory = signingKeyFactory;
        _protectionMode = protectionMode;
    }

    public override bool IsConnected => _peersSource().Count > 0;

    public override Task PutChunkAsync(string chunkSha256, ReadOnlyMemory<byte> bytes, CancellationToken ct = default)
        => PutChunkWithCidAsync(chunkSha256, bytes, ct);

    public override async Task<string?> PutChunkWithCidAsync(string chunkSha256, ReadOnlyMemory<byte> bytes, CancellationToken ct = default)
    {
        var (cid, payload) = _protectionMode == ShardProtectionMode.PublicSignedV1
            ? (ShardCid.Compute(bytes.Span), bytes.ToArray())
            : ZeroKnowledgeShardSealer.SealShard(_encryptionKey32, _brainId, DeriveShardIndex(chunkSha256), bytes.Span);
        _chunkToCipherCid[chunkSha256.ToLowerInvariant()] = cid.Value;

        foreach (var peer in _peersSource())
        {
            if (!Uri.TryCreate(peer.EndpointUri, UriKind.Absolute, out var baseUri))
            {
                continue;
            }

            await PutShardToPeerAsync(peer, baseUri, cid.Value, payload, ct).ConfigureAwait(false);
        }

        return cid.Value;
    }

    public override Task<byte[]?> GetChunkAsync(string chunkSha256, ByteRange? range = null, CancellationToken ct = default)
        => GetChunkAsync(chunkSha256, range, cipherCid: null, ct);

    public override async Task<byte[]?> GetChunkAsync(string chunkSha256, ByteRange? range, string? cipherCid, CancellationToken ct = default)
    {
        var cidHex = !string.IsNullOrWhiteSpace(cipherCid)
            ? cipherCid.Trim().ToLowerInvariant()
            : (_chunkToCipherCid.GetValueOrDefault(chunkSha256.ToLowerInvariant()) ?? chunkSha256.ToLowerInvariant());

        foreach (var peer in _peersSource())
        {
            if (!Uri.TryCreate(peer.EndpointUri, UriKind.Absolute, out var baseUri))
            {
                continue;
            }

            using var grantKey = _signingKeyFactory();
            var grant = MintPeerGrant(peer, grantKey, [MeshScopes.ShardRead]);
            using var getReq = CreateGrantRequest(HttpMethod.Get, CombineEndpointUri(baseUri, $"mesh/v1/shards/{cidHex}"), grant);
            var payload = await SendAndReadOrNullAsync(getReq, ct).ConfigureAwait(false);
            if (payload is null)
            {
                continue;
            }

            var plain = UnsealOrVerifyShard(chunkSha256, ShardCid.Parse(cidHex), payload);
            return LocalConfinedVfsBackend.SliceRange(plain, range);
        }

        return null;
    }

    private byte[] UnsealOrVerifyShard(string chunkSha256, ShardCid expectedCid, byte[] payload)
        => _protectionMode == ShardProtectionMode.PublicSignedV1
            ? (ShardCid.Compute(payload) == expectedCid ? payload : throw new CryptographicException($"Public shard CID mismatch for '{expectedCid}'."))
            : ZeroKnowledgeShardSealer.OpenShard(_encryptionKey32, _brainId, DeriveShardIndex(chunkSha256), expectedCid, payload);

    public override async Task<VfsCatalogManifest?> StatManifestAsync(string brainId, CancellationToken ct = default)
    {
        foreach (var peer in _peersSource())
        {
            if (!Uri.TryCreate(peer.EndpointUri, UriKind.Absolute, out var baseUri))
            {
                continue;
            }

            if (await FetchPeerManifestAsync(peer, baseUri, brainId, ct).ConfigureAwait(false) is { } manifest)
            {
                return manifest;
            }
        }

        return null;
    }

    public override async Task PushManifestAsync(VfsCatalogManifest manifest, CancellationToken ct = default)
    {
        var json = SerializeManifest(manifest);
        var bId = new BrainId(manifest.BrainId);
        var (catalogCid, catalogCipher) = ZeroKnowledgeShardSealer.SealShard(_encryptionKey32, bId, 0, json);
        using var signKey = _signingKeyFactory();
        var signed = ZeroKnowledgeShardSealer.SignManifest(bId, Math.Max(1, manifest.Sequence), [catalogCid], catalogCipher.Length, Clock.GetUtcNow(), signKey);
        var wireJson = JsonSerializer.SerializeToUtf8Bytes(signed, MeshJsonContext.Default.EncryptedBrainManifest);

        foreach (var peer in _peersSource())
        {
            if (!Uri.TryCreate(peer.EndpointUri, UriKind.Absolute, out var baseUri))
            {
                continue;
            }

            var grant = MintPeerGrant(peer, signKey, [MeshScopes.ShardReadWrite, MeshScopes.ShardRead]);
            using (var putShard = CreateGrantRequest(HttpMethod.Put, CombineEndpointUri(baseUri, $"mesh/v1/shards/{catalogCid.Value}"), grant, catalogCipher, "application/octet-stream"))
            {
                await SendPutBytesAsync(putShard, ct).ConfigureAwait(false);
            }

            using var putManifest = CreateGrantRequest(HttpMethod.Put, CombineEndpointUri(baseUri, $"mesh/v1/manifests/{Uri.EscapeDataString(manifest.BrainId)}"), grant, wireJson, "application/json");
            await SendPutBytesAsync(putManifest, ct).ConfigureAwait(false);
        }
    }

    private async Task PutShardToPeerAsync(MeshPeerTarget peer, Uri baseUri, string cidValue, byte[] sealedFrame, CancellationToken ct)
    {
        using var grantKey = _signingKeyFactory();
        var grant = MintPeerGrant(peer, grantKey, [MeshScopes.ShardReadWrite, MeshScopes.ShardRead]);
        var shardUri = CombineEndpointUri(baseUri, $"mesh/v1/shards/{cidValue}");

        using (var headReq = CreateGrantRequest(HttpMethod.Head, shardUri, grant))
        {
            using var headResp = await HttpClientFactory().SendAsync(headReq, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
            if (headResp.IsSuccessStatusCode)
            {
                return;
            }
        }

        using var putReq = CreateGrantRequest(HttpMethod.Put, shardUri, grant, sealedFrame, "application/octet-stream");
        await SendPutBytesAsync(putReq, ct).ConfigureAwait(false);
    }

    private async Task<VfsCatalogManifest?> FetchPeerManifestAsync(MeshPeerTarget peer, Uri baseUri, string brainId, CancellationToken ct)
    {
        using var grantKey = _signingKeyFactory();
        var grant = MintPeerGrant(peer, grantKey, [MeshScopes.ShardRead]);
        using var req = CreateGrantRequest(HttpMethod.Get, CombineEndpointUri(baseUri, $"mesh/v1/manifests/{Uri.EscapeDataString(brainId)}"), grant);
        var manifestBytes = await SendAndReadOrNullAsync(req, ct).ConfigureAwait(false);
        if (manifestBytes is null)
        {
            return null;
        }

        var encryptedManifest = JsonSerializer.Deserialize(manifestBytes, MeshJsonContext.Default.EncryptedBrainManifest);
        if (encryptedManifest is null || encryptedManifest.OrderedShardCids.Length == 0)
        {
            return null;
        }

        var catalogShardCid = ShardCid.Parse(encryptedManifest.OrderedShardCids[0]);
        using var shardReq = CreateGrantRequest(HttpMethod.Get, CombineEndpointUri(baseUri, $"mesh/v1/shards/{catalogShardCid.Value}"), grant);
        var catalogCipher = await SendAndReadOrNullAsync(shardReq, ct).ConfigureAwait(false);
        return catalogCipher is null
            ? null
            : DeserializeManifest(ZeroKnowledgeShardSealer.OpenShard(_encryptionKey32, new BrainId(brainId), 0, catalogShardCid, catalogCipher));
    }

    private static HttpRequestMessage CreateGrantRequest(HttpMethod method, Uri uri, PeerCapabilityGrant grant, byte[]? body = null, string? contentType = null)
    {
        var req = new HttpRequestMessage(method, uri);
        _ = req.Headers.TryAddWithoutValidation(MeshHttpEndpoints.GrantHeaderName, MeshHttpEndpoints.EncodeGrantHeader(grant));
        AttachBinaryOrJsonContent(req, body, contentType);
        return req;
    }

    private PeerCapabilityGrant MintPeerGrant(MeshPeerTarget peer, ECDsa signingKey, string[] scopes)
    {
        var now = Clock.GetUtcNow();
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
