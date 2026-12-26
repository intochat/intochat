using IntoChat.Capabilities.Mesh;

namespace IntoChat.Graph;

[GenerateSerializer, Alias("apps.knowledge-pack-manifest")]
public sealed record KnowledgePackManifest(
    [property: Id(0)] ShardCid PackCid,
    [property: Id(1)] BrainId PublisherBrainId,
    [property: Id(2)] string Name,
    [property: Id(3)] string SchemaVersion,
    [property: Id(4)] ShardCid CsrBinaryDigest,
    [property: Id(5)] long NodeCount,
    [property: Id(6)] long EdgeCount,
    [property: Id(7)] DateTimeOffset PublishedAtUtc,
    [property: Id(8)] byte[] PublisherSignature);
