using IntoChat.Access;
using IntoChat.Contracts;
using IntoChat.Sdk.AI.Knowledge;
using IntoChat.Sdk.Identity;
using IntoChat.Sdk.Identity.Access;
using IntoChat.Sdk.Identity.Friends;
using IntoChat.Sdk.Sandbox.Marketplace;
using IntoChat.Sdk.UI.Screens;
using Orleans.Concurrency;
using Orleans.Metadata;

namespace IntoChat.Software.Marketplace.Contracts.Marketplace;

[NeuronAlias("app.marketplace"), DefaultNeuronType("app.marketplace")]
public interface IMarketplaceScreen : IScreen;

[Alias("apps.marketplace")]
[DefaultGrainType("apps.marketplace")]
[Shareable, Public]
public interface IMarketplace : IGrainWithStringKey
{
    const string Key = "main";

    [ReadOnly, AlwaysInterleave] Task<MarketplaceListing[]> List();
    [ReadOnly, AlwaysInterleave] Task<MarketplaceListing?> Read(string publisher, string name);
    Task Upsert(MarketplaceListing listing);
    Task Remove(string publisher, string name);

    [ReadOnly, AlwaysInterleave]
    Task<SoftwareSkillManifest[]> ListSkills() => Task.FromResult<SoftwareSkillManifest[]>([]);

    [ReadOnly, AlwaysInterleave]
    Task<SoftwareSkillPackage?> ReadSkill(string skillId) => Task.FromResult<SoftwareSkillPackage?>(null);

    Task UpsertSkill(SoftwareSkillPackage bundle) => Task.CompletedTask;

    Task RemoveSkill(string skillId) => Task.CompletedTask;

    [ReadOnly, AlwaysInterleave]
    Task<KnowledgePackManifest[]> ListKnowledgePacks() => Task.FromResult<KnowledgePackManifest[]>([]);

    [ReadOnly, AlwaysInterleave]
    Task<KnowledgePackManifest?> ReadKnowledgePack(string packCid) => Task.FromResult<KnowledgePackManifest?>(null);

    Task UpsertKnowledgePack(KnowledgePackManifest manifest) => Task.CompletedTask;

    [ReadOnly, AlwaysInterleave]
    Task<MarketplaceSourceDescriptor[]> ListSources() => Task.FromResult<MarketplaceSourceDescriptor[]>([]);

    Task UpsertSource(MarketplaceSourceDescriptor source) => Task.CompletedTask;

    [ReadOnly, AlwaysInterleave] Task<PublicProfileMetadata?> ReadPublicProfile(string handle);

    [ReadOnly, AlwaysInterleave] Task<PublicProfileMetadata[]> SearchPublicProfiles(string prefix, int take = 10);

    Task UpsertPublicProfile(PublicProfileMetadata profile);
}
