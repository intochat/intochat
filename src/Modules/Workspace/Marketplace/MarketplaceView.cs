using DigitalBrain;
using DigitalBrain.Access;
using DigitalBrain.Neurons;
using Microsoft.Extensions.DependencyInjection;
using Orleans;

namespace IntoChat.OS.Modules.Apps;

// The Marketplace as a person browses it: the shipped catalog, then what people published.
// The IMarketplace grain holds only the people's listings and Experiences.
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
        foreach (var reg in services.GetServices<ShippedExperienceRegistration>())
        {
            if (reg?.Bundle?.Manifest is { ExperienceId.Length: > 0 } m)
            {
                byId[m.ExperienceId] = m;
            }
        }
        foreach (var m in listed)
        {
            if (!string.IsNullOrWhiteSpace(m.ExperienceId))
            {
                byId[m.ExperienceId] = m;
            }
        }
        return [.. byId.Values.OrderBy(static m => m.ExperienceId, StringComparer.OrdinalIgnoreCase)];
    }

    public async Task<ExperienceBundle?> ReadExperience(string experienceId, CancellationToken ct)
    {
        var found = await ReadAsync(mp => mp.ReadExperience(experienceId), null, ct);
        if (found is not null)
        {
            return found;
        }

        return services.GetServices<ShippedExperienceRegistration>()
            .Select(static r => r.Bundle)
            .FirstOrDefault(b => string.Equals(b.Manifest.ExperienceId, experienceId, StringComparison.OrdinalIgnoreCase));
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
