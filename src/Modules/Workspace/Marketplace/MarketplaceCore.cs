using DigitalBrain.Access;
using DigitalBrain.State;
using IntoChat.OS.Modules.Apps.Installations;
using Orleans.Runtime;

namespace IntoChat.OS.Modules.Apps;

internal sealed class MarketplaceCore(
    IPersistentState<MarketplaceState> store,
    FeatureCatalog? catalog = null,
    ICallerAmbient? callerAmbient = null,
    TimeProvider? time = null,
    IBrainCasStore? cas = null,
    IEnumerable<ShippedSkillRegistration>? shippedSkills = null)
{
    private MarketplaceBlobStore Blobs => new(cas);
    private MarketplaceState State => store.State;

    public async Task OnActivateAsync()
    {
        var (nextSkills, nextExperiences, changed) = MarketplaceProjectionHelpers.NormalizePersistedCatalog(State.Skills, State.Experiences);
        if (changed) { await SaveState(State with { Skills = nextSkills, Experiences = nextExperiences }).ConfigureAwait(true); }
    }

    public Task<MarketplaceListing[]> List() => Task.FromResult(State.Listings ?? []);

    public Task<MarketplaceListing?> Read(string publisher, string name)
        => Task.FromResult((State.Listings ?? []).FirstOrDefault(item =>
            string.Equals(item.Publisher, publisher, StringComparison.OrdinalIgnoreCase)
            && string.Equals(item.Name, name, StringComparison.OrdinalIgnoreCase)));

    public async Task Upsert(MarketplaceListing listing)
    {
        ArgumentNullException.ThrowIfNull(listing);
        ArgumentException.ThrowIfNullOrWhiteSpace(listing.Publisher);
        ArgumentException.ThrowIfNullOrWhiteSpace(listing.Name);
        var next = (State.Listings ?? []).Where(i => !(string.Equals(i.Publisher, listing.Publisher, StringComparison.OrdinalIgnoreCase)
            && string.Equals(i.Name, listing.Name, StringComparison.OrdinalIgnoreCase))).Append(listing)
            .OrderBy(static i => i.Publisher, StringComparer.OrdinalIgnoreCase).ThenBy(static i => i.Name, StringComparer.OrdinalIgnoreCase).ToArray();
        await SaveState(State with { Listings = next }).ConfigureAwait(true);
    }

    public async Task Remove(string publisher, string name)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(publisher);
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        var existing = State.Listings ?? [];
        var next = existing.Where(i => !(string.Equals(i.Publisher, publisher, StringComparison.OrdinalIgnoreCase)
            && string.Equals(i.Name, name, StringComparison.OrdinalIgnoreCase))).ToArray();
        if (next.Length != existing.Length) { await SaveState(State with { Listings = next }).ConfigureAwait(true); }
    }

    public Task<ExperienceManifest[]> ListExperiences() => Task.FromResult(AllExperienceEntries().Select(static e => e.Manifest).ToArray());

    public async Task<ExperienceBundle?> ReadExperience(string experienceId)
    {
        if (string.IsNullOrWhiteSpace(experienceId)) { return null; }
        var normalized = SkillIdentityMigration.NormalizeId(experienceId);
        var entry = (State.Experiences ?? []).FirstOrDefault(i => string.Equals(SkillIdentityMigration.NormalizeId(i.Manifest.ExperienceId), normalized, StringComparison.OrdinalIgnoreCase));
        if (entry is not null && await Blobs.GetJsonAsync(entry.CasHash, MarketplaceContractsJson.Default.ExperienceBundle).ConfigureAwait(true) is { } payload)
        { return payload with { Manifest = entry.Manifest }; }
        var skill = await ReadSkill(normalized).ConfigureAwait(true);
        return skill is not null ? MarketplaceProjectionHelpers.ProjectSkillToExperience(skill) : null;
    }

    public async Task UpsertExperience(ExperienceBundle bundle)
    {
        ArgumentNullException.ThrowIfNull(bundle);
        ArgumentNullException.ThrowIfNull(bundle.Manifest);
        ArgumentException.ThrowIfNullOrWhiteSpace(bundle.Manifest.ExperienceId);
        ArgumentException.ThrowIfNullOrWhiteSpace(bundle.Manifest.Publisher);
        ArgumentException.ThrowIfNullOrWhiteSpace(bundle.Manifest.Version);
        await MarketplaceAuthHelpers.EnsureExperienceWriteAuthorizedAsync(callerAmbient, catalog, State, bundle.Manifest.Publisher, bundle.Manifest.ExperienceId, "publish").ConfigureAwait(true);
        var canonicalId = SkillIdentityMigration.NormalizeId(bundle.Manifest.ExperienceId);
        var computed = bundle.WithComputedDigest();
        var norm = computed with { Manifest = computed.Manifest with { ExperienceId = canonicalId, PublishedAt = computed.Manifest.PublishedAt ?? (time ?? TimeProvider.System).GetUtcNow() } };
        var casHash = await Blobs.PutJsonAsync(norm, MarketplaceContractsJson.Default.ExperienceBundle).ConfigureAwait(true);
        var entry = new ExperienceIndexEntry(norm.Manifest, casHash, norm.ComputeSha256());
        var next = (State.Experiences ?? []).Where(i => !string.Equals(SkillIdentityMigration.NormalizeId(i.Manifest.ExperienceId), canonicalId, StringComparison.OrdinalIgnoreCase))
            .Append(entry).OrderBy(static i => i.Manifest.ExperienceId, StringComparer.OrdinalIgnoreCase).ToArray();
        await SaveState(State with { Experiences = next }).ConfigureAwait(true);
    }

    public async Task RemoveExperience(string experienceId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(experienceId);
        var normalized = SkillIdentityMigration.NormalizeId(experienceId);
        var existing = State.Experiences ?? [];
        var target = existing.FirstOrDefault(i => string.Equals(SkillIdentityMigration.NormalizeId(i.Manifest.ExperienceId), normalized, StringComparison.OrdinalIgnoreCase));
        var pub = target?.Manifest.Publisher ?? shippedSkills?.Select(static r => r?.Bundle?.Manifest)
            .FirstOrDefault(m => m is not null && string.Equals(SkillIdentityMigration.NormalizeId(m.SkillId), normalized, StringComparison.OrdinalIgnoreCase))?.Publisher
            ?? (normalized.IndexOf('/') is > 0 and var s ? normalized[..s] : null);
        if (pub is not null) { await MarketplaceAuthHelpers.EnsureExperienceWriteAuthorizedAsync(callerAmbient, catalog, State, pub, normalized, "remove").ConfigureAwait(true); }
        else { _ = MarketplaceAuthHelpers.EnsureAuthenticatedCaller(callerAmbient, "remove"); }
        if (target is null) { return; }
        await SaveState(State with { Experiences = [.. existing.Where(i => !string.Equals(SkillIdentityMigration.NormalizeId(i.Manifest.ExperienceId), normalized, StringComparison.OrdinalIgnoreCase))] }).ConfigureAwait(true);
    }

    public Task<SkillManifest[]> ListSkills() => Task.FromResult(AllSkillEntries().Select(static e => e.Manifest).ToArray());

    public async Task<SkillBundle?> ReadSkill(string skillId)
    {
        if (string.IsNullOrWhiteSpace(skillId)) { return null; }
        var normalized = SkillIdentityMigration.NormalizeId(skillId);
        var entry = (State.Skills ?? []).FirstOrDefault(i => string.Equals(SkillIdentityMigration.NormalizeId(i.Manifest.SkillId), normalized, StringComparison.OrdinalIgnoreCase));
        if (entry is not null && await Blobs.GetJsonAsync(entry.CasHash, MarketplaceContractsJson.Default.SkillBundle).ConfigureAwait(true) is { } payload)
        { return payload with { Manifest = entry.Manifest with { SkillId = normalized } }; }
        var shipped = shippedSkills?.Select(static r => r?.Bundle).FirstOrDefault(b => b?.Manifest is not null && string.Equals(SkillIdentityMigration.NormalizeId(b.Manifest.SkillId), normalized, StringComparison.OrdinalIgnoreCase));
        if (shipped is not null) { return shipped; }
        var legacyExp = (State.Experiences ?? []).FirstOrDefault(i => string.Equals(SkillIdentityMigration.NormalizeId(i.Manifest.ExperienceId), normalized, StringComparison.OrdinalIgnoreCase));
        return legacyExp is not null && await Blobs.GetJsonAsync(legacyExp.CasHash, MarketplaceContractsJson.Default.ExperienceBundle).ConfigureAwait(true) is { } expPayload
            ? MarketplaceProjectionHelpers.ProjectExperienceBundleToSkill(expPayload, normalized) : null;
    }

    public async Task UpsertSkill(SkillBundle bundle)
    {
        ArgumentNullException.ThrowIfNull(bundle);
        ArgumentNullException.ThrowIfNull(bundle.Manifest);
        ArgumentException.ThrowIfNullOrWhiteSpace(bundle.Manifest.SkillId);
        ArgumentException.ThrowIfNullOrWhiteSpace(bundle.Manifest.Publisher);
        ArgumentException.ThrowIfNullOrWhiteSpace(bundle.Manifest.Version);
        var canonicalSkillId = SkillIdentityMigration.NormalizeId(bundle.Manifest.SkillId);
        await MarketplaceAuthHelpers.EnsureExperienceWriteAuthorizedAsync(callerAmbient, catalog, State, bundle.Manifest.Publisher, canonicalSkillId, "publish").ConfigureAwait(true);
        var normInput = string.Equals(canonicalSkillId, bundle.Manifest.SkillId, StringComparison.Ordinal) ? bundle : bundle with { Manifest = bundle.Manifest with { SkillId = canonicalSkillId } };
        var scan = BundlePrivacyAndSafetyScanner.Scan(normInput, requireSigned: false, requireFeatureFiles: false);
        if (!scan.Passed) { throw new InvalidOperationException($"SkillBundle '{normInput.Manifest.SkillId}' failed safety scan: {string.Join("; ", scan.Findings)}"); }
        var entry = await PersistSkillBlobAsync(normInput).ConfigureAwait(true);
        var (existingSkills, existingExp, _) = MarketplaceProjectionHelpers.NormalizePersistedCatalog(State.Skills, State.Experiences);
        var nextSkills = existingSkills.Where(i => !string.Equals(SkillIdentityMigration.NormalizeId(i.Manifest.SkillId), entry.Manifest.SkillId, StringComparison.OrdinalIgnoreCase))
            .Append(entry).OrderBy(static i => i.Manifest.SkillId, StringComparer.OrdinalIgnoreCase).ToArray();
        var nextExp = existingExp.Where(i => !string.Equals(SkillIdentityMigration.NormalizeId(i.Manifest.ExperienceId), entry.Manifest.SkillId, StringComparison.OrdinalIgnoreCase)).ToArray();
        await SaveState(State with { Skills = nextSkills, Experiences = nextExp }).ConfigureAwait(true);
    }

    public async Task<CapabilityArtifact?> Resolve(string publisher, string slug, string? version, string? digest, CancellationToken ct = default)
    {
        var id = new CapabilityRef(publisher, slug);
        if (await TryResolveListingAsync(id, version, digest, ct).ConfigureAwait(true) is { } appArtifact) { return appArtifact; }
        var exp = AllExperienceEntries().FirstOrDefault(i => string.Equals(i.Manifest.ExperienceId, id.Key, StringComparison.OrdinalIgnoreCase)
            || string.Equals(CapabilityRef.Parse(i.Manifest.ExperienceId).Key, id.Key, StringComparison.OrdinalIgnoreCase));
        if (exp is not null && (version is null || string.Equals(exp.Manifest.Version, version, StringComparison.Ordinal)) && (digest is null || string.Equals(exp.Digest, digest, StringComparison.OrdinalIgnoreCase)))
        { return CapabilityArtifact.OfExperience(new ExperienceBundle(exp.Manifest, [], [], []), exp.CasHash, exp.Digest); }
        var skill = AllSkillEntries().FirstOrDefault(i => string.Equals(i.Manifest.SkillId, id.Key, StringComparison.OrdinalIgnoreCase)
            || string.Equals(CapabilityRef.Parse(i.Manifest.SkillId).Key, id.Key, StringComparison.OrdinalIgnoreCase));
        return skill is not null && (version is null || string.Equals(skill.Manifest.Version, version, StringComparison.Ordinal)) && (digest is null || string.Equals(skill.Digest, digest, StringComparison.OrdinalIgnoreCase))
            ? CapabilityArtifact.OfSkill(new SkillBundle(skill.Manifest, [], [], null, [], [], new EvalCertificate(), string.Empty, skill.Digest), skill.CasHash, skill.Digest) : null;
    }

    public Task<bool> IsPublished(string publisher, string slug, CancellationToken ct = default)
    {
        var key = $"{publisher}/{slug}";
        return Task.FromResult((State.Listings ?? []).Any(i => string.Equals(i.Publisher, publisher, StringComparison.OrdinalIgnoreCase) && string.Equals(i.Name, slug, StringComparison.OrdinalIgnoreCase))
            || AllExperienceEntries().Any(i => string.Equals(i.Manifest.ExperienceId, key, StringComparison.OrdinalIgnoreCase))
            || AllSkillEntries().Any(i => string.Equals(i.Manifest.SkillId, key, StringComparison.OrdinalIgnoreCase)));
    }

    public async Task<CapabilityArtifact> Publish(CapabilityArtifact artifact, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(artifact);
        var casHash = string.IsNullOrWhiteSpace(artifact.CasHash) && artifact.AppManifest is not null
            ? await Blobs.PutJsonAsync(artifact.AppManifest, MarketplaceContractsJson.Default.AppManifest, ct).ConfigureAwait(true) : artifact.CasHash;
        if (artifact.Kind == CapabilityKind.Experience && artifact.ExperienceManifest is not null)
        {
            var entry = new ExperienceIndexEntry(artifact.ExperienceManifest, string.IsNullOrWhiteSpace(casHash) ? artifact.Digest : casHash, artifact.Digest);
            var next = (State.Experiences ?? []).Where(i => !string.Equals(i.Manifest.ExperienceId, entry.Manifest.ExperienceId, StringComparison.OrdinalIgnoreCase))
                .Append(entry).OrderBy(static i => i.Manifest.ExperienceId, StringComparer.OrdinalIgnoreCase).ToArray();
            await SaveState(State with { Experiences = next }).ConfigureAwait(true);
            return artifact with { CasHash = entry.CasHash };
        }
        if (artifact.Kind == CapabilityKind.Skill && artifact.SkillManifest is not null)
        {
            var entry = new SkillIndexEntry(artifact.SkillManifest, string.IsNullOrWhiteSpace(casHash) ? artifact.Digest : casHash, artifact.Digest);
            var next = (State.Skills ?? []).Where(i => !string.Equals(i.Manifest.SkillId, entry.Manifest.SkillId, StringComparison.OrdinalIgnoreCase))
                .Append(entry).OrderBy(static i => i.Manifest.SkillId, StringComparer.OrdinalIgnoreCase).ToArray();
            await SaveState(State with { Skills = next }).ConfigureAwait(true);
            return artifact with { CasHash = entry.CasHash };
        }
        await Upsert(new(artifact.Id.Publisher, artifact.Source ?? new AppSource.Shipped(), artifact.Id.Slug, artifact.Title,
            artifact.Description, artifact.Version, artifact.Icon, artifact.Requirements.ToAppRequirements(), artifact.Package)).ConfigureAwait(true);
        return artifact with { CasHash = casHash ?? string.Empty };
    }

    public Task<PublicProfileMetadata?> ReadPublicProfile(string handle)
    {
        if (string.IsNullOrWhiteSpace(handle)) { return Task.FromResult<PublicProfileMetadata?>(null); }
        var norm = handle.Trim().TrimStart('@').ToLowerInvariant();
        var profile = (State.PublicProfiles ?? []).FirstOrDefault(p => string.Equals(p.Handle, norm, StringComparison.OrdinalIgnoreCase));
        var published = AllExperienceEntries().Select(static e => e.Manifest)
            .Where(m => m.IsPublic && string.Equals(m.Publisher, norm, StringComparison.OrdinalIgnoreCase))
            .OrderBy(static m => m.Title, StringComparer.OrdinalIgnoreCase).ToArray();
        if (profile is null) { return Task.FromResult<PublicProfileMetadata?>(published.Length > 0 ? new(norm, string.Empty, norm, string.Empty, string.Empty, published) : null); }
        return Task.FromResult<PublicProfileMetadata?>(published.Length > 0 ? profile with { PublishedExperiences = published } : profile);
    }

    public Task<PublicProfileMetadata[]> SearchPublicProfiles(string prefix, int take = 10)
    {
        var norm = (prefix ?? string.Empty).Trim().TrimStart('@').ToLowerInvariant();
        if (norm.Length == 0) { return Task.FromResult(Array.Empty<PublicProfileMetadata>()); }
        return Task.FromResult((State.PublicProfiles ?? []).Where(p => p.Handle.StartsWith(norm, StringComparison.OrdinalIgnoreCase))
            .OrderBy(static p => p.Handle, StringComparer.OrdinalIgnoreCase).Take(Math.Clamp(take, 1, 25)).ToArray());
    }

    public async Task UpsertPublicProfile(PublicProfileMetadata profile)
        => await SaveState(await MarketplaceAuthHelpers.ValidateAndBuildPublicProfileUpdateAsync(State, catalog, callerAmbient, profile).ConfigureAwait(true)).ConfigureAwait(true);

    private async Task SaveState(MarketplaceState next) { store.State = next; await store.WriteStateAsync().ConfigureAwait(true); }

    private IReadOnlyList<ExperienceIndexEntry> AllExperienceEntries()
        => [.. MarketplaceProjectionHelpers.NormalizePersistedCatalog(State.Skills, State.Experiences).Experiences.OrderBy(static e => e.Manifest.ExperienceId, StringComparer.OrdinalIgnoreCase)];

    private IReadOnlyList<SkillIndexEntry> AllSkillEntries()
    {
        var byId = new Dictionary<string, SkillIndexEntry>(StringComparer.OrdinalIgnoreCase);
        foreach (var reg in shippedSkills ?? [])
        {
            if (reg?.Bundle?.Manifest?.SkillId is not { Length: > 0 } shippedId) { continue; }
            var b = reg.Bundle;
            var canon = SkillIdentityMigration.NormalizeId(shippedId);
            var digest = string.IsNullOrWhiteSpace(b.Sha256) ? SkillBundle.ComputeDigest(b.Manifest, b.CompiledHeads, b.WeightBlobs, b.Expertise, b.Scripts, b.FeatureFiles, b.OwnerRules) : b.Sha256;
            byId[canon] = new(b.Manifest with { SkillId = canon, Sha256 = digest }, MarketplaceBlobStore.HashOf(System.Text.Json.JsonSerializer.Serialize(b, MarketplaceContractsJson.Default.SkillBundle)), digest);
        }
        var (skills, exps, _) = MarketplaceProjectionHelpers.NormalizePersistedCatalog(State.Skills, State.Experiences);
        foreach (var exp in exps) { if (exp?.Manifest?.ExperienceId is { Length: > 0 } eid) { var c = SkillIdentityMigration.NormalizeId(eid); if (!byId.ContainsKey(c)) { byId[c] = MarketplaceProjectionHelpers.ProjectExperienceEntryToSkill(exp, c); } } }
        foreach (var s in skills) { if (s?.Manifest?.SkillId is { Length: > 0 } sid) { byId[SkillIdentityMigration.NormalizeId(sid)] = s; } }
        return [.. byId.Values.OrderBy(static e => e.Manifest.SkillId, StringComparer.OrdinalIgnoreCase)];
    }

    private async Task<SkillIndexEntry> PersistSkillBlobAsync(SkillBundle norm)
    {
        var digest = SkillBundle.ComputeDigest(norm.Manifest, norm.CompiledHeads, norm.WeightBlobs, norm.Expertise, norm.Scripts, norm.FeatureFiles, norm.OwnerRules);
        var publishedAt = norm.Manifest.PublishedAt == DateTimeOffset.UnixEpoch ? (time ?? TimeProvider.System).GetUtcNow() : norm.Manifest.PublishedAt;
        var updatedManifest = norm.Manifest with
        {
            Sha256 = digest, PublishedAt = publishedAt, CompiledHeadCount = norm.CompiledHeads?.Length ?? 0,
            ZettelCount = norm.Expertise?.Zettels?.Length ?? 0, RuleCount = norm.Expertise?.Rules?.Length ?? 0,
            ScriptCount = norm.Scripts?.Length ?? 0, FeatureCount = norm.FeatureFiles?.Length ?? 0,
            OwnerRuleCount = norm.OwnerRules?.Length ?? norm.Manifest.OwnerRuleCount,
        };
        var normalizedBundle = norm with { Manifest = updatedManifest, Sha256 = digest };
        var bytes = System.Text.Json.JsonSerializer.SerializeToUtf8Bytes(normalizedBundle, MarketplaceContractsJson.Default.SkillBundle);
        if (bytes.Length > SkillBundle.MaxBundleBytes) { throw new InvalidDataException($"SkillBundle '{updatedManifest.SkillId}' exceeds the {SkillBundle.MaxBundleBytes}-byte (20 MiB) limit."); }
        var withSize = normalizedBundle with { Manifest = updatedManifest with { TotalSizeBytes = bytes.LongLength } };
        return new(withSize.Manifest, await Blobs.PutJsonAsync(withSize, MarketplaceContractsJson.Default.SkillBundle).ConfigureAwait(true), digest);
    }

    private async Task<CapabilityArtifact?> TryResolveListingAsync(CapabilityRef id, string? version, string? digest, CancellationToken ct)
    {
        var listed = (State.Listings ?? []).FirstOrDefault(i => string.Equals(i.Publisher, id.Publisher, StringComparison.OrdinalIgnoreCase) && string.Equals(i.Name, id.Slug, StringComparison.OrdinalIgnoreCase));
        if (listed is null || (version is not null && !string.Equals(listed.Version, version, StringComparison.Ordinal))) { return null; }
        var listingDigest = listed.Package?.Digest ?? AppPublicationDigest.Of(new AppBundle(listed.Name, listed.Version, new AppManifest(listed.Title, listed.Description, [], [], [], Requires: listed.Requires), string.Empty, new()));
        if (digest is not null && !string.Equals(listingDigest, digest, StringComparison.OrdinalIgnoreCase)) { return null; }
        var casHash = await Blobs.PutJsonAsync(listed, MarketplaceContractsJson.Default.MarketplaceListing, ct).ConfigureAwait(true);
        return new(id, CapabilityKind.App, listed.Version, listingDigest, casHash, listed.Title, listed.Description ?? string.Empty,
            listed.Icon, string.Empty, CapabilityRequirements.Of(listed.Requires), listed.Source, Package: listed.Package);
    }
}
