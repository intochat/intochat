using System.ComponentModel;
using IntoChat.Contracts;

namespace IntoChat.Mesh;

[GenerateSerializer]
public sealed record MeshPeerTarget(
    [property: Id(0)] string PeerId,
    [property: Id(1)] string EndpointUri,
    [property: Id(2)] string PeerSigningSpkiBase64,
    [property: Id(3)] string[] AllowedScopes,
    [property: Id(4)] long MaxStorageBytes,
    [property: Id(5)] int MaxRequestsPerMinute,
    [property: Id(6)] string? WireGuardPublicKeyBase64 = null,
    [property: Id(7)] string? WireGuardEndpointHint = null);

[GenerateSerializer]
public sealed record MeshStatusSnapshot(
    [property: Id(0)] long RevocationEpoch,
    [property: Id(1)] MeshPeerTarget[] Peers,
    [property: Id(2)] long LastReplicatedSequence = 0);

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
