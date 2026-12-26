using IntoChat.Software.Marketplace.Runtime.Workspace.Apps;
using IntoChat.Software.Marketplace.Contracts.Marketplace;
using IntoChat.Software.Marketplace.Runtime.Workspace.Features;
using IntoChat.Sdk.Sandbox.Marketplace;
using IntoChat.Access;
using IntoChat.Sdk.Identity;
using IntoChat.Sdk.Identity.Access;
using IntoChat.Sdk.Identity.Friends;
using IntoChat.Software.Marketplace.Runtime.Shell.Marketplace;
using IntoChat.Software.Marketplace.Runtime.Workspace.Marketplace;
using IntoChat.Sdk.AI.Knowledge;

namespace IntoChat.Software.Marketplace.Runtime.Workspace.Marketplace;

internal sealed class MarketplaceGrain(
    IPersistentState<MarketplaceState> store,
    FeatureCatalog? catalog = null,
    ICallerAmbient? callerAmbient = null,
    TimeProvider? time = null,
    IEnumerable<BuiltInSkillRegistration>? shippedSkills = null)
    : IMarketplace
{
    private readonly MarketplaceCore _core = new(store, catalog, callerAmbient, time, shippedSkills);

    public Task<MarketplaceListing[]> List() => _core.List();
    public Task<MarketplaceListing?> Read(string publisher, string name) => _core.Read(publisher, name);
    public Task Upsert(MarketplaceListing listing) => _core.Upsert(listing);
    public Task Remove(string publisher, string name) => _core.Remove(publisher, name);
    public async Task<SoftwareSkillManifest[]> ListSkills()
    {
        var coreSkills = await _core.ListSkills();
        var byId = new Dictionary<string, SoftwareSkillManifest>(StringComparer.OrdinalIgnoreCase);
        foreach (var preset in BuiltInKnowledgePacksAndPresets.Presets)
        {
            byId[preset.Manifest.SkillId] = preset.Manifest;
        }
        foreach (var skill in coreSkills)
        {
            byId[skill.SkillId] = skill;
        }
        return [.. byId.Values.OrderBy(static s => s.SkillId, StringComparer.OrdinalIgnoreCase)];
    }

    public async Task<SoftwareSkillPackage?> ReadSkill(string skillId)
    {
        if (await _core.ReadSkill(skillId) is { } found)
        {
            return found;
        }
        if (string.IsNullOrWhiteSpace(skillId))
        {
            return null;
        }
        var normalized = SkillIdentityMigration.NormalizeId(skillId);
        return BuiltInKnowledgePacksAndPresets.Presets.FirstOrDefault(
            p => string.Equals(p.Manifest.SkillId, normalized, StringComparison.OrdinalIgnoreCase));
    }

    public Task UpsertSkill(SoftwareSkillPackage bundle) => _core.UpsertSkill(bundle);
    public Task RemoveSkill(string skillId) => _core.RemoveSkill(skillId);

    public Task<KnowledgePackManifest[]> ListKnowledgePacks() => ListKnowledgePacksCore(store);

    public Task<KnowledgePackManifest?> ReadKnowledgePack(string packCid) => ReadKnowledgePackCore(store, packCid);

    public Task UpsertKnowledgePack(KnowledgePackManifest manifest) => UpsertKnowledgePackCoreAsync(store, callerAmbient, manifest);

    public Task<MarketplaceSourceDescriptor[]> ListSources() => ListSourcesCore(store);

    public Task UpsertSource(MarketplaceSourceDescriptor source) => UpsertSourceCoreAsync(store, callerAmbient, source);

    internal static Task<KnowledgePackManifest[]> ListKnowledgePacksCore(IPersistentState<MarketplaceState> store)
    {
        var byCid = new Dictionary<string, KnowledgePackManifest>(StringComparer.OrdinalIgnoreCase);
        foreach (var builtIn in BuiltInKnowledgePacksAndPresets.KnowledgePacks)
        {
            byCid[builtIn.PackCid.Value] = builtIn;
        }
        foreach (var stored in store.State.KnowledgePacks ?? [])
        {
            byCid[stored.PackCid.Value] = stored;
        }
        return Task.FromResult(byCid.Values.OrderBy(static p => p.Name, StringComparer.OrdinalIgnoreCase).ToArray());
    }

    internal static Task<KnowledgePackManifest?> ReadKnowledgePackCore(IPersistentState<MarketplaceState> store, string packCid)
    {
        if (string.IsNullOrWhiteSpace(packCid)) { return Task.FromResult<KnowledgePackManifest?>(null); }
        var normalized = packCid.Trim();
        var stored = (store.State.KnowledgePacks ?? [])
            .FirstOrDefault(p => string.Equals(p.PackCid.Value, normalized, StringComparison.OrdinalIgnoreCase));
        if (stored is not null) { return Task.FromResult<KnowledgePackManifest?>(stored); }
        return Task.FromResult(BuiltInKnowledgePacksAndPresets.KnowledgePacks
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
        await store.WriteStateAsync();
    }

    internal static Task<MarketplaceSourceDescriptor[]> ListSourcesCore(IPersistentState<MarketplaceState> store)
    {
        var byId = new Dictionary<string, MarketplaceSourceDescriptor>(StringComparer.OrdinalIgnoreCase);
        foreach (var builtIn in BuiltInKnowledgePacksAndPresets.DefaultSources)
        {
            byId[builtIn.SourceId] = builtIn;
        }
        foreach (var stored in store.State.Sources ?? [])
        {
            byId[stored.SourceId] = stored;
        }
        return Task.FromResult(byId.Values.OrderBy(static s => s.SourceId, StringComparer.OrdinalIgnoreCase).ToArray());
    }

    internal static async Task UpsertSourceCoreAsync(
        IPersistentState<MarketplaceState> store,
        ICallerAmbient? callerAmbient,
        MarketplaceSourceDescriptor source)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentException.ThrowIfNullOrWhiteSpace(source.SourceId);
        ArgumentException.ThrowIfNullOrWhiteSpace(source.DisplayName);
        _ = MarketplaceAuthHelpers.EnsureAuthenticatedCaller(callerAmbient, "configure marketplace sources");
        var next = (store.State.Sources ?? [])
            .Where(s => !string.Equals(s.SourceId, source.SourceId, StringComparison.OrdinalIgnoreCase))
            .Append(source)
            .OrderBy(static s => s.SourceId, StringComparer.OrdinalIgnoreCase)
            .ToArray();
        store.State = store.State with { Sources = next };
        await store.WriteStateAsync();
    }

    public Task<PublicProfileMetadata?> ReadPublicProfile(string handle) => _core.ReadPublicProfile(handle);
    public Task<PublicProfileMetadata[]> SearchPublicProfiles(string prefix, int take = 10) => _core.SearchPublicProfiles(prefix, take);
    public Task UpsertPublicProfile(PublicProfileMetadata profile) => _core.UpsertPublicProfile(profile);

    internal static string? OwnerKey(MarketplaceListing listing) => CatalogEntry.ResolveOwnerKey(listing);
}
