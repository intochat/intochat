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

public sealed class ContinuousMeshBackupCoordinator(
    MeshBrainReplicator replicator,
    TimeProvider? clock = null,
    Func<bool>? isVoiceCallActive = null,
    Func<bool>? isMeteredCellularNetwork = null)
{
    public const int BlockAlignmentBytes = 4096;
    public const string MeshApiPrefix = "/mesh/v1";

    private readonly MeshBrainReplicator _replicator = replicator ?? throw new ArgumentNullException(nameof(replicator));
    private readonly TimeProvider _clock = clock ?? TimeProvider.System;
    private long _lastSequence;

    public static Uri NormalizeMeshEndpointUri(Uri endpointUri)
    {
        ArgumentNullException.ThrowIfNull(endpointUri);
        var builder = new UriBuilder(endpointUri);
        var path = builder.Path.TrimEnd('/');
        if (!path.EndsWith(MeshApiPrefix, StringComparison.OrdinalIgnoreCase))
        {
            builder.Path = string.IsNullOrEmpty(path) ? MeshApiPrefix : path + MeshApiPrefix;
        }

        return builder.Uri;
    }

    public static byte[] PadTo4KiBBlockBoundary(ReadOnlySpan<byte> rawPlaintext)
    {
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

    public async Task<ContinuousBackupTickResult> ReplicateToCloudMeshAsync(
        BrainId brainId,
        string snapshotFilePath,
        ReadOnlyMemory<byte> ownerMasterKey,
        ECDsa ownerSigningKey,
        MeshPeerTarget cloudPeer,
        Func<long, Task>? onSequenceReplicated = null,
        bool allowOnMeteredCellular = false,
        long revocationEpoch = 0,
        CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(snapshotFilePath);
        ArgumentNullException.ThrowIfNull(cloudPeer);
        if (!File.Exists(snapshotFilePath))
        {
            return new ContinuousBackupTickResult(0, Interlocked.Read(ref _lastSequence), 0, 0, 0, false);
        }

        var normalizedEndpoint = NormalizeMeshEndpointUri(new Uri(cloudPeer.EndpointUri, UriKind.Absolute));
        var normalizedPeer = cloudPeer with { EndpointUri = normalizedEndpoint.ToString() };
        var snapshotBytes = await ReadSnapshotFileAsync(snapshotFilePath, ct).ConfigureAwait(false);
        return await RunIncrementalCheckpointAsync(
            brainId, snapshotBytes, ownerMasterKey, ownerSigningKey, [normalizedPeer],
            onSequenceReplicated, allowOnMeteredCellular, revocationEpoch, ct).ConfigureAwait(false);
    }

    public async Task<ContinuousBackupTickResult> RunIncrementalCheckpointAsync(
        BrainId brainId, ReadOnlyMemory<byte> rawCheckpointBytes, ReadOnlyMemory<byte> ownerMasterKey,
        ECDsa ownerSigningKey, IReadOnlyList<MeshPeerTarget> peers, Func<long, Task>? onSequenceReplicated = null,
        bool allowOnMeteredCellular = false, long revocationEpoch = 0, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(ownerSigningKey);
        ArgumentNullException.ThrowIfNull(peers);
        if ((isVoiceCallActive?.Invoke() ?? false) || (!allowOnMeteredCellular && (isMeteredCellularNetwork?.Invoke() ?? false)))
        {
            return new ContinuousBackupTickResult(0, Interlocked.Read(ref _lastSequence), 0, 0, 0, true);
        }

        var eligible = peers.Where(static p => p.AllowedScopes is not null && p.AllowedScopes.Contains(MeshScopes.ShardReadWrite, StringComparer.Ordinal)).ToArray();
        if (eligible.Length == 0) { return new ContinuousBackupTickResult(0, Interlocked.Read(ref _lastSequence), 0, 0, 0, false); }

        var padded = PadTo4KiBBlockBoundary(rawCheckpointBytes.Span);
        try { return await ReplicatePaddedToPeersAsync(brainId, padded, ownerMasterKey, ownerSigningKey, eligible, onSequenceReplicated, revocationEpoch, ct).ConfigureAwait(false); }
        finally { CryptographicOperations.ZeroMemory(padded); }
    }

    private async Task<ContinuousBackupTickResult> ReplicatePaddedToPeersAsync(
        BrainId brainId, byte[] padded, ReadOnlyMemory<byte> ownerMasterKey, ECDsa ownerSigningKey,
        MeshPeerTarget[] eligiblePeers, Func<long, Task>? onSequenceReplicated, long revocationEpoch, CancellationToken ct)
    {
        var nextSeq = Interlocked.Increment(ref _lastSequence);
        var now = _clock.GetUtcNow();
        var totalShards = 0;
        var uploadedDelta = 0;
        var replicatedPeers = 0;
        foreach (var peer in eligiblePeers)
        {
            if (!Uri.TryCreate(peer.EndpointUri, UriKind.Absolute, out var peerUri)) { continue; }
            var receipt = await ReplicateSinglePeerAsync(brainId, nextSeq, padded, ownerMasterKey, ownerSigningKey, peer, peerUri, now, revocationEpoch, ct).ConfigureAwait(false);
            totalShards = receipt.TotalShardCount;
            uploadedDelta += receipt.UploadedShardCount;
            replicatedPeers++;
        }

        if (replicatedPeers > 0 && onSequenceReplicated is not null) { await onSequenceReplicated(nextSeq).ConfigureAwait(false); }
        return new ContinuousBackupTickResult(replicatedPeers, nextSeq, totalShards, uploadedDelta, padded.Length, false);
    }

    private Task<MeshReplicationReceipt> ReplicateSinglePeerAsync(
        BrainId brainId, long nextSeq, byte[] padded, ReadOnlyMemory<byte> ownerMasterKey, ECDsa ownerSigningKey,
        MeshPeerTarget peer, Uri peerUri, DateTimeOffset now, long revocationEpoch, CancellationToken ct)
    {
        var grant = CapabilityGrantVerifier.MintGrant(
            $"backup-{brainId.Value}-{nextSeq}", brainId, ownerSigningKey, peer.PeerId,
            Convert.FromBase64String(peer.PeerSigningSpkiBase64), [MeshScopes.ShardReadWrite, MeshScopes.ShardRead],
            peer.MaxStorageBytes, Math.Max(60, peer.MaxRequestsPerMinute), now.AddMinutes(-1), now.AddMinutes(15), Math.Max(0, revocationEpoch));
        return _replicator.ReplicateAsync(brainId, nextSeq, padded, ownerMasterKey, ownerSigningKey, peer.PeerId, peerUri, grant, ct);
    }

    private static async Task<byte[]> ReadSnapshotFileAsync(string path, CancellationToken ct)
    {
        await using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 8192, useAsync: true);
        using var ms = new MemoryStream();
        await fs.CopyToAsync(ms, ct).ConfigureAwait(false);
        return ms.ToArray();
    }
}
