using System.ComponentModel;
using DigitalBrain;
using IntoChat;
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
    long LastReplicatedSequence);

public sealed record MeshReplicationReceipt(
    string PeerId,
    long Sequence,
    int TotalShardCount,
    int UploadedShardCount,
    long TotalCiphertextBytes,
    DateTimeOffset ReplicatedAtUtc);

[GenerateSerializer, Alias("mesh.shared-skill-card")]
public sealed record MeshSharedSkillCard(
    [property: Id(0)] string SkillId,
    [property: Id(1)] string Publisher,
    [property: Id(2)] string Title,
    [property: Id(3)] string Summary,
    [property: Id(4)] string Version,
    [property: Id(5)] string Icon,
    [property: Id(6)] int CompiledHeadCount,
    [property: Id(7)] int ZettelCount,
    [property: Id(8)] int RuleCount,
    [property: Id(9)] double HeldOutPassAt1,
    [property: Id(10)] double ExpectedCalibrationError,
    [property: Id(11)] long BundleSizeBytes,
    [property: Id(12)] string[] RequiredEntityContracts,
    [property: Id(13)] string Sha256,
    [property: Id(14)] string BundleCasHash,
    [property: Id(15)] string? BundleJsonBase64 = null,
    [property: Id(16)] string? SourcePeerId = null,
    [property: Id(17)] DateTimeOffset? SharedAtUtc = null)
{
    public MeshSharedSkillCard()
        : this("", "", "", "", "1.0.0", "sparkles", 0, 0, 0, 0d, 0d, 0L, [], "", "", null, null, null) { }
}

[GenerateSerializer, Alias("mesh.shared-skill-receipt")]
public sealed record MeshSharedSkillReceipt(
    [property: Id(0)] string PeerId,
    [property: Id(1)] string SkillId,
    [property: Id(2)] string Sha256,
    [property: Id(3)] bool DeliveredDirect,
    [property: Id(4)] long Sequence,
    [property: Id(5)] DateTimeOffset SharedAtUtc,
    [property: Id(6)] string? Note = null)
{
    public MeshSharedSkillReceipt()
        : this("", "", "", false, 0L, DateTimeOffset.UnixEpoch, null) { }
}

[Signal("mesh.peer-registered")]
public sealed record MeshPeerRegistered(string PeerId) : Signal;

[Signal("mesh.replicated")]
public sealed record MeshBrainReplicated(string PeerId, long Sequence, int ShardCount, long CiphertextBytes) : Signal;

[Signal("mesh.peer-revoked")]
public sealed record MeshPeerRevoked(string PeerId, long NewRevocationEpoch) : Signal;

[Signal("mesh.skill-shared")]
public sealed record MeshSkillShared(string PeerId, string SkillId, string Sha256) : Signal;

[NeuronAlias("mesh"), DefaultNeuronType(ModuleId), DefaultNeuronKey(DefaultKey)]
[Description("Zero-trust peer-to-peer Mesh backup targets, capability revocation epochs, replication status, and skill sharing.")]
public interface IMesh
{
    const string ModuleId = "mesh";
    const string DefaultKey = "mesh";

    [Orleans.Concurrency.ReadOnly, Orleans.Concurrency.AlwaysInterleave]
    Task<MeshStatusSnapshot> Status();

    Task<MeshStatusSnapshot> RegisterPeer(MeshPeerTarget peer);

    Task<MeshStatusSnapshot> RevokePeer(string peerId);

    Task<long> BumpRevocationEpoch();

    Task RecordReplication(long sequence);

    [Orleans.Concurrency.ReadOnly, Orleans.Concurrency.AlwaysInterleave]
    Task<MeshSharedSkillCard[]> ListSharedSkills() => Task.FromResult<MeshSharedSkillCard[]>([]);

    Task<MeshSharedSkillReceipt> ShareSkillToPeer(string peerId, MeshSharedSkillCard card)
        => Task.FromResult(new MeshSharedSkillReceipt(peerId, card.SkillId, card.Sha256, false, 0L, DateTimeOffset.UtcNow));

    Task<MeshSharedSkillReceipt> ReceiveSharedSkill(MeshSharedSkillCard card)
        => Task.FromResult(new MeshSharedSkillReceipt(card.SourcePeerId ?? string.Empty, card.SkillId, card.Sha256, false, 0L, DateTimeOffset.UtcNow));
}
