using System.ComponentModel;
using DigitalBrain;
using DigitalBrain.Contracts;

namespace IntoChat.Mesh;

public sealed record MeshPeerTarget(
    string PeerId,
    string EndpointUri,
    string PeerSigningSpkiBase64,
    string[] AllowedScopes,
    long MaxStorageBytes,
    int MaxRequestsPerMinute,
    string? WireGuardPublicKeyBase64 = null,
    string? WireGuardEndpointHint = null);

public sealed record MeshStatusSnapshot(
    long RevocationEpoch,
    MeshPeerTarget[] Peers,
    long LastReplicatedSequence);

public sealed record MeshReplicationReceipt(
    string PeerId,
    long Sequence,
    int TotalShardCount,
    int UploadedShardCount,
    long TotalCiphertextBytes,
    DateTimeOffset ReplicatedAtUtc);

[Signal("mesh.peer-registered")]
public sealed record MeshPeerRegistered(string PeerId) : Signal;

[Signal("mesh.replicated")]
public sealed record MeshBrainReplicated(string PeerId, long Sequence, int ShardCount, long CiphertextBytes) : Signal;

[Signal("mesh.peer-revoked")]
public sealed record MeshPeerRevoked(string PeerId, long NewRevocationEpoch) : Signal;

[NeuronAlias("mesh"), DefaultNeuronType(ModuleId), DefaultNeuronKey(DefaultKey)]
[Description("Zero-trust peer-to-peer Mesh backup targets, capability revocation epochs, and replication status.")]
public interface IMesh
{
    const string ModuleId = "mesh";
    const string DefaultKey = "mesh";

    [ReadOnlyCall, Interleaves]
    Task<MeshStatusSnapshot> Status();

    Task<MeshStatusSnapshot> RegisterPeer(MeshPeerTarget peer);

    Task<MeshStatusSnapshot> RevokePeer(string peerId);

    Task<long> BumpRevocationEpoch();

    Task RecordReplication(long sequence);
}
