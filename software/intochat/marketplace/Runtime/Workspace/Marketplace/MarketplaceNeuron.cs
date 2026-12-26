using IntoChat.Software.Marketplace.Contracts.Marketplace;
using IntoChat.Software.Marketplace.Runtime.Workspace.Features;
using IntoChat.Sdk.Sandbox.Marketplace;
using IntoChat.Access;
using IntoChat.Sdk.Identity;
using IntoChat.Sdk.Identity.Access;
using IntoChat.Sdk.Identity.Friends;
using IntoChat.Sdk.AI.Knowledge;
using IntoChat.Host.Configuration;

namespace IntoChat.Software.Marketplace.Runtime.Workspace.Marketplace;

[GrainType("apps.marketplace")]
internal sealed class MarketplaceCatalog(
    [PersistentState("marketplace", IntoChatOSNames.PlatformGrainStorage)] IPersistentState<MarketplaceState> store,
    FeatureCatalog? catalog = null,
    ICallerAmbient? callerAmbient = null,
    TimeProvider? time = null,
    IEnumerable<BuiltInSkillRegistration>? shippedSkills = null)
    : Neuron, IMarketplace
{
    private readonly MarketplaceCore _core = new(store, catalog, callerAmbient, time, shippedSkills);

    public override async Task OnActivateAsync(CancellationToken cancellationToken)
    {
        await base.OnActivateAsync(cancellationToken);
        await _core.OnActivateAsync();
    }

    public Task<MarketplaceListing[]> List() => _core.List();
    public Task<MarketplaceListing?> Read(string publisher, string name) => _core.Read(publisher, name);
    public Task Upsert(MarketplaceListing listing) => _core.Upsert(listing);
    public Task Remove(string publisher, string name) => _core.Remove(publisher, name);
    public Task<SoftwareSkillManifest[]> ListSkills() => _core.ListSkills();
    public Task<SoftwareSkillPackage?> ReadSkill(string skillId) => _core.ReadSkill(skillId);
    public Task UpsertSkill(SoftwareSkillPackage bundle) => _core.UpsertSkill(bundle);
    public Task RemoveSkill(string skillId) => _core.RemoveSkill(skillId);
    public Task<KnowledgePackManifest[]> ListKnowledgePacks() => ListKnowledgePacksCore(store);
    public Task<KnowledgePackManifest?> ReadKnowledgePack(string packCid) => ReadKnowledgePackCore(store, packCid);
    public Task UpsertKnowledgePack(KnowledgePackManifest manifest) => UpsertKnowledgePackCoreAsync(store, callerAmbient, manifest);
    public Task<PublicProfileMetadata?> ReadPublicProfile(string handle) => _core.ReadPublicProfile(handle);
    public Task<PublicProfileMetadata[]> SearchPublicProfiles(string prefix, int take = 10) => _core.SearchPublicProfiles(prefix, take);
    public Task UpsertPublicProfile(PublicProfileMetadata profile) => _core.UpsertPublicProfile(profile);

    internal static string? OwnerKey(MarketplaceListing listing)
        => listing.Publisher;

    internal static Task<KnowledgePackManifest[]> ListKnowledgePacksCore(IPersistentState<MarketplaceState> store)
        => Task.FromResult((store.State.KnowledgePacks ?? []).OrderBy(static p => p.Name, StringComparer.OrdinalIgnoreCase).ToArray());

    internal static Task<KnowledgePackManifest?> ReadKnowledgePackCore(IPersistentState<MarketplaceState> store, string packCid)
        => Task.FromResult((store.State.KnowledgePacks ?? []).FirstOrDefault(p => string.Equals(p.PackCid.Value, packCid, StringComparison.OrdinalIgnoreCase)));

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
        await store.WriteStateAsync();
    }
}
