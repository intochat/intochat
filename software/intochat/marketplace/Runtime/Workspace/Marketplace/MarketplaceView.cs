using IntoChat.Access;
using IntoChat.Apps.Marketplace;
using IntoChat.State;
using Microsoft.Extensions.DependencyInjection;

namespace IntoChat.Modules.Apps;

public sealed class MarketplaceView(IServiceProvider services, FeatureCatalog catalog)
{
    public async Task<IReadOnlyList<MarketplaceListing>> List(CancellationToken ct)
        => [.. await catalog.Listings().ConfigureAwait(true), .. await ReadAsync(static mp => mp.List(), [], ct).ConfigureAwait(true)];

    public async Task<MarketplaceListing?> Read(string publisher, string name, CancellationToken ct)
        => (await catalog.Listings().ConfigureAwait(true)).FirstOrDefault(l => l.Publisher == publisher && l.Name == name)
           ?? await ReadAsync(mp => mp.Read(publisher, name), null, ct).ConfigureAwait(true);

    public async Task<IReadOnlyList<SoftwareSkillManifest>> ListSkills(CancellationToken ct)
    {
        var byId = new Dictionary<string, SoftwareSkillManifest>(StringComparer.OrdinalIgnoreCase);
        foreach (var reg in services.GetServices<BuiltInSkillRegistration>())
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

    public async Task<SoftwareSkillPackage?> ReadSkill(string skillId, CancellationToken ct)
    {
        var canonical = SkillIdentityMigration.NormalizeId(skillId);
        return await ReadAsync(mp => mp.ReadSkill(canonical), null, ct).ConfigureAwait(true)
               ?? services.GetServices<BuiltInSkillRegistration>().Select(static r => r.Bundle)
                   .FirstOrDefault(b => string.Equals(SkillIdentityMigration.NormalizeId(b.Manifest.SkillId), canonical, StringComparison.OrdinalIgnoreCase));
    }

    public async Task<bool> IsPublished(string publisher, string slug, CancellationToken ct)
        => await Read(publisher, slug, ct).ConfigureAwait(true) is not null
           || await ReadSkill($"{publisher}/{slug}", ct).ConfigureAwait(true) is not null;

    public async Task<SoftwareAppPackage?> ReadBundle(MarketplaceListing listing, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(listing);
        if (listing.Source is AppSource.Shipped) { return await catalog.Find(listing.Publisher, listing.Name).WaitAsync(ct).ConfigureAwait(true); }
        if (listing.Source is AppSource.Brain published && published.Scope() is { } scope && services.GetService<INeuronProxies>() is { } proxies)
        {
            return await proxies.Get<IApp>(IntoChat.Host.Primitives.AppRef.Of(new BrainId(scope), listing.Name).Neuron).ExportPublished().WaitAsync(ct).ConfigureAwait(true);
        }
        return null;
    }

    public Task UpsertListing(MarketplaceListing listing, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(listing);
        return WriteAsync(mp => mp.Upsert(listing), ct);
    }

    public async Task<string> UpsertSkillMetadata(SoftwareSkillManifest manifest, string casHash, string digest, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(manifest);
        ArgumentException.ThrowIfNullOrWhiteSpace(manifest.SkillId);
        var payload = await Store.GetJsonAsync(casHash, MarketplaceContractsJson.Default.SoftwareSkillPackage, ct).ConfigureAwait(true);
        var bundle = payload ?? new SoftwareSkillPackage(manifest with { Sha256 = digest }, [], [], null, [], [], new EvalCertificate(), string.Empty, digest);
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
        var edge = services.GetService<CallerAuthority>();
        return ambient?.Current is null && edge is not null ? edge.Enter(edge.Module("apps", new BrainId("system"))) : null;
    }
}
