using DigitalBrain.Access;
using DigitalBrain.Graph;
using DigitalBrain.State;
using IntoChat.OS.Modules.Apps.Installations;
using Orleans.Runtime;

namespace IntoChat.OS.Modules.Apps;

internal sealed class MarketplaceGrain(
    IPersistentState<MarketplaceState> store,
    FeatureCatalog? catalog = null,
    ICallerAmbient? callerAmbient = null,
    TimeProvider? time = null,
    IBrainCasStore? cas = null,
    IEnumerable<ShippedSkillRegistration>? shippedSkills = null)
    : IMarketplace, ICapabilityCatalog
{
    private readonly MarketplaceCore _core = new(store, catalog, callerAmbient, time, cas, shippedSkills);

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

    public Task<KnowledgePackManifest[]> ListKnowledgePacks() => ListKnowledgePacksCore(store);

    public Task<KnowledgePackManifest?> ReadKnowledgePack(string packCid) => ReadKnowledgePackCore(store, packCid);

    public Task UpsertKnowledgePack(KnowledgePackManifest manifest) => UpsertKnowledgePackCoreAsync(store, callerAmbient, manifest);

    internal static Task<KnowledgePackManifest[]> ListKnowledgePacksCore(IPersistentState<MarketplaceState> store)
        => Task.FromResult((store.State.KnowledgePacks ?? []).OrderBy(static p => p.Name, StringComparer.OrdinalIgnoreCase).ToArray());

    internal static Task<KnowledgePackManifest?> ReadKnowledgePackCore(IPersistentState<MarketplaceState> store, string packCid)
    {
        if (string.IsNullOrWhiteSpace(packCid)) { return Task.FromResult<KnowledgePackManifest?>(null); }
        var normalized = packCid.Trim();
        return Task.FromResult((store.State.KnowledgePacks ?? [])
            .FirstOrDefault(p => string.Equals(p.PackCid.Value, normalized, StringComparison.OrdinalIgnoreCase)));
    }

    internal static async Task UpsertKnowledgePackCoreAsync(
        IPersistentState<MarketplaceState> store,
        ICallerAmbient? callerAmbient,
        KnowledgePackManifest manifest)
    {
        ArgumentNullException.ThrowIfNull(manifest);
        ArgumentException.ThrowIfNullOrWhiteSpace(manifest.PackCid.Value);
        ArgumentException.ThrowIfNullOrWhiteSpace(manifest.Name);
        _ = MarketplaceAuthHelpers.EnsureAuthenticatedCaller(callerAmbient, "publish knowledge packs");
        var next = (store.State.KnowledgePacks ?? [])
            .Where(p => !string.Equals(p.PackCid.Value, manifest.PackCid.Value, StringComparison.OrdinalIgnoreCase))
            .Append(manifest)
            .OrderBy(static p => p.Name, StringComparer.OrdinalIgnoreCase)
            .ToArray();
        store.State = store.State with { KnowledgePacks = next };
        await store.WriteStateAsync().ConfigureAwait(true);
    }

    public Task<CapabilityArtifact?> Resolve(string publisher, string slug, string? version, string? digest, CancellationToken ct = default)
        => _core.Resolve(publisher, slug, version, digest, ct);
    public Task<bool> IsPublished(string publisher, string slug, CancellationToken ct = default)
        => _core.IsPublished(publisher, slug, ct);
    public Task<CapabilityArtifact> Publish(CapabilityArtifact artifact, CancellationToken ct = default)
        => _core.Publish(artifact, ct);
    public Task<PublicProfileMetadata?> ReadPublicProfile(string handle) => _core.ReadPublicProfile(handle);
    public Task<PublicProfileMetadata[]> SearchPublicProfiles(string prefix, int take = 10) => _core.SearchPublicProfiles(prefix, take);
    public Task UpsertPublicProfile(PublicProfileMetadata profile) => _core.UpsertPublicProfile(profile);

    internal static string? OwnerKey(MarketplaceListing listing) => CatalogEntry.ResolveOwnerKey(listing);
}
