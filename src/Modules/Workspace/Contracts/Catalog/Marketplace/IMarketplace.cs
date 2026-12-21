using DigitalBrain.Access;
using DigitalBrain.Graph;
using Orleans;
using Orleans.Concurrency;
using Orleans.Metadata;

namespace IntoChat.OS.Modules.Apps;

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

    [ReadOnly, AlwaysInterleave] Task<ExperienceManifest[]> ListExperiences();
    [ReadOnly, AlwaysInterleave] Task<ExperienceBundle?> ReadExperience(string experienceId);
    Task UpsertExperience(ExperienceBundle bundle);
    Task RemoveExperience(string experienceId);

    [ReadOnly, AlwaysInterleave]
    Task<SkillManifest[]> ListSkills() => Task.FromResult<SkillManifest[]>([]);

    [ReadOnly, AlwaysInterleave]
    Task<SkillBundle?> ReadSkill(string skillId) => Task.FromResult<SkillBundle?>(null);

    Task UpsertSkill(SkillBundle bundle) => Task.CompletedTask;

    [ReadOnly, AlwaysInterleave]
    Task<KnowledgePackManifest[]> ListKnowledgePacks() => Task.FromResult<KnowledgePackManifest[]>([]);

    [ReadOnly, AlwaysInterleave]
    Task<KnowledgePackManifest?> ReadKnowledgePack(string packCid) => Task.FromResult<KnowledgePackManifest?>(null);

    Task UpsertKnowledgePack(KnowledgePackManifest manifest) => Task.CompletedTask;

    [ReadOnly, AlwaysInterleave] Task<PublicProfileMetadata?> ReadPublicProfile(string handle);

    [ReadOnly, AlwaysInterleave] Task<PublicProfileMetadata[]> SearchPublicProfiles(string prefix, int take = 10);

    Task UpsertPublicProfile(PublicProfileMetadata profile);
}
