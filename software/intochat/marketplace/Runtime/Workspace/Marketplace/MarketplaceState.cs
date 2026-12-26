using IntoChat.Sdk.Sandbox.Marketplace;
using IntoChat.Sdk.AI.Knowledge;

namespace IntoChat.Software.Marketplace.Runtime.Workspace.Marketplace;

[GenerateSerializer, Alias("apps.marketplace-state")]
internal sealed record MarketplaceState
{
    [Id(0)] public MarketplaceListing[] Listings { get; init; } = [];
    [Id(2)] public PublicProfileMetadata[]? PublicProfiles { get; init; }
    [Id(3)] public SkillIndexEntry[]? Skills { get; init; }
    [Id(4)] public KnowledgePackManifest[]? KnowledgePacks { get; init; }
    [Id(5)] public MarketplaceSourceDescriptor[]? Sources { get; init; }
}
