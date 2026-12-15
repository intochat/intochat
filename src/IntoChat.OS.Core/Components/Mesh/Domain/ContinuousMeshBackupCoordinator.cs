using System.Security.Cryptography;
using DigitalBrain;
using DigitalBrain.Capabilities.Mesh;

namespace IntoChat.Mesh.Domain;

public sealed record ContinuousBackupTickResult(
    int ReplicatedPeerCount,
    long Sequence,
    int TotalShards,
    int UploadedDeltaShards,
    long PaddedSnapshotBytes,
    bool SkippedDueToVoiceOrMeteredNetwork);

/// <summary>
/// Debounced continuous zero-knowledge Mesh backup coordinator (<c>relate.rl</c> + <c>BrainLog</c> checkpoints):
/// <list type="number">
/// <item>Pads the final snapshot boundary to a deterministic <c>4 KiB</c> block alignment (with a 4-byte length trailer) so backup hosts learn zero exact byte-length fingerprints.</item>
/// <item>Splits into 1 MiB convergent <see cref="ZeroKnowledgeShardSealer"/> chunks so unchanged pages produce identical <see cref="ShardCid"/> digests and skip upload via <c>HEAD /mesh/v1/shards/{cid}</c>.</item>
/// <item>Automatically pauses uploads during active Ino live voice calls or metered 5G cellular links (unless explicitly permitted).</item>
/// </list>
/// </summary>
public sealed class ContinuousMeshBackupCoordinator
{
    public const int BlockAlignmentBytes = 4096;

    private readonly MeshBrainReplicator _replicator;
    private readonly TimeProvider _clock;
    private readonly Func<bool>? _isVoiceCallActive;
    private readonly Func<bool>? _isMeteredCellularNetwork;
    private long _lastSequence;

    public ContinuousMeshBackupCoordinator(
        MeshBrainReplicator replicator,
        TimeProvider? clock = null,
        Func<bool>? isVoiceCallActive = null,
        Func<bool>? isMeteredCellularNetwork = null)
    {
        _replicator = replicator ?? throw new ArgumentNullException(nameof(replicator));
        _clock = clock ?? TimeProvider.System;
        _isVoiceCallActive = isVoiceCallActive;
        _isMeteredCellularNetwork = isMeteredCellularNetwork;
    }

    public static byte[] PadTo4KiBBlockBoundary(ReadOnlySpan<byte> rawPlaintext)
    {
        // Format: [4-byte big-endian exact payload length] + [rawPlaintext] + [zero padding up to multiple of 4096 bytes]
        var unpaddedLen = 4 + rawPlaintext.Length;
        var paddedLen = (unpaddedLen + BlockAlignmentBytes - 1) / BlockAlignmentBytes * BlockAlignmentBytes;
        var buffer = new byte[Math.Max(BlockAlignmentBytes, paddedLen)];
        System.Buffers.Binary.BinaryPrimitives.WriteInt32BigEndian(buffer.AsSpan(0, 4), rawPlaintext.Length);
        rawPlaintext.CopyTo(buffer.AsSpan(4));
        return buffer;
    }

    public static byte[] UnpadFrom4KiBBlockBoundary(ReadOnlySpan<byte> paddedPlaintext)
    {
        if (paddedPlaintext.Length < 4 || paddedPlaintext.Length % BlockAlignmentBytes != 0)
        {
            throw new CryptographicException("Invalid 4 KiB block-padded Mesh backup snapshot.");
        }

        var exactLen = System.Buffers.Binary.BinaryPrimitives.ReadInt32BigEndian(paddedPlaintext[..4]);
        if (exactLen < 0 || 4 + exactLen > paddedPlaintext.Length)
        {
            throw new CryptographicException("Corrupt payload length in 4 KiB block-padded Mesh backup snapshot.");
        }

        return paddedPlaintext.Slice(4, exactLen).ToArray();
    }

    public async Task<ContinuousBackupTickResult> RunIncrementalCheckpointAsync(
        BrainId brainId,
        ReadOnlyMemory<byte> rawCheckpointBytes,
        ReadOnlyMemory<byte> ownerMasterKey,
        ECDsa ownerSigningKey,
        IReadOnlyList<MeshPeerTarget> peers,
        Func<long, Task>? onSequenceReplicated = null,
        bool allowOnMeteredCellular = false,
        long revocationEpoch = 0,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(ownerSigningKey);
        ArgumentNullException.ThrowIfNull(peers);

        if ((_isVoiceCallActive?.Invoke() ?? false)
            || (!allowOnMeteredCellular && (_isMeteredCellularNetwork?.Invoke() ?? false)))
        {
            return new ContinuousBackupTickResult(0, Interlocked.Read(ref _lastSequence), 0, 0, 0, SkippedDueToVoiceOrMeteredNetwork: true);
        }

        var eligiblePeers = peers
            .Where(static p => p.AllowedScopes is not null && p.AllowedScopes.Contains(MeshScopes.ShardReadWrite, StringComparer.Ordinal))
            .ToArray();
        if (eligiblePeers.Length == 0)
        {
            return new ContinuousBackupTickResult(0, Interlocked.Read(ref _lastSequence), 0, 0, 0, SkippedDueToVoiceOrMeteredNetwork: false);
        }

        var padded = PadTo4KiBBlockBoundary(rawCheckpointBytes.Span);
        try
        {
            var nextSeq = Interlocked.Increment(ref _lastSequence);
            var now = _clock.GetUtcNow();
            var totalShards = 0;
            var uploadedDelta = 0;
            var replicatedPeers = 0;

            foreach (var peer in eligiblePeers)
            {
                if (!Uri.TryCreate(peer.EndpointUri, UriKind.Absolute, out var peerUri))
                {
                    continue;
                }

                var peerSpki = Convert.FromBase64String(peer.PeerSigningSpkiBase64);
                var grant = CapabilityGrantVerifier.MintGrant(
                    grantId: $"backup-{brainId.Value}-{nextSeq}",
                    issuerBrainId: brainId,
                    issuerSigningKey: ownerSigningKey,
                    subjectPeerId: peer.PeerId,
                    subjectPublicKeySpki: peerSpki,
                    allowedScopes: [MeshScopes.ShardReadWrite, MeshScopes.ShardRead],
                    maxStorageBytes: peer.MaxStorageBytes,
                    maxRequestsPerMinute: Math.Max(60, peer.MaxRequestsPerMinute),
                    issuedAtUtc: now.AddMinutes(-1),
                    expiresAtUtc: now.AddMinutes(15),
                    revocationEpoch: Math.Max(0, revocationEpoch));

                var receipt = await _replicator.ReplicateAsync(
                    brainId,
                    nextSeq,
                    padded,
                    ownerMasterKey,
                    ownerSigningKey,
                    peer.PeerId,
                    peerUri,
                    grant,
                    ct).ConfigureAwait(false);

                totalShards = receipt.TotalShardCount;
                uploadedDelta += receipt.UploadedShardCount;
                replicatedPeers++;
            }

            if (replicatedPeers > 0 && onSequenceReplicated is not null)
            {
                await onSequenceReplicated(nextSeq).ConfigureAwait(false);
            }

            return new ContinuousBackupTickResult(
                ReplicatedPeerCount: replicatedPeers,
                Sequence: nextSeq,
                TotalShards: totalShards,
                UploadedDeltaShards: uploadedDelta,
                PaddedSnapshotBytes: padded.Length,
                SkippedDueToVoiceOrMeteredNetwork: false);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(padded);
        }
    }
}
