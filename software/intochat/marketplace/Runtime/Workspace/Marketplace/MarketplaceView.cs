using IntoChat.Software.Marketplace.Contracts.Marketplace;
using IntoChat.Software.Marketplace.Runtime.Workspace.Features;
using IntoChat.Sdk.Sandbox.Apps;
using IntoChat.Sdk.Sandbox.Marketplace;
using IntoChat.Access;
using IntoChat.Sdk.Identity;
using IntoChat.Sdk.Identity.Access;
using IntoChat.Sdk.Identity.Friends;
using IntoChat.Software.Marketplace.Runtime.Workspace.Marketplace;
using Microsoft.Extensions.DependencyInjection;

namespace IntoChat.Software.Marketplace.Runtime.Workspace.Marketplace;

internal sealed class MarketplaceView(
    FeatureCatalog catalog,
    IEnumerable<BuiltInSkillRegistration>? builtInSkills = null,
    IGrainFactory? grainFactory = null,
    INeuronProxies? proxies = null,
    ICallerAmbient? callerAmbient = null,
    CallerAuthority? callerAuthority = null)
{
    public async Task<IReadOnlyList<MarketplaceListing>> List(CancellationToken ct)
        => [.. await catalog.Listings().ConfigureAwait(true),
            .. (await ReadAsync(static mp => mp.List(), [], ct).ConfigureAwait(true)).Where(static l => !MarketplaceCatalog.IsInstallNote(l))];

    public async Task<IReadOnlyList<MarketplaceListing>> ListInstallNotes(CancellationToken ct)
        => [.. (await ReadAsync(static mp => mp.List(), [], ct).ConfigureAwait(true)).Where(MarketplaceCatalog.IsInstallNote)];

    public async Task<MarketplaceListing?> Read(string publisher, string name, CancellationToken ct)
        => (await catalog.Listings().ConfigureAwait(true)).FirstOrDefault(l => l.Publisher == publisher && l.Name == name)
           ?? await ReadAsync(mp => mp.Read(publisher, name), null, ct).ConfigureAwait(true);

    public async Task<IReadOnlyList<SoftwareSkillManifest>> ListSkills(CancellationToken ct)
    {
        var byId = new Dictionary<string, SoftwareSkillManifest>(StringComparer.OrdinalIgnoreCase);
        foreach (var reg in builtInSkills ?? [])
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
               ?? (builtInSkills ?? []).Select(static r => r.Bundle)
                   .FirstOrDefault(b => string.Equals(SkillIdentityMigration.NormalizeId(b.Manifest.SkillId), canonical, StringComparison.OrdinalIgnoreCase));
    }

    public async Task<bool> IsPublished(string publisher, string slug, CancellationToken ct)
        => await Read(publisher, slug, ct).ConfigureAwait(true) is not null
           || await ReadSkill($"{publisher}/{slug}", ct).ConfigureAwait(true) is not null;

    public async Task<SoftwareAppPackage?> ReadBundle(MarketplaceListing listing, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(listing);
        if (listing.Source is AppSource.Shipped) { return await catalog.Find(listing.Publisher, listing.Name).WaitAsync(ct).ConfigureAwait(true); }
        if (listing.Source is AppSource.Brain published && published.Scope() is { } scope && proxies is not null)
        {
            return await proxies.Get<IApp>(IntoChat.Sdk.Sandbox.Primitives.AppRef.Of(new BrainId(scope), listing.Name).Neuron).ExportPublished().WaitAsync(ct).ConfigureAwait(true);
        }
        return null;
    }

    public Task UpsertListing(MarketplaceListing listing, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(listing);
        return WriteAsync(mp => mp.Upsert(listing), ct);
    }

    public Task RemoveListing(string publisher, string name, CancellationToken ct)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(publisher);
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        return WriteAsync(mp => mp.Remove(publisher, name), ct);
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

    private MarketplaceBlobStore Store => new();

    private async Task WriteAsync(Func<IMarketplace, Task> write, CancellationToken ct)
    {
        if (grainFactory is not null) { await write(grainFactory.GetGrain<IMarketplace>(IMarketplace.Key)).WaitAsync(ct).ConfigureAwait(true); return; }
        if (proxies is null) { return; }
        using var scope = AmbientScope();
        await write(proxies.Get<IMarketplace>(new NeuronId(new BrainId("system"), "apps.marketplace", "main"))).WaitAsync(ct).ConfigureAwait(true);
    }

    private async Task<T> ReadAsync<T>(Func<IMarketplace, Task<T>> query, T fallback, CancellationToken ct)
    {
        if (grainFactory is not null) { return await query(grainFactory.GetGrain<IMarketplace>(IMarketplace.Key)).WaitAsync(ct).ConfigureAwait(true); }
        if (proxies is null) { return fallback; }
        using var scope = AmbientScope();
        return await query(proxies.Get<IMarketplace>(new NeuronId(new BrainId("system"), "apps.marketplace", "main"))).WaitAsync(ct).ConfigureAwait(true);
    }

    private IDisposable? AmbientScope()
        => callerAmbient?.Current is null && callerAuthority is not null
            ? callerAuthority.Enter(callerAuthority.Module("apps", new BrainId("system")))
            : null;
}
