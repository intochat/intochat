using DigitalBrain.Capabilities.Mesh;

namespace DigitalBrain.Graph;

public sealed record KnowledgePackManifest(
    ShardCid PackCid,
    BrainId PublisherBrainId,
    string Name,
    string SchemaVersion,
    ShardCid CsrBinaryDigest,
    long NodeCount,
    long EdgeCount,
    DateTimeOffset PublishedAtUtc,
    byte[] PublisherSignature);
