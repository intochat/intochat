using IntoChat.Access;
using IntoChat.Host.Configuration;
using IntoChat.Sdk.AI.Knowledge;
using IntoChat.Sdk.Identity.Access;
using IntoChat.Sdk.Sandbox.Marketplace;
using IntoChat.Software.Marketplace.Contracts.Marketplace;
using IntoChat.Software.Marketplace.Runtime.Workspace.Features;

namespace IntoChat.Software.Marketplace.Runtime.Workspace.Marketplace;

[GrainType("apps.marketplace")]
internal sealed class MarketplaceCatalog(
    [PersistentState("marketplace", IntoChatOSNames.PlatformGrainStorage)] IPersistentState<MarketplaceState> store,
    FeatureCatalog? catalog = null,
    ICallerAmbient? callerAmbient = null,
    TimeProvider? time = null,
    IEnumerable<BuiltInSkillRegistration>? shippedSkills = null,
    ISkillSignerTrustStore? trustStore = null)
    : Neuron, IMarketplace
{
    /// <summary>Publisher of the notes that say "this brain installed that package". A note shares the store with the listings but is no app.</summary>
    internal const string InstalledPublisher = "installed";

    internal static bool IsInstallNote(MarketplaceListing listing)
        => string.Equals(listing.Publisher, InstalledPublisher, StringComparison.OrdinalIgnoreCase);

    private MarketplaceBlobStore Blobs => new();
    private MarketplaceState State => store.State;

    public override async Task OnActivateAsync(CancellationToken cancellationToken)
    {
        await base.OnActivateAsync(cancellationToken);
        var (nextSkills, changed) = NormalizePersistedCatalog(State.Skills);
        if (changed) { await SaveState(State with { Skills = nextSkills }); }
    }

    public Task<MarketplaceListing[]> List() => Task.FromResult(State.Listings ?? []);

    public Task<MarketplaceListing?> Read(string publisher, string name)
        => Task.FromResult((State.Listings ?? []).FirstOrDefault(i =>
            string.Equals(i.Publisher, publisher, StringComparison.OrdinalIgnoreCase)
            && string.Equals(i.Name, name, StringComparison.OrdinalIgnoreCase)));

    public async Task Upsert(MarketplaceListing listing)
    {
        ArgumentNullException.ThrowIfNull(listing);
        ArgumentException.ThrowIfNullOrWhiteSpace(listing.Publisher);
        ArgumentException.ThrowIfNullOrWhiteSpace(listing.Name);
        var next = (State.Listings ?? [])
            .Where(i => !(string.Equals(i.Publisher, listing.Publisher, StringComparison.OrdinalIgnoreCase)
                && string.Equals(i.Name, listing.Name, StringComparison.OrdinalIgnoreCase)))
            .Append(listing)
            .OrderBy(static i => i.Publisher, StringComparer.OrdinalIgnoreCase)
            .ThenBy(static i => i.Name, StringComparer.OrdinalIgnoreCase)
            .ToArray();
        await SaveState(State with { Listings = next });
    }

    public async Task Remove(string publisher, string name)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(publisher);
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        var existing = State.Listings ?? [];
        var next = existing
            .Where(i => !(string.Equals(i.Publisher, publisher, StringComparison.OrdinalIgnoreCase)
                && string.Equals(i.Name, name, StringComparison.OrdinalIgnoreCase)))
            .ToArray();
        if (next.Length != existing.Length) { await SaveState(State with { Listings = next }); }
    }

    public Task<SoftwareSkillManifest[]> ListSkills()
        => Task.FromResult(AllSkillEntries().Select(static e => e.Manifest).ToArray());

    public async Task<SoftwareSkillPackage?> ReadSkill(string skillId)
    {
        if (string.IsNullOrWhiteSpace(skillId)) { return null; }
        var normalized = SkillIdentityMigration.NormalizeId(skillId);
        var entry = (State.Skills ?? []).FirstOrDefault(i =>
            string.Equals(SkillIdentityMigration.NormalizeId(i.Manifest.SkillId), normalized, StringComparison.OrdinalIgnoreCase));
        if (entry is not null && await Blobs.GetJsonAsync(entry.CasHash, MarketplaceContractsJson.Default.SoftwareSkillPackage) is { } payload)
        {
            return payload with { Manifest = entry.Manifest with { SkillId = normalized } };
        }

        return shippedSkills?.Select(static r => r?.Bundle).FirstOrDefault(b =>
            b?.Manifest is not null
            && string.Equals(SkillIdentityMigration.NormalizeId(b.Manifest.SkillId), normalized, StringComparison.OrdinalIgnoreCase));
    }

    public async Task UpsertSkill(SoftwareSkillPackage bundle)
    {
        ArgumentNullException.ThrowIfNull(bundle);
        ArgumentNullException.ThrowIfNull(bundle.Manifest);
        ArgumentException.ThrowIfNullOrWhiteSpace(bundle.Manifest.SkillId);
        ArgumentException.ThrowIfNullOrWhiteSpace(bundle.Manifest.Publisher);
        ArgumentException.ThrowIfNullOrWhiteSpace(bundle.Manifest.Version);
        await MarketplaceAuthHelpers.EnsureSkillWriteAuthorizedAsync(callerAmbient, catalog, State, bundle.Manifest.Publisher, bundle.Manifest.SkillId, "publish");
        var canonicalSkillId = SkillIdentityMigration.NormalizeId(bundle.Manifest.SkillId);
        var normInput = string.Equals(canonicalSkillId, bundle.Manifest.SkillId, StringComparison.Ordinal)
            ? bundle
            : bundle with { Manifest = bundle.Manifest with { SkillId = canonicalSkillId } };
        var computedDigest = SoftwareSkillPackage.ComputeDigest(normInput.Manifest, normInput.CompiledHeads, normInput.WeightBlobs, normInput.Expertise, normInput.Scripts, normInput.FeatureFiles, normInput.OwnerRules);
        if (string.IsNullOrWhiteSpace(normInput.Sha256) || !string.Equals(canonicalSkillId, bundle.Manifest.SkillId, StringComparison.Ordinal))
        {
            normInput = normInput with { Manifest = normInput.Manifest with { Sha256 = computedDigest }, Sha256 = computedDigest };
        }
        var scan = BundlePrivacyAndSafetyScanner.Scan(normInput, requireSigned: false, requireFeatureFiles: false, trustStore: trustStore);
        if (!scan.Passed) { throw new InvalidOperationException($"SkillBundle '{normInput.Manifest.SkillId}' failed safety scan: {string.Join("; ", scan.Findings)}"); }
        var entry = await PersistSkillBlobAsync(normInput);
        var (existingSkills, _) = NormalizePersistedCatalog(State.Skills);
        var nextSkills = existingSkills
            .Where(i => !string.Equals(SkillIdentityMigration.NormalizeId(i.Manifest.SkillId), entry.Manifest.SkillId, StringComparison.OrdinalIgnoreCase))
            .Append(entry)
            .OrderBy(static i => i.Manifest.SkillId, StringComparer.OrdinalIgnoreCase)
            .ToArray();
        await SaveState(State with { Skills = nextSkills });
    }

    public async Task RemoveSkill(string skillId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(skillId);
        var normalized = SkillIdentityMigration.NormalizeId(skillId);
        var existing = State.Skills ?? [];
        var target = existing.FirstOrDefault(i =>
            string.Equals(SkillIdentityMigration.NormalizeId(i.Manifest.SkillId), normalized, StringComparison.OrdinalIgnoreCase));
        var pub = target?.Manifest.Publisher ?? shippedSkills?.Select(static r => r?.Bundle?.Manifest)
            .FirstOrDefault(m => m is not null && string.Equals(SkillIdentityMigration.NormalizeId(m.SkillId), normalized, StringComparison.OrdinalIgnoreCase))?.Publisher
            ?? (normalized.IndexOf('/') is > 0 and var s ? normalized[..s] : null);
        if (pub is not null) { await MarketplaceAuthHelpers.EnsureSkillWriteAuthorizedAsync(callerAmbient, catalog, State, pub, normalized, "remove"); }
        else { _ = MarketplaceAuthHelpers.EnsureAuthenticatedCaller(callerAmbient, "remove"); }
        if (target is null) { return; }
        await SaveState(State with
        {
            Skills = [.. existing.Where(i => !string.Equals(SkillIdentityMigration.NormalizeId(i.Manifest.SkillId), normalized, StringComparison.OrdinalIgnoreCase))],
        });
    }

    public Task<KnowledgePackManifest[]> ListKnowledgePacks() => ListKnowledgePacksCore(store);
    public Task<KnowledgePackManifest?> ReadKnowledgePack(string packCid) => ReadKnowledgePackCore(store, packCid);
    public Task UpsertKnowledgePack(KnowledgePackManifest manifest) => UpsertKnowledgePackCoreAsync(store, callerAmbient, manifest);

    public Task<PublicProfileMetadata?> ReadPublicProfile(string handle)
    {
        if (string.IsNullOrWhiteSpace(handle)) { return Task.FromResult<PublicProfileMetadata?>(null); }
        var norm = handle.Trim().TrimStart('@').ToLowerInvariant();
        var profile = (State.PublicProfiles ?? []).FirstOrDefault(p => string.Equals(p.Handle, norm, StringComparison.OrdinalIgnoreCase));
        var published = AllSkillEntries().Select(static e => e.Manifest)
            .Where(m => string.Equals(m.Publisher, norm, StringComparison.OrdinalIgnoreCase))
            .OrderBy(static m => m.Title, StringComparer.OrdinalIgnoreCase)
            .ToArray();
        if (profile is null) { return Task.FromResult<PublicProfileMetadata?>(published.Length > 0 ? new(norm, string.Empty, norm, string.Empty, string.Empty, published) : null); }
        return Task.FromResult<PublicProfileMetadata?>(published.Length > 0 ? profile with { PublishedSkills = published } : profile);
    }

    public Task<PublicProfileMetadata[]> SearchPublicProfiles(string prefix, int take = 10)
    {
        var norm = (prefix ?? string.Empty).Trim().TrimStart('@').ToLowerInvariant();
        if (norm.Length == 0) { return Task.FromResult(Array.Empty<PublicProfileMetadata>()); }
        return Task.FromResult((State.PublicProfiles ?? [])
            .Where(p => p.Handle.StartsWith(norm, StringComparison.OrdinalIgnoreCase))
            .OrderBy(static p => p.Handle, StringComparer.OrdinalIgnoreCase)
            .Take(Math.Clamp(take, 1, 25))
            .ToArray());
    }

    public async Task UpsertPublicProfile(PublicProfileMetadata profile)
        => await SaveState(await MarketplaceAuthHelpers.ValidateAndBuildPublicProfileUpdateAsync(State, catalog, callerAmbient, profile));

    internal static string? OwnerKey(MarketplaceListing listing) => listing.Publisher;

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

    private async Task SaveState(MarketplaceState next)
    {
        store.State = next;
        await store.WriteStateAsync();
    }

    private IReadOnlyList<SkillIndexEntry> AllSkillEntries()
    {
        var byId = new Dictionary<string, SkillIndexEntry>(StringComparer.OrdinalIgnoreCase);
        foreach (var reg in shippedSkills ?? [])
        {
            if (reg?.Bundle?.Manifest?.SkillId is not { Length: > 0 } shippedId) { continue; }
            var b = reg.Bundle;
            var canon = SkillIdentityMigration.NormalizeId(shippedId);
            var digest = string.IsNullOrWhiteSpace(b.Sha256)
                ? SoftwareSkillPackage.ComputeDigest(b.Manifest, b.CompiledHeads, b.WeightBlobs, b.Expertise, b.Scripts, b.FeatureFiles, b.OwnerRules)
                : b.Sha256;
            byId[canon] = new(
                b.Manifest with { SkillId = canon, Sha256 = digest },
                MarketplaceBlobStore.HashOf(JsonSerializer.Serialize(b, MarketplaceContractsJson.Default.SoftwareSkillPackage)),
                digest);
        }

        var (skills, _) = NormalizePersistedCatalog(State.Skills);
        foreach (var s in skills)
        {
            if (s?.Manifest?.SkillId is { Length: > 0 } sid)
            {
                byId[SkillIdentityMigration.NormalizeId(sid)] = s;
            }
        }
        return [.. byId.Values.OrderBy(static e => e.Manifest.SkillId, StringComparer.OrdinalIgnoreCase)];
    }

    private async Task<SkillIndexEntry> PersistSkillBlobAsync(SoftwareSkillPackage norm)
    {
        var digest = SoftwareSkillPackage.ComputeDigest(norm.Manifest, norm.CompiledHeads, norm.WeightBlobs, norm.Expertise, norm.Scripts, norm.FeatureFiles, norm.OwnerRules);
        var publishedAt = norm.Manifest.PublishedAt == DateTimeOffset.UnixEpoch ? (time ?? TimeProvider.System).GetUtcNow() : norm.Manifest.PublishedAt;
        var updatedManifest = norm.Manifest with
        {
            Sha256 = digest,
            PublishedAt = publishedAt,
            CompiledHeadCount = norm.CompiledHeads?.Length ?? 0,
            ZettelCount = norm.Expertise?.Zettels?.Length ?? 0,
            RuleCount = norm.Expertise?.Rules?.Length ?? 0,
            ScriptCount = norm.Scripts?.Length ?? 0,
            FeatureCount = norm.FeatureFiles?.Length ?? 0,
            OwnerRuleCount = norm.OwnerRules?.Length ?? norm.Manifest.OwnerRuleCount,
        };
        var bytes = JsonSerializer.SerializeToUtf8Bytes(norm with { Manifest = updatedManifest, Sha256 = digest }, MarketplaceContractsJson.Default.SoftwareSkillPackage);
        if (bytes.Length > SoftwareSkillPackage.MaxBundleBytes)
        {
            throw new InvalidDataException($"SkillBundle '{updatedManifest.SkillId}' exceeds the {SoftwareSkillPackage.MaxBundleBytes}-byte (20 MiB) limit.");
        }
        var withSize = norm with { Manifest = updatedManifest with { TotalSizeBytes = bytes.LongLength }, Sha256 = digest };
        return new(withSize.Manifest, await Blobs.PutJsonAsync(withSize, MarketplaceContractsJson.Default.SoftwareSkillPackage), digest);
    }

    private static (SkillIndexEntry[] Skills, bool Changed) NormalizePersistedCatalog(SkillIndexEntry[]? rawSkills)
    {
        var anyChanged = false;
        var skillMap = new Dictionary<string, SkillIndexEntry>(StringComparer.OrdinalIgnoreCase);
        foreach (var item in rawSkills ?? [])
        {
            if (item?.Manifest?.SkillId is not { Length: > 0 } rawId) { anyChanged = true; continue; }
            var migrated = SkillIdentityMigration.TryMigrateLegacyId(rawId, out var canonicalId);
            if (migrated || skillMap.ContainsKey(canonicalId)) { anyChanged = true; }
            skillMap[canonicalId] = migrated ? item with { Manifest = item.Manifest with { SkillId = canonicalId } } : item;
        }
        var nextSkills = skillMap.Values.OrderBy(static s => s.Manifest.SkillId, StringComparer.OrdinalIgnoreCase).ToArray();
        var changed = anyChanged || nextSkills.Length != (rawSkills?.Length ?? 0);
        return (nextSkills, changed);
    }
}
