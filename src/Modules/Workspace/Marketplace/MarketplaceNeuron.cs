using DigitalBrain.Access;
using DigitalBrain.Graph;
using DigitalBrain.State;
using IntoChat.OS.Host.Configuration;
using IntoChat.OS.Modules.Apps.Installations;
using Orleans;
using Orleans.Runtime;

namespace IntoChat.OS.Modules.Apps;

[GrainType("apps.marketplace")]
internal sealed class MarketplaceNeuron(
    [PersistentState("marketplace", IntoChatOSNames.PlatformGrainStorage)] IPersistentState<MarketplaceState> store,
    FeatureCatalog? catalog = null,
    ICallerAmbient? callerAmbient = null,
    TimeProvider? time = null,
    IBrainCasStore? cas = null,
    IEnumerable<ShippedSkillRegistration>? shippedSkills = null)
    : Grain, IMarketplace, ICapabilityCatalog
{
    private readonly MarketplaceCore _core = new(store, catalog, callerAmbient, time, cas, shippedSkills);

    public override async Task OnActivateAsync(CancellationToken cancellationToken)
    {
        await base.OnActivateAsync(cancellationToken).ConfigureAwait(true);
        await _core.OnActivateAsync().ConfigureAwait(true);
    }

    public Task<MarketplaceListing[]> List() => _core.List();
    public Task<MarketplaceListing?> Read(string publisher, string name) => _core.Read(publisher, name);
    public Task Upsert(MarketplaceListing listing) => _core.Upsert(listing);
    public Task Remove(string publisher, string name) => _core.Remove(publisher, name);
    public Task<ExperienceManifest[]> ListExperiences() => _core.ListExperiences();
    public Task<ExperienceBundle?> ReadExperience(string experienceId) => _core.ReadExperience(experienceId);
    public Task UpsertExperience(ExperienceBundle bundle) => _core.UpsertExperience(bundle);
    public Task RemoveExperience(string experienceId) => _core.RemoveExperience(experienceId);
    public Task<SkillManifest[]> ListSkills() => _core.ListSkills();
    public Task<SkillBundle?> ReadSkill(string skillId) => _core.ReadSkill(skillId);
    public Task UpsertSkill(SkillBundle bundle) => _core.UpsertSkill(bundle);
    public Task<KnowledgePackManifest[]> ListKnowledgePacks() => MarketplaceGrain.ListKnowledgePacksCore(store);
    public Task<KnowledgePackManifest?> ReadKnowledgePack(string packCid) => MarketplaceGrain.ReadKnowledgePackCore(store, packCid);
    public Task UpsertKnowledgePack(KnowledgePackManifest manifest) => MarketplaceGrain.UpsertKnowledgePackCoreAsync(store, callerAmbient, manifest);
    public Task<CapabilityArtifact?> Resolve(string publisher, string slug, string? version, string? digest, CancellationToken ct = default)
        => _core.Resolve(publisher, slug, version, digest, ct);
    public Task<bool> IsPublished(string publisher, string slug, CancellationToken ct = default)
        => _core.IsPublished(publisher, slug, ct);
    public Task<CapabilityArtifact> Publish(CapabilityArtifact artifact, CancellationToken ct = default)
        => _core.Publish(artifact, ct);
    public Task<PublicProfileMetadata?> ReadPublicProfile(string handle) => _core.ReadPublicProfile(handle);
    public Task<PublicProfileMetadata[]> SearchPublicProfiles(string prefix, int take = 10) => _core.SearchPublicProfiles(prefix, take);
    public Task UpsertPublicProfile(PublicProfileMetadata profile) => _core.UpsertPublicProfile(profile);
}
