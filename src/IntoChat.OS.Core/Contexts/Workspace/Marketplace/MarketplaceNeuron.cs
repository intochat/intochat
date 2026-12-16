using DigitalBrain.Access;
using DigitalBrain.Runtime.Orleans.Hosting;
using DigitalBrain.State;
using IntoChat.OS.Host.Configuration;
using IntoChat.OS.Modules.Apps.Installations;
using Orleans;
using Orleans.Runtime;

namespace IntoChat.OS.Modules.Apps;

[GenerateSerializer, Alias("apps.marketplace-state")]
internal sealed record MarketplaceState
{
    [Id(0)] public MarketplaceListing[] Listings { get; init; } = [];
    // Metadata index: manifests only. Experience payloads live in the content store, far from one cluster grain.
    [Id(1)] public ExperienceIndexEntry[]? Experiences { get; init; }
    [Id(2)] public PublicProfileMetadata[]? PublicProfiles { get; init; }
    [Id(3)] public SkillIndexEntry[]? Skills { get; init; }
}

/// <summary>
/// Durable cluster-wide Marketplace directory: listing metadata, experience metadata index (payloads in CAS),
/// skill metadata index (payloads in CAS), and explicitly published <see cref="PublicProfileMetadata"/>.
/// </summary>
[GrainType("apps.marketplace")]
internal sealed class MarketplaceGrain(
    [PersistentState("marketplace", IntoChatOSNames.PlatformGrainStorage)] IPersistentState<MarketplaceState> store,
    FeatureCatalog? catalog = null,
    ICallerAmbient? callerAmbient = null,
    TimeProvider? time = null,
    IBrainCasStore? cas = null,
    IEnumerable<ShippedSkillRegistration>? shippedSkills = null)
    : Grain, IMarketplace, ICapabilityCatalog
{
    private MarketplaceBlobStore Blobs => new(cas);
    private MarketplaceState State => store.State;
    private Caller? CurrentCaller => callerAmbient?.Current;

    public override async Task OnActivateAsync(CancellationToken cancellationToken)
    {
        await base.OnActivateAsync(cancellationToken).ConfigureAwait(true);
        var (nextSkills, nextExperiences, changed) = NormalizePersistedCatalog(State.Skills, State.Experiences);
        if (changed)
        {
            await SaveState(State with { Skills = nextSkills, Experiences = nextExperiences }).ConfigureAwait(true);
        }
    }

    private async Task SaveState(MarketplaceState next)
    {
        store.State = next;
        await store.WriteStateAsync();
    }

    public Task<MarketplaceListing[]> List()
        => Task.FromResult(State.Listings ?? []);

    public Task<MarketplaceListing?> Read(string publisher, string name)
        => Task.FromResult((State.Listings ?? []).FirstOrDefault(item =>
            string.Equals(item.Publisher, publisher, StringComparison.OrdinalIgnoreCase)
            && string.Equals(item.Name, name, StringComparison.OrdinalIgnoreCase)));

    public async Task Upsert(MarketplaceListing listing)
    {
        ArgumentNullException.ThrowIfNull(listing);
        ArgumentException.ThrowIfNullOrWhiteSpace(listing.Publisher);
        ArgumentException.ThrowIfNullOrWhiteSpace(listing.Name);

        var remaining = (State.Listings ?? [])
            .Where(item => !(string.Equals(item.Publisher, listing.Publisher, StringComparison.OrdinalIgnoreCase)
                && string.Equals(item.Name, listing.Name, StringComparison.OrdinalIgnoreCase)))
            .ToList();
        remaining.Add(listing);
        MarketplaceListing[] nextListings = [.. remaining.OrderBy(item => item.Publisher, StringComparer.OrdinalIgnoreCase)
            .ThenBy(item => item.Name, StringComparer.OrdinalIgnoreCase)];

        await SaveState(State with { Listings = nextListings });
    }

    public async Task Remove(string publisher, string name)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(publisher);
        ArgumentException.ThrowIfNullOrWhiteSpace(name);

        var existing = State.Listings ?? [];
        var nextListings = existing
            .Where(item => !(string.Equals(item.Publisher, publisher, StringComparison.OrdinalIgnoreCase)
                && string.Equals(item.Name, name, StringComparison.OrdinalIgnoreCase)))
            .ToArray();

        if (nextListings.Length == existing.Length)
        {
            return;
        }

        await SaveState(State with { Listings = nextListings });
    }

    private IReadOnlyList<ExperienceIndexEntry> AllExperienceEntries()
    {
        var (_, normalizedExperiences, _) = NormalizePersistedCatalog(State.Skills, State.Experiences);
        return [.. normalizedExperiences.OrderBy(static e => e.Manifest.ExperienceId, StringComparer.OrdinalIgnoreCase)];
    }

    public Task<ExperienceManifest[]> ListExperiences()
        => Task.FromResult(AllExperienceEntries().Select(static e => e.Manifest).ToArray());

    public async Task<ExperienceBundle?> ReadExperience(string experienceId)
    {
        if (string.IsNullOrWhiteSpace(experienceId))
        {
            return null;
        }

        var normalized = SkillIdentityMigration.NormalizeId(experienceId);
        var entry = (State.Experiences ?? []).FirstOrDefault(item =>
            string.Equals(SkillIdentityMigration.NormalizeId(item.Manifest.ExperienceId), normalized, StringComparison.OrdinalIgnoreCase));
        if (entry is not null)
        {
            var payload = await Blobs.GetJsonAsync(entry.CasHash, MarketplaceContractsJson.Default.ExperienceBundle).ConfigureAwait(true);
            if (payload is not null)
            {
                return payload with { Manifest = entry.Manifest };
            }
        }

        var skillBundle = await ReadSkill(normalized).ConfigureAwait(true);
        return skillBundle is not null ? ProjectSkillToExperience(skillBundle) : null;
    }

    public async Task UpsertExperience(ExperienceBundle bundle)
    {
        ArgumentNullException.ThrowIfNull(bundle);
        ArgumentNullException.ThrowIfNull(bundle.Manifest);
        ArgumentException.ThrowIfNullOrWhiteSpace(bundle.Manifest.ExperienceId);
        ArgumentException.ThrowIfNullOrWhiteSpace(bundle.Manifest.Publisher);
        ArgumentException.ThrowIfNullOrWhiteSpace(bundle.Manifest.Version);

        await EnsureExperienceWriteAuthorizedAsync(bundle.Manifest.Publisher, bundle.Manifest.ExperienceId, "publish");

        var canonicalId = SkillIdentityMigration.NormalizeId(bundle.Manifest.ExperienceId);
        var computed = bundle.WithComputedDigest();
        var publishedAt = computed.Manifest.PublishedAt ?? (time ?? TimeProvider.System).GetUtcNow();
        var normalizedBundle = computed with
        {
            Manifest = computed.Manifest with
            {
                ExperienceId = canonicalId,
                PublishedAt = publishedAt,
            },
        };
        // The payload goes to the content store first; the grain keeps only the metadata index and its pointer.
        var casHash = await Blobs.PutJsonAsync(normalizedBundle, MarketplaceContractsJson.Default.ExperienceBundle).ConfigureAwait(true);
        var entry = new ExperienceIndexEntry(normalizedBundle.Manifest, casHash, normalizedBundle.ComputeSha256());

        var remaining = (State.Experiences ?? [])
            .Where(item => !string.Equals(SkillIdentityMigration.NormalizeId(item.Manifest.ExperienceId), canonicalId, StringComparison.OrdinalIgnoreCase))
            .ToList();
        remaining.Add(entry);
        ExperienceIndexEntry[] nextExperiences = [.. remaining.OrderBy(item => item.Manifest.ExperienceId, StringComparer.OrdinalIgnoreCase)];

        await SaveState(State with { Experiences = nextExperiences });
    }

    public async Task RemoveExperience(string experienceId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(experienceId);
        var normalized = SkillIdentityMigration.NormalizeId(experienceId);
        var existing = State.Experiences ?? [];
        var target = existing.FirstOrDefault(item =>
            string.Equals(SkillIdentityMigration.NormalizeId(item.Manifest.ExperienceId), normalized, StringComparison.OrdinalIgnoreCase));

        var targetPublisher = target?.Manifest.Publisher
            ?? shippedSkills?
                .Select(static reg => reg?.Bundle?.Manifest)
                .FirstOrDefault(m => m is not null && string.Equals(SkillIdentityMigration.NormalizeId(m.SkillId), normalized, StringComparison.OrdinalIgnoreCase))
                ?.Publisher;
        if (targetPublisher is null && normalized.IndexOf('/') is > 0 and var slash)
        {
            targetPublisher = normalized[..slash];
        }

        if (targetPublisher is not null)
        {
            await EnsureExperienceWriteAuthorizedAsync(targetPublisher, normalized, "remove");
        }
        else
        {
            EnsureAuthenticatedCaller("remove");
        }

        if (target is null)
        {
            return;
        }

        var nextExperiences = existing
            .Where(item => !string.Equals(SkillIdentityMigration.NormalizeId(item.Manifest.ExperienceId), normalized, StringComparison.OrdinalIgnoreCase))
            .ToArray();
        await SaveState(State with { Experiences = nextExperiences });
    }

    private IReadOnlyList<SkillIndexEntry> AllSkillEntries()
    {
        var byId = new Dictionary<string, SkillIndexEntry>(StringComparer.OrdinalIgnoreCase);
        if (shippedSkills is not null)
        {
            foreach (var reg in shippedSkills)
            {
                if (reg?.Bundle?.Manifest?.SkillId is { Length: > 0 } shippedId)
                {
                    var bundle = reg.Bundle;
                    var canonicalId = SkillIdentityMigration.NormalizeId(shippedId);
                    var digest = string.IsNullOrWhiteSpace(bundle.Sha256)
                        ? SkillBundle.ComputeDigest(bundle.Manifest, bundle.CompiledHeads, bundle.WeightBlobs, bundle.Expertise, bundle.Scripts, bundle.FeatureFiles, bundle.OwnerRules)
                        : bundle.Sha256;
                    var casHash = MarketplaceBlobStore.HashOf(System.Text.Json.JsonSerializer.Serialize(bundle, MarketplaceContractsJson.Default.SkillBundle));
                    byId[canonicalId] = new SkillIndexEntry(bundle.Manifest with { SkillId = canonicalId, Sha256 = digest }, casHash, digest);
                }
            }
        }

        var (storedSkills, storedExperiences, _) = NormalizePersistedCatalog(State.Skills, State.Experiences);
        foreach (var exp in storedExperiences)
        {
            if (exp?.Manifest?.ExperienceId is { Length: > 0 } expId)
            {
                var canonicalId = SkillIdentityMigration.NormalizeId(expId);
                if (!byId.ContainsKey(canonicalId))
                {
                    byId[canonicalId] = ProjectExperienceEntryToSkill(exp, canonicalId);
                }
            }
        }

        foreach (var stored in storedSkills)
        {
            if (stored?.Manifest?.SkillId is { Length: > 0 } storedId)
            {
                byId[SkillIdentityMigration.NormalizeId(storedId)] = stored;
            }
        }

        return [.. byId.Values.OrderBy(static e => e.Manifest.SkillId, StringComparer.OrdinalIgnoreCase)];
    }

    public Task<SkillManifest[]> ListSkills()
        => Task.FromResult(AllSkillEntries().Select(static e => e.Manifest).ToArray());

    public async Task<SkillBundle?> ReadSkill(string skillId)
    {
        if (string.IsNullOrWhiteSpace(skillId))
        {
            return null;
        }

        var normalized = SkillIdentityMigration.NormalizeId(skillId);
        var entry = (State.Skills ?? []).FirstOrDefault(item =>
            string.Equals(SkillIdentityMigration.NormalizeId(item.Manifest.SkillId), normalized, StringComparison.OrdinalIgnoreCase));
        if (entry is not null)
        {
            var payload = await Blobs.GetJsonAsync(entry.CasHash, MarketplaceContractsJson.Default.SkillBundle).ConfigureAwait(true);
            if (payload is not null)
            {
                return payload with { Manifest = entry.Manifest with { SkillId = normalized } };
            }
        }

        var shipped = shippedSkills?
            .Select(static reg => reg?.Bundle)
            .FirstOrDefault(b => b?.Manifest is not null && string.Equals(SkillIdentityMigration.NormalizeId(b.Manifest.SkillId), normalized, StringComparison.OrdinalIgnoreCase));
        if (shipped is not null)
        {
            return shipped;
        }

        var legacyExp = (State.Experiences ?? []).FirstOrDefault(item =>
            string.Equals(SkillIdentityMigration.NormalizeId(item.Manifest.ExperienceId), normalized, StringComparison.OrdinalIgnoreCase));
        if (legacyExp is not null)
        {
            var expPayload = await Blobs.GetJsonAsync(legacyExp.CasHash, MarketplaceContractsJson.Default.ExperienceBundle).ConfigureAwait(true);
            if (expPayload is not null)
            {
                return ProjectExperienceBundleToSkill(expPayload, normalized);
            }
        }

        return null;
    }

    public async Task UpsertSkill(SkillBundle bundle)
    {
        ArgumentNullException.ThrowIfNull(bundle);
        ArgumentNullException.ThrowIfNull(bundle.Manifest);
        ArgumentException.ThrowIfNullOrWhiteSpace(bundle.Manifest.SkillId);
        ArgumentException.ThrowIfNullOrWhiteSpace(bundle.Manifest.Publisher);
        ArgumentException.ThrowIfNullOrWhiteSpace(bundle.Manifest.Version);

        var canonicalSkillId = SkillIdentityMigration.NormalizeId(bundle.Manifest.SkillId);
        await EnsureExperienceWriteAuthorizedAsync(bundle.Manifest.Publisher, canonicalSkillId, "publish");

        var normalizedInput = string.Equals(canonicalSkillId, bundle.Manifest.SkillId, StringComparison.Ordinal)
            ? bundle
            : bundle with { Manifest = bundle.Manifest with { SkillId = canonicalSkillId } };

        var scan = BundlePrivacyAndSafetyScanner.Scan(
            normalizedInput,
            requireSigned: false,
            requireFeatureFiles: false);
        if (!scan.Passed)
        {
            throw new InvalidOperationException($"SkillBundle '{normalizedInput.Manifest.SkillId}' failed safety scan: {string.Join("; ", scan.Findings)}");
        }

        var digest = SkillBundle.ComputeDigest(
            normalizedInput.Manifest,
            normalizedInput.CompiledHeads,
            normalizedInput.WeightBlobs,
            normalizedInput.Expertise,
            normalizedInput.Scripts,
            normalizedInput.FeatureFiles,
            normalizedInput.OwnerRules);
        var publishedAt = normalizedInput.Manifest.PublishedAt == DateTimeOffset.UnixEpoch
            ? (time ?? TimeProvider.System).GetUtcNow()
            : normalizedInput.Manifest.PublishedAt;
        var updatedManifest = normalizedInput.Manifest with
        {
            Sha256 = digest,
            PublishedAt = publishedAt,
            CompiledHeadCount = normalizedInput.CompiledHeads?.Length ?? 0,
            ZettelCount = normalizedInput.Expertise?.Zettels?.Length ?? 0,
            RuleCount = normalizedInput.Expertise?.Rules?.Length ?? 0,
            ScriptCount = normalizedInput.Scripts?.Length ?? 0,
            FeatureCount = normalizedInput.FeatureFiles?.Length ?? 0,
            OwnerRuleCount = normalizedInput.OwnerRules?.Length ?? normalizedInput.Manifest.OwnerRuleCount,
        };
        var normalizedBundle = normalizedInput with
        {
            Manifest = updatedManifest,
            Sha256 = digest,
        };

        var payloadBytes = System.Text.Json.JsonSerializer.SerializeToUtf8Bytes(normalizedBundle, MarketplaceContractsJson.Default.SkillBundle);
        if (payloadBytes.Length > SkillBundle.MaxBundleBytes)
        {
            throw new InvalidDataException($"SkillBundle '{updatedManifest.SkillId}' exceeds the {SkillBundle.MaxBundleBytes}-byte (20 MiB) limit.");
        }

        var normalizedWithSize = normalizedBundle with
        {
            Manifest = updatedManifest with { TotalSizeBytes = payloadBytes.LongLength },
        };
        var casHash = await Blobs.PutJsonAsync(normalizedWithSize, MarketplaceContractsJson.Default.SkillBundle).ConfigureAwait(true);
        var entry = new SkillIndexEntry(normalizedWithSize.Manifest, casHash, digest);

        var (existingSkills, existingExperiences, _) = NormalizePersistedCatalog(State.Skills, State.Experiences);
        var remaining = existingSkills
            .Where(item => !string.Equals(SkillIdentityMigration.NormalizeId(item.Manifest.SkillId), entry.Manifest.SkillId, StringComparison.OrdinalIgnoreCase))
            .ToList();
        remaining.Add(entry);
        SkillIndexEntry[] nextSkills = [.. remaining.OrderBy(item => item.Manifest.SkillId, StringComparer.OrdinalIgnoreCase)];
        ExperienceIndexEntry[] nextExperiences =
        [
            .. existingExperiences.Where(item =>
                !string.Equals(SkillIdentityMigration.NormalizeId(item.Manifest.ExperienceId), entry.Manifest.SkillId, StringComparison.OrdinalIgnoreCase)),
        ];

        await SaveState(State with { Skills = nextSkills, Experiences = nextExperiences });
    }

    // ICapabilityCatalog: the same metadata index and CAS blobs, addressed by capability identity. Publish stores the
    // payload (when provided) or keeps the CAS pointer the artifact already carries, then records the metadata entry.
    public async Task<CapabilityArtifact?> Resolve(string publisher, string slug, string? version, string? digest, CancellationToken ct = default)
    {
        var id = new CapabilityRef(publisher, slug);
        var listed = (State.Listings ?? []).FirstOrDefault(item =>
            string.Equals(item.Publisher, id.Publisher, StringComparison.OrdinalIgnoreCase)
            && string.Equals(item.Name, id.Slug, StringComparison.OrdinalIgnoreCase));
        if (listed is not null && (version is null || string.Equals(listed.Version, version, StringComparison.Ordinal)))
        {
            var listingDigest = listed.Package?.Digest ?? AppPublicationDigest.Of(new AppBundle(listed.Name, listed.Version, new AppManifest(listed.Title, listed.Description, [], [], [], Requires: listed.Requires), string.Empty, new()));
            if (digest is null || string.Equals(listingDigest, digest, StringComparison.OrdinalIgnoreCase))
            {
                var casHash = await Blobs.PutJsonAsync(listed, MarketplaceContractsJson.Default.MarketplaceListing, ct).ConfigureAwait(true);
                return new CapabilityArtifact(
                    id,
                    CapabilityKind.App,
                    listed.Version,
                    listingDigest,
                    casHash,
                    listed.Title,
                    listed.Description ?? string.Empty,
                    listed.Icon,
                    string.Empty,
                    CapabilityRequirements.Of(listed.Requires),
                    listed.Source,
                    Package: listed.Package);
            }
        }

        var experience = AllExperienceEntries().FirstOrDefault(item =>
            string.Equals(item.Manifest.ExperienceId, $"{id.Publisher}/{id.Slug}", StringComparison.OrdinalIgnoreCase)
            || string.Equals(CapabilityRef.Parse(item.Manifest.ExperienceId).Key, id.Key, StringComparison.OrdinalIgnoreCase));
        if (experience is not null
            && (version is null || string.Equals(experience.Manifest.Version, version, StringComparison.Ordinal))
            && (digest is null || string.Equals(experience.Digest, digest, StringComparison.OrdinalIgnoreCase)))
        {
            return CapabilityArtifact.OfExperience(
                new ExperienceBundle(experience.Manifest, [], [], []),
                experience.CasHash,
                experience.Digest);
        }

        var skill = AllSkillEntries().FirstOrDefault(item =>
            string.Equals(item.Manifest.SkillId, $"{id.Publisher}/{id.Slug}", StringComparison.OrdinalIgnoreCase)
            || string.Equals(CapabilityRef.Parse(item.Manifest.SkillId).Key, id.Key, StringComparison.OrdinalIgnoreCase));
        if (skill is not null
            && (version is null || string.Equals(skill.Manifest.Version, version, StringComparison.Ordinal))
            && (digest is null || string.Equals(skill.Digest, digest, StringComparison.OrdinalIgnoreCase)))
        {
            return CapabilityArtifact.OfSkill(
                new SkillBundle(skill.Manifest, [], [], null, [], [], new EvalCertificate(), string.Empty, skill.Digest),
                skill.CasHash,
                skill.Digest);
        }

        return null;
    }

    public Task<bool> IsPublished(string publisher, string slug, CancellationToken ct = default)
    {
        var key = $"{publisher}/{slug}";
        var exists = (State.Listings ?? []).Any(item =>
                string.Equals(item.Publisher, publisher, StringComparison.OrdinalIgnoreCase)
                && string.Equals(item.Name, slug, StringComparison.OrdinalIgnoreCase))
            || AllExperienceEntries().Any(item =>
                string.Equals(item.Manifest.ExperienceId, key, StringComparison.OrdinalIgnoreCase))
            || AllSkillEntries().Any(item =>
                string.Equals(item.Manifest.SkillId, key, StringComparison.OrdinalIgnoreCase));
        return Task.FromResult(exists);
    }

    public async Task<CapabilityArtifact> Publish(CapabilityArtifact artifact, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(artifact);
        var casHash = artifact.CasHash;
        if (string.IsNullOrWhiteSpace(casHash) && artifact.AppManifest is not null)
        {
            casHash = await Blobs.PutJsonAsync(artifact.AppManifest, MarketplaceContractsJson.Default.AppManifest, ct).ConfigureAwait(true);
        }

        if (artifact.Kind == CapabilityKind.Experience && artifact.ExperienceManifest is not null)
        {
            var manifest = artifact.ExperienceManifest;
            var entry = new ExperienceIndexEntry(manifest, string.IsNullOrWhiteSpace(casHash) ? artifact.Digest : casHash, artifact.Digest);
            var remaining = (State.Experiences ?? [])
                .Where(item => !string.Equals(item.Manifest.ExperienceId, manifest.ExperienceId, StringComparison.OrdinalIgnoreCase))
                .ToList();
            remaining.Add(entry);
            await SaveState(State with { Experiences = [.. remaining.OrderBy(item => item.Manifest.ExperienceId, StringComparer.OrdinalIgnoreCase)] });
            return artifact with { CasHash = entry.CasHash };
        }

        if (artifact.Kind == CapabilityKind.Skill && artifact.SkillManifest is not null)
        {
            var manifest = artifact.SkillManifest;
            var entry = new SkillIndexEntry(manifest, string.IsNullOrWhiteSpace(casHash) ? artifact.Digest : casHash, artifact.Digest);
            var remaining = (State.Skills ?? [])
                .Where(item => !string.Equals(item.Manifest.SkillId, manifest.SkillId, StringComparison.OrdinalIgnoreCase))
                .ToList();
            remaining.Add(entry);
            await SaveState(State with { Skills = [.. remaining.OrderBy(item => item.Manifest.SkillId, StringComparer.OrdinalIgnoreCase)] });
            return artifact with { CasHash = entry.CasHash };
        }

        var listing = new MarketplaceListing(
            artifact.Id.Publisher,
            artifact.Source ?? new AppSource.Shipped(),
            artifact.Id.Slug,
            artifact.Title,
            artifact.Description,
            artifact.Version,
            artifact.Icon,
            artifact.Requirements.ToAppRequirements(),
            artifact.Package);
        await Upsert(listing);
        return artifact with { CasHash = casHash ?? string.Empty };
    }

    private Caller EnsureAuthenticatedCaller(string action)
    {
        var caller = CurrentCaller
            ?? throw new UnauthorizedAccessException($"Caller authentication is required to {action} Experiences.");
        if (caller.Actor is Actor.Kernel or Actor.Module)
        {
            return caller;
        }

        if (caller.Actor is not Actor.Person person
            || string.IsNullOrWhiteSpace(person.Account)
            || string.IsNullOrWhiteSpace(caller.Brain.Value))
        {
            throw new UnauthorizedAccessException($"Caller may not {action} Experiences.");
        }

        return caller;
    }

    private async Task EnsureExperienceWriteAuthorizedAsync(string publisher, string experienceId, string action)
    {
        var caller = EnsureAuthenticatedCaller(action);
        if (caller.Actor is Actor.Kernel or Actor.Module)
        {
            return;
        }

        if (await IsReservedPublisherAsync(publisher))
        {
            throw new UnauthorizedAccessException($"{publisher} is a reserved publisher; only the platform kernel or module may {action} its Experiences.");
        }

        if (experienceId.Trim().IndexOf('/') is > 0 and var slash
            && await IsReservedPublisherAsync(experienceId.Trim()[..slash]))
        {
            throw new UnauthorizedAccessException($"Experience '{experienceId}' targets a reserved publisher; only the platform kernel or module may {action} it.");
        }

        if (caller.Actor is not Actor.Person person
            || !OwnsPublisher(person, caller.Brain.Value, publisher))
        {
            var account = (caller.Actor as Actor.Person)?.Account ?? string.Empty;
            throw new UnauthorizedAccessException($"Caller '{account}' may not {action} Experiences under publisher '{publisher}'.");
        }
    }

    private async Task<bool> IsReservedPublisherAsync(string publisher)
    {
        var normalized = publisher.Trim().TrimStart('@');
        if (string.Equals(normalized, "into-chat", StringComparison.OrdinalIgnoreCase)
            || string.Equals(normalized, "intochat", StringComparison.OrdinalIgnoreCase)
            || string.Equals(normalized, ShippedApps.Publisher, StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        return catalog is not null
            && (await catalog.IsOwner(publisher) || await catalog.IsOwner(normalized));
    }

    private bool OwnsPublisher(Actor.Person person, string callerBrainId, string publisher)
    {
        if (string.IsNullOrWhiteSpace(person.Account) || string.IsNullOrWhiteSpace(callerBrainId))
        {
            return false;
        }

        var normalized = publisher.Trim().TrimStart('@');
        if (string.IsNullOrWhiteSpace(normalized))
        {
            return false;
        }

        if (string.Equals(person.Account, normalized, StringComparison.OrdinalIgnoreCase)
            || string.Equals(person.Principal, normalized, StringComparison.OrdinalIgnoreCase)
            || string.Equals(callerBrainId, normalized, StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        return (State.PublicProfiles ?? []).Any(p =>
            string.Equals(p.Handle, normalized, StringComparison.OrdinalIgnoreCase)
            && string.Equals(p.BrainId, callerBrainId, StringComparison.Ordinal));
    }

    public Task<PublicProfileMetadata?> ReadPublicProfile(string handle)
    {
        if (string.IsNullOrWhiteSpace(handle))
        {
            return Task.FromResult<PublicProfileMetadata?>(null);
        }

        var normalized = handle.Trim().TrimStart('@').ToLowerInvariant();
        var profile = (State.PublicProfiles ?? []).FirstOrDefault(p =>
            string.Equals(p.Handle, normalized, StringComparison.OrdinalIgnoreCase));

        var publishedExperiences = AllExperienceEntries()
            .Select(static e => e.Manifest)
            .Where(m => m.IsPublic && string.Equals(m.Publisher, normalized, StringComparison.OrdinalIgnoreCase))
            .OrderBy(static m => m.Title, StringComparer.OrdinalIgnoreCase)
            .ToArray();

        if (profile is null)
        {
            return Task.FromResult<PublicProfileMetadata?>(publishedExperiences.Length > 0
                ? new PublicProfileMetadata(normalized, string.Empty, normalized, string.Empty, string.Empty, publishedExperiences)
                : null);
        }

        var merged = publishedExperiences.Length > 0
            ? profile with { PublishedExperiences = publishedExperiences }
            : profile;
        return Task.FromResult<PublicProfileMetadata?>(merged);
    }

    public Task<PublicProfileMetadata[]> SearchPublicProfiles(string prefix, int take = 10)
    {
        var normalized = (prefix ?? string.Empty).Trim().TrimStart('@').ToLowerInvariant();
        if (normalized.Length == 0)
        {
            return Task.FromResult(Array.Empty<PublicProfileMetadata>());
        }

        var limit = Math.Clamp(take, 1, 25);
        var matches = (State.PublicProfiles ?? [])
            .Where(p => p.Handle.StartsWith(normalized, StringComparison.OrdinalIgnoreCase))
            .OrderBy(static p => p.Handle, StringComparer.OrdinalIgnoreCase)
            .Take(limit)
            .ToArray();
        return Task.FromResult<PublicProfileMetadata[]>(matches);
    }

    public async Task UpsertPublicProfile(PublicProfileMetadata profile)
    {
        ArgumentNullException.ThrowIfNull(profile);
        ArgumentException.ThrowIfNullOrWhiteSpace(profile.Handle);
        ArgumentException.ThrowIfNullOrWhiteSpace(profile.BrainId);

        var normalizedHandle = profile.Handle.Trim().TrimStart('@').ToLowerInvariant();
        ArgumentException.ThrowIfNullOrWhiteSpace(normalizedHandle);

        if (await IsReservedPublisherAsync(normalizedHandle))
        {
            throw new UnauthorizedAccessException($"Handle '@{normalizedHandle}' is reserved and cannot be claimed as a public profile.");
        }

        var caller = CurrentCaller
            ?? throw new UnauthorizedAccessException("Caller authentication is required to publish public profile metadata.");

        if (caller.Actor is not Actor.Kernel and not Actor.Module)
        {
            if (caller.Actor is not Actor.Person person
                || string.IsNullOrWhiteSpace(person.Account)
                || string.IsNullOrWhiteSpace(caller.Brain.Value)
                || !string.Equals(caller.Brain.Value, profile.BrainId, StringComparison.Ordinal))
            {
                throw new UnauthorizedAccessException($"Caller from brain '{caller.Brain.Value}' may not publish public profile metadata for brain '{profile.BrainId}'.");
            }
        }

        var existingForHandle = (State.PublicProfiles ?? []).FirstOrDefault(p =>
            string.Equals(p.Handle, normalizedHandle, StringComparison.OrdinalIgnoreCase));
        if (existingForHandle is not null
            && !string.Equals(existingForHandle.BrainId, profile.BrainId, StringComparison.Ordinal))
        {
            throw new UnauthorizedAccessException($"Handle '@{normalizedHandle}' is already claimed by another brain.");
        }

        var clean = profile with
        {
            Handle = normalizedHandle,
            DisplayName = string.IsNullOrWhiteSpace(profile.DisplayName) ? normalizedHandle : profile.DisplayName.Trim(),
            Bio = profile.Bio ?? string.Empty,
            AvatarUrl = profile.AvatarUrl ?? string.Empty,
            PublishedExperiences = profile.PublishedExperiences ?? [],
        };

        var remaining = (State.PublicProfiles ?? [])
            .Where(p => !string.Equals(p.Handle, normalizedHandle, StringComparison.OrdinalIgnoreCase)
                && !string.Equals(p.BrainId, clean.BrainId, StringComparison.Ordinal))
            .ToList();
        remaining.Add(clean);
        PublicProfileMetadata[] nextProfiles = [.. remaining.OrderBy(static p => p.Handle, StringComparer.OrdinalIgnoreCase)];

        await SaveState(State with { PublicProfiles = nextProfiles });
    }

    private static (SkillIndexEntry[] Skills, ExperienceIndexEntry[] Experiences, bool Changed) NormalizePersistedCatalog(
        SkillIndexEntry[]? rawSkills,
        ExperienceIndexEntry[]? rawExperiences)
    {
        var anyChanged = false;
        var skillMap = new Dictionary<string, SkillIndexEntry>(StringComparer.OrdinalIgnoreCase);
        foreach (var item in rawSkills ?? [])
        {
            if (item?.Manifest?.SkillId is not { Length: > 0 } rawId)
            {
                anyChanged = true;
                continue;
            }

            var migrated = SkillIdentityMigration.TryMigrateLegacyId(rawId, out var canonicalId);
            var normalized = migrated
                ? item with { Manifest = item.Manifest with { SkillId = canonicalId } }
                : item;
            if (migrated)
            {
                anyChanged = true;
            }

            if (skillMap.ContainsKey(canonicalId))
            {
                anyChanged = true;
            }

            skillMap[canonicalId] = normalized;
        }

        var expMap = new Dictionary<string, ExperienceIndexEntry>(StringComparer.OrdinalIgnoreCase);
        foreach (var item in rawExperiences ?? [])
        {
            if (item?.Manifest?.ExperienceId is not { Length: > 0 } rawId)
            {
                anyChanged = true;
                continue;
            }

            var migrated = SkillIdentityMigration.TryMigrateLegacyId(rawId, out var canonicalId);
            var normalized = migrated
                ? item with { Manifest = item.Manifest with { ExperienceId = canonicalId } }
                : item;
            if (migrated)
            {
                anyChanged = true;
            }

            if (expMap.ContainsKey(canonicalId))
            {
                anyChanged = true;
            }

            expMap[canonicalId] = normalized;
        }

        var nextSkills = skillMap.Values.OrderBy(static s => s.Manifest.SkillId, StringComparer.OrdinalIgnoreCase).ToArray();
        var nextExperiences = expMap.Values.OrderBy(static e => e.Manifest.ExperienceId, StringComparer.OrdinalIgnoreCase).ToArray();
        var changed = anyChanged
            || nextSkills.Length != (rawSkills?.Length ?? 0)
            || nextExperiences.Length != (rawExperiences?.Length ?? 0);
        return (nextSkills, nextExperiences, changed);
    }

    private static SkillIndexEntry ProjectExperienceEntryToSkill(ExperienceIndexEntry exp, string canonicalId)
    {
        var m = exp.Manifest;
        var canonicalRef = CapabilityRef.Parse(canonicalId);
        var skillManifest = new SkillManifest(
            SkillId: canonicalId,
            Publisher: canonicalRef.Publisher,
            Version: m.Version,
            Title: m.Title,
            Summary: m.Summary,
            Icon: m.Icon,
            Category: string.IsNullOrWhiteSpace(m.Category) ? "Skill" : m.Category,
            RequiredEntityContracts: m.RequiredContracts ?? [],
            CompiledHeadCount: 0,
            ZettelCount: 0,
            RuleCount: 0,
            ScriptCount: m.ScriptCount,
            FeatureCount: m.FeatureCount,
            TotalSizeBytes: 0L,
            Sha256: exp.Digest,
            PublishedAt: m.PublishedAt ?? DateTimeOffset.UnixEpoch,
            ScreenAppKeys: m.ScreenAppKeys is { Length: > 0 } ? m.ScreenAppKeys : null,
            OwnerRuleCount: m.OwnerRuleCount);
        return new SkillIndexEntry(skillManifest, exp.CasHash, exp.Digest);
    }

    private static SkillBundle ProjectExperienceBundleToSkill(ExperienceBundle exp, string canonicalId)
    {
        var m = exp.Manifest;
        var canonicalRef = CapabilityRef.Parse(canonicalId);
        var manifest = new SkillManifest(
            SkillId: canonicalId,
            Publisher: canonicalRef.Publisher,
            Version: m.Version,
            Title: m.Title,
            Summary: m.Summary,
            Icon: m.Icon,
            Category: string.IsNullOrWhiteSpace(m.Category) ? "Skill" : m.Category,
            RequiredEntityContracts: m.RequiredContracts ?? [],
            CompiledHeadCount: 0,
            ZettelCount: exp.Expertise?.Zettels?.Length ?? 0,
            RuleCount: exp.Expertise?.Rules?.Length ?? 0,
            ScriptCount: exp.Scripts?.Length ?? 0,
            FeatureCount: exp.FeatureFiles?.Length ?? 0,
            TotalSizeBytes: 0L,
            Sha256: string.Empty,
            PublishedAt: m.PublishedAt ?? DateTimeOffset.UnixEpoch,
            ScreenAppKeys: m.ScreenAppKeys is { Length: > 0 } ? m.ScreenAppKeys : null,
            OwnerRuleCount: exp.OwnerRules?.Length ?? 0);
        var digest = SkillBundle.ComputeDigest(manifest, [], [], exp.Expertise, exp.Scripts, exp.FeatureFiles, exp.OwnerRules);
        return new SkillBundle(
            Manifest: manifest with { Sha256 = digest },
            CompiledHeads: [],
            WeightBlobs: [],
            Expertise: exp.Expertise,
            Scripts: exp.Scripts ?? [],
            FeatureFiles: exp.FeatureFiles ?? [],
            EvalCertificate: new EvalCertificate(digest, 1, 1.0, 0.5, 0.5, 0.0, 0, exp.FeatureFiles?.Length ?? 0, exp.FeatureFiles?.Length ?? 0, manifest.PublishedAt, string.Empty, string.Empty),
            PublisherSignatureBase64: string.Empty,
            Sha256: digest,
            OwnerRules: exp.OwnerRules is { Length: > 0 } ? exp.OwnerRules : null);
    }

    private static ExperienceBundle ProjectSkillToExperience(SkillBundle skill)
    {
        var m = skill.Manifest;
        var manifest = new ExperienceManifest(
            ExperienceId: m.SkillId,
            Publisher: m.Publisher,
            Version: m.Version,
            Title: m.Title,
            Summary: m.Summary,
            Icon: m.Icon,
            Category: m.Category,
            ScreenAppKeys: m.ScreenAppKeys ?? [],
            RequiredContracts: m.RequiredEntityContracts ?? [],
            Sha256: string.Empty,
            ScriptCount: skill.Scripts?.Length ?? 0,
            FeatureCount: skill.FeatureFiles?.Length ?? 0,
            OwnerRuleCount: skill.OwnerRules?.Length ?? 0,
            IsPublic: true,
            PublishedAt: m.PublishedAt);
        return new ExperienceBundle(
            manifest,
            skill.Scripts ?? [],
            skill.FeatureFiles ?? [],
            skill.OwnerRules ?? [],
            skill.Expertise).WithComputedDigest();
    }

    internal static string? OwnerKey(MarketplaceListing listing)
        => CatalogEntry.ResolveOwnerKey(listing);
}
