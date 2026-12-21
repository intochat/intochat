using DigitalBrain.Graph;

namespace IntoChat.OS.Modules.Apps;

[GenerateSerializer, Alias("apps.marketplace-state")]
internal sealed record MarketplaceState
{
    [Id(0)] public MarketplaceListing[] Listings { get; init; } = [];
    [Id(1)] public ExperienceIndexEntry[]? Experiences { get; init; }
    [Id(2)] public PublicProfileMetadata[]? PublicProfiles { get; init; }
    [Id(3)] public SkillIndexEntry[]? Skills { get; init; }
    [Id(4)] public KnowledgePackManifest[]? KnowledgePacks { get; init; }
}
