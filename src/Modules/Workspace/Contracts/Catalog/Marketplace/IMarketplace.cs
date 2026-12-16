using DigitalBrain.Access;
using Orleans;
using Orleans.Concurrency;

namespace IntoChat.OS.Modules.Apps;

// The platform-wide list of published apps and experiences. Everyone signed in reads it; only the app neuron
// that owns a listing writes it. The apps themselves stay in their publishers' brains.
// A cluster-wide native Orleans grain (single key: "main").
[Alias("apps.marketplace")]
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

    [ReadOnly, AlwaysInterleave] Task<PublicProfileMetadata?> ReadPublicProfile(string handle);

    /// <summary>Public profiles whose handle starts with <paramref name="prefix"/>, for finding people by name.</summary>
    [ReadOnly, AlwaysInterleave] Task<PublicProfileMetadata[]> SearchPublicProfiles(string prefix, int take = 10);

    Task UpsertPublicProfile(PublicProfileMetadata profile);
}
