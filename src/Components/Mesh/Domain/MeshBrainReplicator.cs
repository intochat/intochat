using System.Security.Cryptography;
using DigitalBrain;
using DigitalBrain.Capabilities.Mesh;
using DigitalBrain.Runtime.Http.Mesh;

namespace IntoChat.Mesh.Domain;

/// <summary>
/// Splits serialized brain snapshots/journals into fixed-size chunks, seals each chunk client-side with
/// <see cref="ZeroKnowledgeShardSealer"/> (HKDF-SHA256 + AES-256-GCM), deduplicates shards already present on the peer,
/// uploads only delta shards plus an owner-signed <see cref="EncryptedBrainManifest"/>, and restores byte-exact state.
/// </summary>
public sealed class MeshBrainReplicator
{
    public const int DefaultChunkSizeBytes = 1024 * 1024; // 1 MiB

    private readonly MeshPeerClient _client;
    private readonly TimeProvider _clock;
    private readonly int _chunkSizeBytes;
    private readonly bool _useFastCdc;

    public MeshBrainReplicator(
        MeshPeerClient client,
        TimeProvider? clock = null,
        int chunkSizeBytes = DefaultChunkSizeBytes,
        bool useFastCdc = true)
    {
        ArgumentNullException.ThrowIfNull(client);
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(chunkSizeBytes, 0);
        _client = client;
        _clock = clock ?? TimeProvider.System;
        _chunkSizeBytes = chunkSizeBytes;
        _useFastCdc = useFastCdc;
    }

    public async Task<MeshReplicationReceipt> ReplicateAsync(
        BrainId brainId,
        long sequence,
        ReadOnlyMemory<byte> plaintextSnapshot,
        ReadOnlyMemory<byte> ownerMasterKey,
        ECDsa ownerSigningKey,
        string peerId,
        Uri peerEndpointUri,
        PeerCapabilityGrant grant,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(ownerSigningKey);
        ArgumentException.ThrowIfNullOrWhiteSpace(peerId);
        ArgumentNullException.ThrowIfNull(peerEndpointUri);
        ArgumentNullException.ThrowIfNull(grant);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(sequence);

        IReadOnlyList<(int Offset, int Length)> ranges;
        if (_useFastCdc && plaintextSnapshot.Length > 0)
        {
            var avg = Math.Clamp(_chunkSizeBytes, 1024, FastCdcChunker.DefaultMaxSize);
            var min = Math.Max(256, avg / 4);
            var max = Math.Max(avg, avg * 4);
            ranges = FastCdcChunker.Chunk(plaintextSnapshot.Span, min, avg, max);
        }
        else
        {
            var count = ChunkCount(plaintextSnapshot.Length, _chunkSizeBytes);
            var fixedRanges = new List<(int, int)>(count);
            for (var i = 0; i < count; i++)
            {
                var off = i * _chunkSizeBytes;
                var len = Math.Min(_chunkSizeBytes, plaintextSnapshot.Length - off);
                fixedRanges.Add((off, len));
            }

            ranges = fixedRanges;
        }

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

        var now = _clock.GetUtcNow();
        var manifest = ZeroKnowledgeShardSealer.SignManifest(
            brainId,
            sequence,
            orderedCids,
            totalCiphertextBytes,
            now,
            ownerSigningKey);

        await _client.PutManifestAsync(peerEndpointUri, grant, manifest, ct).ConfigureAwait(false);
        return new MeshReplicationReceipt(peerId, sequence, orderedCids.Count, uploadedCount, totalCiphertextBytes, now);
    }

    public async Task<(long Sequence, byte[] PlaintextSnapshot)> RestoreAsync(
        BrainId brainId,
        ReadOnlyMemory<byte> ownerMasterKey,
        ReadOnlyMemory<byte> expectedOwnerSigningSpki,
        Uri peerEndpointUri,
        PeerCapabilityGrant grant,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(peerEndpointUri);
        ArgumentNullException.ThrowIfNull(grant);

        var manifest = await _client.GetManifestAsync(peerEndpointUri, grant, brainId.Value, ct).ConfigureAwait(false)
            ?? throw new KeyNotFoundException($"No EncryptedBrainManifest found for brain '{brainId.Value}' on peer '{peerEndpointUri}'.");

        if (!ZeroKnowledgeShardSealer.VerifyManifest(manifest, expectedOwnerSigningSpki.Span))
        {
            throw new CryptographicException("Remote EncryptedBrainManifest failed owner P-256 signature verification.");
        }

        using var output = new MemoryStream();
        for (var i = 0; i < manifest.OrderedShardCids.Length; i++)
        {
            var cid = ShardCid.Parse(manifest.OrderedShardCids[i]);
            var ciphertext = await _client.GetShardAsync(peerEndpointUri, grant, cid, ct).ConfigureAwait(false)
                ?? throw new KeyNotFoundException($"Missing encrypted shard '{cid}' at index {i} on peer '{peerEndpointUri}'.");

            byte[] plaintext;
            if (_useFastCdc)
            {
                try
                {
                    plaintext = FastCdcMerkleSyncEngine.OpenChunkEnvelope(ownerMasterKey.Span, brainId.Value, cid, ciphertext);
                }
                catch (CryptographicException)
                {
                    plaintext = ZeroKnowledgeShardSealer.OpenShard(ownerMasterKey.Span, brainId, i, cid, ciphertext);
                }
            }
            else
            {
                plaintext = ZeroKnowledgeShardSealer.OpenShard(ownerMasterKey.Span, brainId, i, cid, ciphertext);
            }

            output.Write(plaintext, 0, plaintext.Length);
        }

        return (manifest.Sequence, output.ToArray());
    }

    private static int ChunkCount(int totalBytes, int chunkSize)
        => totalBytes == 0 ? 1 : (totalBytes + chunkSize - 1) / chunkSize;
}
