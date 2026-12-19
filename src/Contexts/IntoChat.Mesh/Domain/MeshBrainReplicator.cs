using System.Security.Cryptography;
using DigitalBrain;
using DigitalBrain.Capabilities.Mesh;
using DigitalBrain.Runtime.Http.Mesh;

namespace IntoChat.Mesh.Domain;

public sealed class MeshBrainReplicator
{
    public const int DefaultChunkSizeBytes = 1024 * 1024;

    private readonly MeshPeerClient _client;
    private readonly TimeProvider _clock;
    private readonly int _chunkSizeBytes;
    private readonly bool _useFastCdc;
    private readonly SystematicReedSolomonCodec _erasureCodec;
    private readonly SplitKeyspaceKadRouter? _kadRouter;

    public MeshBrainReplicator(
        MeshPeerClient client,
        TimeProvider? clock = null,
        int chunkSizeBytes = DefaultChunkSizeBytes,
        bool useFastCdc = true,
        SystematicReedSolomonCodec? erasureCodec = null,
        SplitKeyspaceKadRouter? kadRouter = null)
    {
        ArgumentNullException.ThrowIfNull(client);
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(chunkSizeBytes, 0);
        _client = client;
        _clock = clock ?? TimeProvider.System;
        _chunkSizeBytes = chunkSizeBytes;
        _useFastCdc = useFastCdc;
        _erasureCodec = erasureCodec ?? new SystematicReedSolomonCodec();
        _kadRouter = kadRouter;
    }

    public ErasureStripeResult EncodeErasureStripe(ReadOnlySpan<byte> stripe)
        => _erasureCodec.EncodeStripe(stripe);

    public IReadOnlyList<KadPeerContact> SelectErasurePeers(ReadOnlySpan<byte> erasureMerkleRoot32)
        => _kadRouter is null
            ? []
            : _kadRouter.FindClosestPeers(KadKeyspace.PrivateRendezvous, erasureMerkleRoot32, SystematicReedSolomonCodec.TotalShards);

    public async Task<MeshReplicationReceipt> ReplicateAsync(
        BrainId brainId, long sequence, ReadOnlyMemory<byte> plaintextSnapshot, ReadOnlyMemory<byte> ownerMasterKey,
        ECDsa ownerSigningKey, string peerId, Uri peerEndpointUri, PeerCapabilityGrant grant, CancellationToken ct = default)
    {
        ValidateReplicateArgs(ownerSigningKey, peerId, peerEndpointUri, grant, sequence);
        var ranges = ComputeRanges(plaintextSnapshot.Span);
        var (orderedCids, totalCiphertextBytes, uploadedCount) = await UploadDeltaShardsAsync(
            brainId, plaintextSnapshot, ownerMasterKey, peerEndpointUri, grant, ranges, ct).ConfigureAwait(false);
        var now = _clock.GetUtcNow();
        var manifest = ZeroKnowledgeShardSealer.SignManifest(brainId, sequence, orderedCids, totalCiphertextBytes, now, ownerSigningKey);
        await _client.PutManifestAsync(peerEndpointUri, grant, manifest, ct).ConfigureAwait(false);
        return new MeshReplicationReceipt(peerId, sequence, orderedCids.Count, uploadedCount, totalCiphertextBytes, now);
    }

    private static void ValidateReplicateArgs(ECDsa ownerSigningKey, string peerId, Uri peerEndpointUri, PeerCapabilityGrant grant, long sequence)
    {
        ArgumentNullException.ThrowIfNull(ownerSigningKey);
        ArgumentException.ThrowIfNullOrWhiteSpace(peerId);
        ArgumentNullException.ThrowIfNull(peerEndpointUri);
        ArgumentNullException.ThrowIfNull(grant);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(sequence);
    }

    private IReadOnlyList<(int Offset, int Length)> ComputeRanges(ReadOnlySpan<byte> plaintext)
    {
        if (_useFastCdc && plaintext.Length > 0)
        {
            var avg = Math.Clamp(_chunkSizeBytes, 1024, FastCdcChunker.DefaultMaxSize);
            return FastCdcChunker.Chunk(plaintext, Math.Max(256, avg / 4), avg, Math.Max(avg, avg * 4));
        }

        var count = plaintext.Length == 0 ? 1 : (plaintext.Length + _chunkSizeBytes - 1) / _chunkSizeBytes;
        var fixedRanges = new List<(int, int)>(count);
        for (var i = 0; i < count; i++)
        {
            var off = i * _chunkSizeBytes;
            fixedRanges.Add((off, Math.Min(_chunkSizeBytes, plaintext.Length - off)));
        }

        return fixedRanges;
    }

