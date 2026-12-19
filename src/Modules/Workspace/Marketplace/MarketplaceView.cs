using DigitalBrain;
using DigitalBrain.Access;
using DigitalBrain.Neurons;
using DigitalBrain.State;
using IntoChat.OS.Host.Primitives;
using IntoChat.OS.Modules.Apps.Installations;
using Microsoft.Extensions.DependencyInjection;
using Orleans;

namespace IntoChat.OS.Modules.Apps;

public sealed class MarketplaceView(IServiceProvider services, FeatureCatalog catalog)
{
    public async Task<IReadOnlyList<MarketplaceListing>> List(CancellationToken ct)
        => [.. await catalog.Listings().ConfigureAwait(true), .. await ReadAsync(static mp => mp.List(), [], ct).ConfigureAwait(true)];

    public async Task<MarketplaceListing?> Read(string publisher, string name, CancellationToken ct)
        => (await catalog.Listings().ConfigureAwait(true)).FirstOrDefault(l => l.Publisher == publisher && l.Name == name)
           ?? await ReadAsync(mp => mp.Read(publisher, name), null, ct).ConfigureAwait(true);

    public async Task<IReadOnlyList<ExperienceManifest>> ListExperiences(CancellationToken ct)
    {
        var byId = new Dictionary<string, ExperienceManifest>(StringComparer.OrdinalIgnoreCase);
        foreach (var m in await ReadAsync(static mp => mp.ListExperiences(), [], ct).ConfigureAwait(true))
        {
            if (string.IsNullOrWhiteSpace(m.ExperienceId)) { continue; }
            var c = SkillIdentityMigration.NormalizeId(m.ExperienceId);
            byId[c] = m with { ExperienceId = c };
        }
        return [.. byId.Values.OrderBy(static m => m.ExperienceId, StringComparer.OrdinalIgnoreCase)];
    }

    public async Task<ExperienceBundle?> ReadExperience(string experienceId, CancellationToken ct)
    {
        var canonical = SkillIdentityMigration.NormalizeId(experienceId);
        if (await ReadAsync(mp => mp.ReadExperience(canonical), null, ct).ConfigureAwait(true) is { } found) { return found; }
        var skill = await ReadSkill(canonical, ct).ConfigureAwait(true);
        return skill is null ? null : MarketplaceProjectionHelpers.ProjectSkillToExperience(skill);
    }

    public async Task<IReadOnlyList<SkillManifest>> ListSkills(CancellationToken ct)
    {
        var byId = new Dictionary<string, SkillManifest>(StringComparer.OrdinalIgnoreCase);
        foreach (var reg in services.GetServices<ShippedSkillRegistration>())
        {
            if (reg?.Bundle?.Manifest is { SkillId.Length: > 0 } m)
            {
                var c = SkillIdentityMigration.NormalizeId(m.SkillId);
                byId[c] = m with { SkillId = c };
            }
        }
        foreach (var m in await ReadAsync(static mp => mp.ListSkills(), [], ct).ConfigureAwait(true))
        {
            if (string.IsNullOrWhiteSpace(m.SkillId)) { continue; }
            var c = SkillIdentityMigration.NormalizeId(m.SkillId);
            byId[c] = m with { SkillId = c };
        }
        return [.. byId.Values.OrderBy(static m => m.SkillId, StringComparer.OrdinalIgnoreCase)];
    }

    public async Task<SkillBundle?> ReadSkill(string skillId, CancellationToken ct)
    {
        var canonical = SkillIdentityMigration.NormalizeId(skillId);
        return await ReadAsync(mp => mp.ReadSkill(canonical), null, ct).ConfigureAwait(true)
               ?? services.GetServices<ShippedSkillRegistration>().Select(static r => r.Bundle)
                   .FirstOrDefault(b => string.Equals(SkillIdentityMigration.NormalizeId(b.Manifest.SkillId), canonical, StringComparison.OrdinalIgnoreCase));
    }

