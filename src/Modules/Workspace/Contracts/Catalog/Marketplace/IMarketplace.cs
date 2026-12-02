using DigitalBrain.Access;

namespace IntoChat.OS.Modules.Apps;

// The platform-wide list of published apps and experiences. Everyone signed in reads it; only the app neuron
// that owns a listing writes it. The apps themselves stay in their publishers' brains.
// A plain neuron (06-08): a cluster-scoped singleton in the system brain (R4-19, clean break).
[Shareable, DigitalBrain.Contracts.NeuronAlias("apps.marketplace"), DigitalBrain.Contracts.DefaultNeuronType("apps.marketplace")]
[Internal]
public interface IMarketplace
{
    const string Key = "system/main";

    [Public, DigitalBrain.Contracts.ReadOnlyCall, DigitalBrain.Contracts.Interleaves] Task<MarketplaceListing[]> List();
    [Public, DigitalBrain.Contracts.ReadOnlyCall, DigitalBrain.Contracts.Interleaves] Task<MarketplaceListing?> Read(string publisher, string name);
    Task Upsert(MarketplaceListing listing);
    Task Remove(string publisher, string name);

    [Public, DigitalBrain.Contracts.ReadOnlyCall, DigitalBrain.Contracts.Interleaves] Task<ExperienceManifest[]> ListExperiences();
    [Public, DigitalBrain.Contracts.ReadOnlyCall, DigitalBrain.Contracts.Interleaves] Task<ExperienceBundle?> ReadExperience(string experienceId);
    [Shared] Task UpsertExperience(ExperienceBundle bundle);
    [Shared] Task RemoveExperience(string experienceId);

    [Public, DigitalBrain.Contracts.ReadOnlyCall, DigitalBrain.Contracts.Interleaves] Task<PublicProfileMetadata?> ReadPublicProfile(string handle);
    [Shared] Task UpsertPublicProfile(PublicProfileMetadata profile);
}
