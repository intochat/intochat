using System.ComponentModel;
using IntoChat.Contracts;
using IntoChat.Sdk.Connectors.Connections;
using IntoChat.Sdk.Tools;
using Orleans;
using Orleans.Concurrency;
using ReadOnlyAttribute = Orleans.Concurrency.ReadOnlyAttribute;

namespace IntoChat.Sdk.Cloud.Mesh;

[GenerateSerializer]
public sealed record MeshPeerTarget(
    [property: Id(0)] string PeerId,
    [property: Id(1)] string EndpointUri,
    [property: Id(2)] string PeerSigningSpkiBase64,
    [property: Id(3)] string[] AllowedScopes,
    [property: Id(4)] long MaxStorageBytes,
    [property: Id(5)] int MaxRequestsPerMinute,
    [property: Id(6)] string? WireGuardPublicKeyBase64 = null,
    [property: Id(7)] string? WireGuardEndpointHint = null)
{
    [Id(8)] public string? IrohNodeId { get; init; }
    [Id(9)] public string? RelayUrl { get; init; }
}

[GenerateSerializer]
public sealed record MeshStatusSnapshot(
    [property: Id(0)] long RevocationEpoch,
    [property: Id(1)] MeshPeerTarget[] Peers,
    [property: Id(2)] long LastReplicatedSequence = 0);

[GenerateSerializer]
public sealed record DeltaEnvelope(
    [property: Id(0)] long Sequence,
    [property: Id(1)] long RevocationEpoch,
    [property: Id(2)] string StreamKey,
    [property: Id(3)] byte[] SealedPayload,
    [property: Id(4)] DateTimeOffset CreatedAtUtc,
    [property: Id(5)] string[]? LazyCasCids = null);

[GenerateSerializer]
public sealed record MeshReplicationReport(
    [property: Id(0)] int AppliedCount,
    [property: Id(1)] int DuplicateCount,
    [property: Id(2)] int RejectedStaleEpochCount,
    [property: Id(3)] long LastReplicatedSequence,
    [property: Id(4)] string[] PendingLazyCasCids);

[GenerateSerializer, Alias("mesh.peer-registered")]
[Signal("mesh.peer-registered")]
public sealed record MeshPeerRegistered([property: Id(0)] string PeerId) : Signal;

[GenerateSerializer, Alias("mesh.peer-revoked")]
[Signal("mesh.peer-revoked")]
public sealed record MeshPeerRevoked(
    [property: Id(0)] string PeerId,
    [property: Id(1)] long NewRevocationEpoch) : Signal;

[NeuronAlias("mesh"), DefaultNeuronType(ModuleId), DefaultNeuronKey(DefaultKey)]
[Description("Zero-trust peer-to-peer Mesh device pairing, trust pinning, and capability revocation epochs.")]
public interface IMesh : IGrainWithStringKey
{
    const string ModuleId = "mesh";
    const string DefaultKey = "mesh";

    [ReadOnly, AlwaysInterleave]
    Task<MeshStatusSnapshot> Status();

    Task<MeshStatusSnapshot> RegisterPeer(MeshPeerTarget peer);

    Task<MeshStatusSnapshot> RevokePeer(string peerId);

    Task<long> BumpRevocationEpoch();

    Task<MeshStatusSnapshot> AppendDelta(DeltaEnvelope envelope);

    [ReadOnly, AlwaysInterleave]
    Task<DeltaEnvelope[]> PullDeltas(long afterSequence, int maxCount = 256);

    Task<MeshReplicationReport> ReplicateDeltas(DeltaEnvelope[] envelopes);
}