    private async Task<(List<ShardCid> Cids, long TotalBytes, int Uploaded)> UploadDeltaShardsAsync(
        BrainId brainId, ReadOnlyMemory<byte> plaintextSnapshot, ReadOnlyMemory<byte> ownerMasterKey,
        Uri peerEndpointUri, PeerCapabilityGrant grant, IReadOnlyList<(int Offset, int Length)> ranges, CancellationToken ct)
    {
        var orderedCids = new List<ShardCid>(ranges.Count);
        long totalCiphertextBytes = 0;
        var uploadedCount = 0;
        for (var i = 0; i < ranges.Count; i++)
        {
            var (offset, length) = ranges[i];
            var slice = plaintextSnapshot.Slice(offset, length);
            var (cid, ciphertext) = _useFastCdc
                ? FastCdcMerkleSyncEngine.SealChunkEnvelope(ownerMasterKey.Span, brainId.Value, slice.Span)
                : ZeroKnowledgeShardSealer.SealShard(ownerMasterKey.Span, brainId, i, slice.Span);
            orderedCids.Add(cid);
            totalCiphertextBytes += ciphertext.Length;
            if (!await _client.HasShardAsync(peerEndpointUri, grant, cid, ct).ConfigureAwait(false))
            {
                await _client.PutShardAsync(peerEndpointUri, grant, cid, ciphertext, ct).ConfigureAwait(false);
                uploadedCount++;
            }
        }

        return (orderedCids, totalCiphertextBytes, uploadedCount);
    }

    public async Task<(long Sequence, byte[] PlaintextSnapshot)> RestoreAsync(
        BrainId brainId, ReadOnlyMemory<byte> ownerMasterKey, ReadOnlyMemory<byte> expectedOwnerSigningSpki,
        Uri peerEndpointUri, PeerCapabilityGrant grant, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(peerEndpointUri);
        ArgumentNullException.ThrowIfNull(grant);
        var manifest = await _client.GetManifestAsync(peerEndpointUri, grant, brainId.Value, ct).ConfigureAwait(false)
            ?? throw new KeyNotFoundException($"No EncryptedBrainManifest found for brain '{brainId.Value}' on peer '{peerEndpointUri}'.");
        if (!ZeroKnowledgeShardSealer.VerifyManifest(manifest, expectedOwnerSigningSpki.Span))
        {
            throw new CryptographicException("Remote EncryptedBrainManifest failed owner P-256 signature verification.");
        }

        return (manifest.Sequence, await DownloadAndUnsealShardsAsync(brainId, ownerMasterKey, peerEndpointUri, grant, manifest, ct).ConfigureAwait(false));
    }

    private async Task<byte[]> DownloadAndUnsealShardsAsync(
        BrainId brainId, ReadOnlyMemory<byte> ownerMasterKey, Uri peerEndpointUri, PeerCapabilityGrant grant, EncryptedBrainManifest manifest, CancellationToken ct)
    {
        using var output = new MemoryStream();
        for (var i = 0; i < manifest.OrderedShardCids.Length; i++)
        {
            var cid = ShardCid.Parse(manifest.OrderedShardCids[i]);
            var ciphertext = await _client.GetShardAsync(peerEndpointUri, grant, cid, ct).ConfigureAwait(false)
                ?? throw new KeyNotFoundException($"Missing encrypted shard '{cid}' at index {i} on peer '{peerEndpointUri}'.");
            var plaintext = UnsealShardBytes(brainId, ownerMasterKey.Span, i, cid, ciphertext);
            output.Write(plaintext, 0, plaintext.Length);
        }

        return output.ToArray();
    }

    private byte[] UnsealShardBytes(BrainId brainId, ReadOnlySpan<byte> masterKey, int index, ShardCid cid, byte[] ciphertext)
    {
        if (!_useFastCdc) { return ZeroKnowledgeShardSealer.OpenShard(masterKey, brainId, index, cid, ciphertext); }
        try { return FastCdcMerkleSyncEngine.OpenChunkEnvelope(masterKey, brainId.Value, cid, ciphertext); }
        catch (CryptographicException) { return ZeroKnowledgeShardSealer.OpenShard(masterKey, brainId, index, cid, ciphertext); }
    }
}
