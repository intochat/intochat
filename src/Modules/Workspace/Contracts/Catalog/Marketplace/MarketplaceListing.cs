using DigitalBrain;
using DigitalBrain.Capabilities.Mesh;
using Orleans;

namespace IntoChat.OS.Modules.Apps
{
    [GenerateSerializer, Alias("apps.marketplace-listing")]
    public sealed record MarketplaceListing(
        [property: Id(0)] string Publisher,
        [property: Id(1)] AppSource Source,
        [property: Id(2)] string Name,
        [property: Id(3)] string Title,
        [property: Id(4)] string Description,
        [property: Id(5)] string Version,
        [property: Id(6)] string? Icon,
        [property: Id(7)] AppRequirements? Requires = null,
        [property: Id(8)] AppPackage? Package = null);
}

namespace DigitalBrain.Graph
{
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
}