    public async Task<bool> IsPublished(string publisher, string slug, CancellationToken ct)
        => await Read(publisher, slug, ct).ConfigureAwait(true) is not null
           || await ReadExperience($"{publisher}/{slug}", ct).ConfigureAwait(true) is not null
           || await ReadSkill($"{publisher}/{slug}", ct).ConfigureAwait(true) is not null;

    public async Task<AppBundle?> ReadBundle(MarketplaceListing listing, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(listing);
        if (listing.Source is AppSource.Shipped) { return await catalog.Find(listing.Publisher, listing.Name).WaitAsync(ct).ConfigureAwait(true); }
        if (listing.Source is AppSource.Brain published && published.Scope() is { } scope && services.GetService<INeuronProxies>() is { } proxies)
        {
            return await proxies.Get<IApp>(IntoChat.OS.Host.Primitives.AppRef.Of(new BrainId(scope), listing.Name).Neuron).ExportPublished().WaitAsync(ct).ConfigureAwait(true);
        }
        return null;
    }

    public Task UpsertListing(MarketplaceListing listing, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(listing);
        return WriteAsync(mp => mp.Upsert(listing), ct);
    }

    public async Task<string> UpsertExperienceMetadata(ExperienceManifest manifest, string casHash, string digest, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(manifest);
        ArgumentException.ThrowIfNullOrWhiteSpace(manifest.ExperienceId);
        var payload = await Store.GetJsonAsync(casHash, MarketplaceContractsJson.Default.ExperienceBundle, ct).ConfigureAwait(true);
        var bundle = payload ?? new ExperienceBundle(manifest with { Sha256 = digest }, [], [], []);
        await WriteAsync(mp => mp.UpsertExperience(bundle with { Manifest = manifest with { Sha256 = digest } }), ct).ConfigureAwait(true);
        return casHash;
    }

    public async Task<string> UpsertSkillMetadata(SkillManifest manifest, string casHash, string digest, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(manifest);
        ArgumentException.ThrowIfNullOrWhiteSpace(manifest.SkillId);
        var payload = await Store.GetJsonAsync(casHash, MarketplaceContractsJson.Default.SkillBundle, ct).ConfigureAwait(true);
        var bundle = payload ?? new SkillBundle(manifest with { Sha256 = digest }, [], [], null, [], [], new EvalCertificate(), string.Empty, digest);
        await WriteAsync(mp => mp.UpsertSkill(bundle with { Manifest = manifest with { Sha256 = digest }, Sha256 = digest }), ct).ConfigureAwait(true);
        return casHash;
    }

    private MarketplaceBlobStore Store => new(services.GetService<IBrainCasStore>());

    private async Task WriteAsync(Func<IMarketplace, Task> write, CancellationToken ct)
    {
        if (services.GetService<IGrainFactory>() is { } grains) { await write(grains.GetGrain<IMarketplace>(IMarketplace.Key)).WaitAsync(ct).ConfigureAwait(true); return; }
        if (services.GetService<INeuronProxies>() is not { } proxies) { return; }
        using var scope = AmbientScope();
        await write(proxies.Get<IMarketplace>(new NeuronId(new BrainId("system"), "apps.marketplace", "main"))).WaitAsync(ct).ConfigureAwait(true);
    }

    private async Task<T> ReadAsync<T>(Func<IMarketplace, Task<T>> query, T fallback, CancellationToken ct)
    {
        if (services.GetService<IGrainFactory>() is { } grains) { return await query(grains.GetGrain<IMarketplace>(IMarketplace.Key)).WaitAsync(ct).ConfigureAwait(true); }
        if (services.GetService<INeuronProxies>() is not { } proxies) { return fallback; }
        using var scope = AmbientScope();
        return await query(proxies.Get<IMarketplace>(new NeuronId(new BrainId("system"), "apps.marketplace", "main"))).WaitAsync(ct).ConfigureAwait(true);
    }

    private IDisposable? AmbientScope()
    {
        var ambient = services.GetService<ICallerAmbient>();
        var edge = services.GetService<EdgeAuthority>();
        return ambient?.Current is null && edge is not null ? edge.Enter(edge.Module("apps", new BrainId("system"))) : null;
    }
}
