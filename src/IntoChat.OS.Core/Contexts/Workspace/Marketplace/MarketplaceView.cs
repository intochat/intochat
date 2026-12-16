using DigitalBrain;
using DigitalBrain.Access;
using DigitalBrain.Neurons;
using Microsoft.Extensions.DependencyInjection;
using Orleans;

namespace IntoChat.OS.Modules.Apps;

// The Marketplace as a person browses it: the shipped catalog, then what people published.
// The IMarketplace grain holds only the people's listing metadata and experience manifest index (payloads in CAS).
public sealed class MarketplaceView(IServiceProvider services, FeatureCatalog catalog)
{
    public async Task<IReadOnlyList<MarketplaceListing>> List(CancellationToken ct)
    {
        var people = await ReadAsync(static mp => mp.List(), [], ct);
        return [.. await Shipped(), .. people];
    }

    public async Task<MarketplaceListing?> Read(string publisher, string name, CancellationToken ct)
    {
        if ((await Shipped()).FirstOrDefault(listing => listing.Publisher == publisher && listing.Name == name) is { } shipped)
        {
            return shipped;
        }
        return await ReadAsync(mp => mp.Read(publisher, name), null, ct);
    }

    public async Task<IReadOnlyList<ExperienceManifest>> ListExperiences(CancellationToken ct)
    {
        var listed = await ReadAsync(static mp => mp.ListExperiences(), [], ct);

        var byId = new Dictionary<string, ExperienceManifest>(StringComparer.OrdinalIgnoreCase);
        foreach (var m in listed)
        {
            if (!string.IsNullOrWhiteSpace(m.ExperienceId))
            {
                var canonical = IntoChat.OS.Modules.Apps.Installations.SkillIdentityMigration.NormalizeId(m.ExperienceId);
                byId[canonical] = m with { ExperienceId = canonical };
            }
        }
        return [.. byId.Values.OrderBy(static m => m.ExperienceId, StringComparer.OrdinalIgnoreCase)];
    }

    public async Task<ExperienceBundle?> ReadExperience(string experienceId, CancellationToken ct)
    {
        var canonical = IntoChat.OS.Modules.Apps.Installations.SkillIdentityMigration.NormalizeId(experienceId);
        var found = await ReadAsync(mp => mp.ReadExperience(canonical), null, ct);
        if (found is not null)
        {
            return found;
        }

        var skill = await ReadSkill(canonical, ct);
        if (skill is null)
        {
            return null;
        }

        var m = skill.Manifest;
        return new ExperienceBundle(
            new ExperienceManifest(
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
                PublishedAt: m.PublishedAt),
            skill.Scripts ?? [],
            skill.FeatureFiles ?? [],
            skill.OwnerRules ?? [],
            skill.Expertise).WithComputedDigest();
    }

    public async Task<IReadOnlyList<SkillManifest>> ListSkills(CancellationToken ct)
    {
        var listed = await ReadAsync(static mp => mp.ListSkills(), [], ct);
        var byId = new Dictionary<string, SkillManifest>(StringComparer.OrdinalIgnoreCase);
        foreach (var reg in services.GetServices<ShippedSkillRegistration>())
        {
            if (reg?.Bundle?.Manifest is { SkillId.Length: > 0 } m)
            {
                var canonical = IntoChat.OS.Modules.Apps.Installations.SkillIdentityMigration.NormalizeId(m.SkillId);
                byId[canonical] = m with { SkillId = canonical };
            }
        }

        foreach (var m in listed)
        {
            if (!string.IsNullOrWhiteSpace(m.SkillId))
            {
                var canonical = IntoChat.OS.Modules.Apps.Installations.SkillIdentityMigration.NormalizeId(m.SkillId);
                byId[canonical] = m with { SkillId = canonical };
            }
        }

        return [.. byId.Values.OrderBy(static m => m.SkillId, StringComparer.OrdinalIgnoreCase)];
    }

    public async Task<SkillBundle?> ReadSkill(string skillId, CancellationToken ct)
    {
        var canonical = IntoChat.OS.Modules.Apps.Installations.SkillIdentityMigration.NormalizeId(skillId);
        var found = await ReadAsync(mp => mp.ReadSkill(canonical), null, ct);
        if (found is not null)
        {
            return found;
        }

        return services.GetServices<ShippedSkillRegistration>()
            .Select(static r => r.Bundle)
            .FirstOrDefault(b => string.Equals(
                IntoChat.OS.Modules.Apps.Installations.SkillIdentityMigration.NormalizeId(b.Manifest.SkillId),
                canonical,
                StringComparison.OrdinalIgnoreCase));
    }

