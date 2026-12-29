using IntoChat.Sdk.AI.Knowledge;
using IntoChat.Sdk.Sandbox.Apps;
using IntoChat.Sdk.Sandbox.Marketplace;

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

internal static class AppSources
{
    public static string? Scope(this AppSource source)
        => source is AppSource.Brain brain ? new BrainId(brain.BrainId).Value : null;
}
