using System.ComponentModel;
using IntoChat.Contracts;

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
    long LastReplicatedSequence = 0);

[Signal("mesh.peer-registered")]
public sealed record MeshPeerRegistered(string PeerId) : Signal;

[Signal("mesh.peer-revoked")]
public sealed record MeshPeerRevoked(string PeerId, long NewRevocationEpoch) : Signal;

[NeuronAlias("mesh"), DefaultNeuronType(ModuleId), DefaultNeuronKey(DefaultKey)]
[Description("Zero-trust peer-to-peer Mesh device pairing, trust pinning, and capability revocation epochs.")]
public interface IMesh : Orleans.IGrainWithStringKey
{
    const string ModuleId = "mesh";
    const string DefaultKey = "mesh";

    [Orleans.Concurrency.ReadOnly, Orleans.Concurrency.AlwaysInterleave]
    Task<MeshStatusSnapshot> Status();

    Task<MeshStatusSnapshot> RegisterPeer(MeshPeerTarget peer);

    Task<MeshStatusSnapshot> RevokePeer(string peerId);

    Task<long> BumpRevocationEpoch();
}