    public async Task<bool> IsPublished(string publisher, string slug, CancellationToken ct)
        => await Read(publisher, slug, ct) is not null
            || await ReadExperience($"{publisher}/{slug}", ct) is not null
            || await ReadSkill($"{publisher}/{slug}", ct) is not null;

    public async Task<AppBundle?> ReadBundle(MarketplaceListing listing, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(listing);
        if (listing.Source is AppSource.Shipped)
        {
            return await catalog.Find(listing.Publisher, listing.Name).WaitAsync(ct);
        }

        if (listing.Source is AppSource.Brain published && published.Scope() is { } scope
            && services.GetService<INeuronProxies>() is { } proxies)
        {
            var app = IntoChat.OS.Host.Primitives.AppRef.Of(new BrainId(scope), listing.Name);
            return await proxies.Get<IApp>(app.Neuron).ExportPublished().WaitAsync(ct);
        }

        return null;
    }

    public async Task UpsertListing(MarketplaceListing listing, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(listing);
        await WriteAsync(mp => mp.Upsert(listing), ct);
    }

    public async Task<string> UpsertExperienceMetadata(ExperienceManifest manifest, string casHash, string digest, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(manifest);
        ArgumentException.ThrowIfNullOrWhiteSpace(manifest.ExperienceId);
        // Written through the grain's own UpsertExperience so its authorization and digest rules apply; the payload stays in
        // the content store under casHash, never in the grain's state.
        var payload = await Store.GetJsonAsync(casHash, MarketplaceContractsJson.Default.ExperienceBundle, ct).ConfigureAwait(true);
        var bundle = payload ?? new ExperienceBundle(manifest with { Sha256 = digest }, [], [], []);
        await WriteAsync(mp => mp.UpsertExperience(bundle with { Manifest = manifest with { Sha256 = digest } }), ct);
        return casHash;
    }

    public async Task<string> UpsertSkillMetadata(SkillManifest manifest, string casHash, string digest, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(manifest);
        ArgumentException.ThrowIfNullOrWhiteSpace(manifest.SkillId);
        var payload = await Store.GetJsonAsync(casHash, MarketplaceContractsJson.Default.SkillBundle, ct).ConfigureAwait(true);
        var bundle = payload ?? new SkillBundle(manifest with { Sha256 = digest }, [], [], null, [], [], new EvalCertificate(), string.Empty, digest);
        await WriteAsync(mp => mp.UpsertSkill(bundle with { Manifest = manifest with { Sha256 = digest }, Sha256 = digest }), ct);
        return casHash;
    }

    private MarketplaceBlobStore Store => new(services.GetService<DigitalBrain.State.IBrainCasStore>());

    private async Task WriteAsync(Func<IMarketplace, Task> write, CancellationToken ct)
    {
        if (services.GetService<IGrainFactory>() is { } grains)
        {
            await write(grains.GetGrain<IMarketplace>(IMarketplace.Key)).WaitAsync(ct);
            return;
        }

        if (services.GetService<INeuronProxies>() is not { } proxies)
        {
            return;
        }

        var mp = proxies.Get<IMarketplace>(new NeuronId(new BrainId("system"), "apps.marketplace", "main"));
        var ambient = services.GetService<ICallerAmbient>();
        var edge = services.GetService<EdgeAuthority>();
        using var scope = ambient?.Current is null && edge is not null
            ? edge.Enter(edge.Module("apps", new BrainId("system")))
            : null;
        await write(mp).WaitAsync(ct);
    }

    private async Task<T> ReadAsync<T>(Func<IMarketplace, Task<T>> query, T fallback, CancellationToken ct)
    {
        if (services.GetService<IGrainFactory>() is { } grains)
        {
            return await query(grains.GetGrain<IMarketplace>(IMarketplace.Key)).WaitAsync(ct);
        }

        if (services.GetService<INeuronProxies>() is not { } proxies)
        {
            return fallback;
        }

        var mp = proxies.Get<IMarketplace>(new NeuronId(new BrainId("system"), "apps.marketplace", "main"));
        var ambient = services.GetService<ICallerAmbient>();
        var edge = services.GetService<EdgeAuthority>();
        using var scope = ambient?.Current is null && edge is not null
            ? edge.Enter(edge.Module("apps", new BrainId("system")))
            : null;
        return await query(mp).WaitAsync(ct);
    }

    private Task<IReadOnlyList<MarketplaceListing>> Shipped()
        => catalog.Listings();
}
