using System.Collections.Concurrent;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text.Json;
using DigitalBrain;
using DigitalBrain.Capabilities.Mesh;
using DigitalBrain.Capabilities.Storage;
using DigitalBrain.Runtime.Http.Mesh;

namespace IntoChat.OS.Modules.Infrastructure.Cloud.Vfs;

public sealed class CloudMeshShardVfsBackend : HttpChunkedVfsBackendBase
{
    public const string BackendKind = "intochat-cloud-shards";

    private readonly Uri _cloudBaseUri;
    private readonly BrainId _brainId;
    private readonly byte[] _encryptionKey32;
    private readonly Func<ECDsa> _signingKeyFactory;
    private readonly string? _bearerToken;
    private readonly ShardProtectionMode _protectionMode;
    private readonly ConcurrentDictionary<string, string> _chunkToCid = new(StringComparer.OrdinalIgnoreCase);

    public ShardProtectionMode ProtectionMode => _protectionMode;

    public CloudMeshShardVfsBackend(
        string backendId,
        Uri cloudBaseUri,
        BrainId brainId,
        Func<HttpClient> httpClientFactory,
        ReadOnlySpan<byte> encryptionKey32,
        Func<ECDsa> signingKeyFactory,
        string? bearerToken = null,
        TimeProvider? clock = null,
        ShardProtectionMode protectionMode = ShardProtectionMode.PersonalAeadV2)
        : base(backendId, BackendKind, httpClientFactory, clock)
    {
        ArgumentNullException.ThrowIfNull(cloudBaseUri);
        ArgumentNullException.ThrowIfNull(signingKeyFactory);
        if (encryptionKey32.Length < 32)
        {
            throw new ArgumentException("Encryption key must be at least 32 bytes.", nameof(encryptionKey32));
        }

        _cloudBaseUri = cloudBaseUri;
        _brainId = brainId;
        _encryptionKey32 = encryptionKey32[..32].ToArray();
        _signingKeyFactory = signingKeyFactory;
        _bearerToken = bearerToken;
        _protectionMode = protectionMode;
    }

    public override Task PutChunkAsync(string chunkSha256, ReadOnlyMemory<byte> bytes, CancellationToken ct = default)
        => PutChunkWithCidAsync(chunkSha256, bytes, ct);

    public override async Task<string?> PutChunkWithCidAsync(string chunkSha256, ReadOnlyMemory<byte> bytes, CancellationToken ct = default)
    {
        var (cid, payload) = _protectionMode == ShardProtectionMode.PublicSignedV1
            ? (ShardCid.Compute(bytes.Span), bytes.ToArray())
            : ZeroKnowledgeShardSealer.SealShard(_encryptionKey32, _brainId, DeriveShardIndex(chunkSha256), bytes.Span);
        _chunkToCid[chunkSha256.ToLowerInvariant()] = cid.Value;

        var shardUri = CombineEndpointUri(_cloudBaseUri, $"mesh/v1/shards/{cid.Value}");
        using (var headReq = CreateAuthenticatedRequest(HttpMethod.Head, shardUri, [MeshScopes.ShardRead]))
        {
            using var headResp = await HttpClientFactory().SendAsync(headReq, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
            if (headResp.IsSuccessStatusCode)
            {
                return cid.Value;
            }
        }

        using var putReq = CreateAuthenticatedRequest(HttpMethod.Put, shardUri, [MeshScopes.ShardReadWrite]);
        AttachBinaryOrJsonContent(putReq, payload, "application/octet-stream");
        await SendPutBytesAsync(putReq, ct).ConfigureAwait(false);
        return cid.Value;
    }

    public override Task<byte[]?> GetChunkAsync(string chunkSha256, ByteRange? range = null, CancellationToken ct = default)
        => GetChunkAsync(chunkSha256, range, cipherCid: null, ct);

    public override async Task<byte[]?> GetChunkAsync(string chunkSha256, ByteRange? range, string? cipherCid, CancellationToken ct = default)
    {
        var cidHex = !string.IsNullOrWhiteSpace(cipherCid)
            ? cipherCid.Trim().ToLowerInvariant()
            : (_chunkToCid.GetValueOrDefault(chunkSha256.ToLowerInvariant()) ?? chunkSha256.ToLowerInvariant());
        using var req = CreateAuthenticatedRequest(HttpMethod.Get, CombineEndpointUri(_cloudBaseUri, $"mesh/v1/shards/{cidHex}"), [MeshScopes.ShardRead]);
        var payload = await SendAndReadOrNullAsync(req, ct).ConfigureAwait(false);
        if (payload is null)
        {
            return null;
        }

        var expectedCid = ShardCid.Parse(cidHex);
        var plain = _protectionMode == ShardProtectionMode.PublicSignedV1
            ? VerifyPublicShard(expectedCid, payload)
            : ZeroKnowledgeShardSealer.OpenShard(_encryptionKey32, _brainId, DeriveShardIndex(chunkSha256), expectedCid, payload);
        return LocalConfinedVfsBackend.SliceRange(plain, range);
    }

    private static byte[] VerifyPublicShard(ShardCid expectedCid, byte[] payload)
        => ShardCid.Compute(payload) == expectedCid
            ? payload
            : throw new CryptographicException($"Public shard CID mismatch for '{expectedCid}'.");

    public override async Task<VfsCatalogManifest?> StatManifestAsync(string brainId, CancellationToken ct = default)
    {
        using var req = CreateAuthenticatedRequest(HttpMethod.Get, CombineEndpointUri(_cloudBaseUri, $"mesh/v1/manifests/{Uri.EscapeDataString(brainId)}"), [MeshScopes.ShardRead]);
        var manifestBytes = await SendAndReadOrNullAsync(req, ct).ConfigureAwait(false);
        if (manifestBytes is null)
        {
            return null;
        }

        var signed = JsonSerializer.Deserialize(manifestBytes, MeshJsonContext.Default.EncryptedBrainManifest);
        if (signed is null || signed.OrderedShardCids.Length == 0)
        {
            return null;
        }

        var catalogCid = ShardCid.Parse(signed.OrderedShardCids[0]);
        using var shardReq = CreateAuthenticatedRequest(HttpMethod.Get, CombineEndpointUri(_cloudBaseUri, $"mesh/v1/shards/{catalogCid.Value}"), [MeshScopes.ShardRead]);
        var catalogCipher = await SendAndReadOrNullAsync(shardReq, ct).ConfigureAwait(false);
        return catalogCipher is null
            ? null
            : DeserializeManifest(ZeroKnowledgeShardSealer.OpenShard(_encryptionKey32, new BrainId(brainId), 0, catalogCid, catalogCipher));
    }

    public override async Task PushManifestAsync(VfsCatalogManifest manifest, CancellationToken ct = default)
    {
        var plainJson = SerializeManifest(manifest);
        var bId = new BrainId(manifest.BrainId);
        var (catalogCid, catalogCipher) = ZeroKnowledgeShardSealer.SealShard(_encryptionKey32, bId, 0, plainJson);
        using var key = _signingKeyFactory();
        var signed = ZeroKnowledgeShardSealer.SignManifest(bId, Math.Max(1, manifest.Sequence), [catalogCid], catalogCipher.Length, Clock.GetUtcNow(), key);

        using (var putShard = CreateAuthenticatedRequest(HttpMethod.Put, CombineEndpointUri(_cloudBaseUri, $"mesh/v1/shards/{catalogCid.Value}"), [MeshScopes.ShardReadWrite]))
        {
            AttachBinaryOrJsonContent(putShard, catalogCipher, "application/octet-stream");
            await SendPutBytesAsync(putShard, ct).ConfigureAwait(false);
        }

        using var putManifest = CreateAuthenticatedRequest(HttpMethod.Put, CombineEndpointUri(_cloudBaseUri, $"mesh/v1/manifests/{Uri.EscapeDataString(manifest.BrainId)}"), [MeshScopes.ShardReadWrite]);
        AttachBinaryOrJsonContent(putManifest, JsonSerializer.SerializeToUtf8Bytes(signed, MeshJsonContext.Default.EncryptedBrainManifest), "application/json");
        await SendPutBytesAsync(putManifest, ct).ConfigureAwait(false);
    }

    private HttpRequestMessage CreateAuthenticatedRequest(HttpMethod method, Uri uri, string[] scopes)
    {
        var req = new HttpRequestMessage(method, uri);
        if (!string.IsNullOrWhiteSpace(_bearerToken))
        {
            req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", _bearerToken);
        }

        using var key = _signingKeyFactory();
        var now = Clock.GetUtcNow();
        var grant = CapabilityGrantVerifier.MintGrant(
            $"cloud-vfs-{Guid.NewGuid():N}",
            _brainId,
            key,
            "intochat-cloud",
            key.ExportSubjectPublicKeyInfo(),
            scopes,
            100L * 1024 * 1024 * 1024,
            600,
            now.AddMinutes(-1),
            now.AddMinutes(15),
            0);
        _ = req.Headers.TryAddWithoutValidation(MeshHttpEndpoints.GrantHeaderName, MeshHttpEndpoints.EncodeGrantHeader(grant));
        return req;
    }
}
