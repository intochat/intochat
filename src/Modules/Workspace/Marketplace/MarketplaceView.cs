using DigitalBrain;
using DigitalBrain.Access;
using DigitalBrain.Runtime.Orleans.Hosting;
using Microsoft.Extensions.DependencyInjection;

namespace IntoChat.OS.Modules.Apps;

// The Marketplace as a person browses it: the shipped catalog, then what people published.
// The IMarketplace neuron holds only the people's listings and Experiences.
public sealed class MarketplaceView(IServiceProvider neurons, FeatureCatalog catalog)
{
    public async Task<IReadOnlyList<MarketplaceListing>> List(CancellationToken ct)
    {
        MarketplaceListing[] people;
        var edge = neurons.GetService<EdgeAuthority>();
        using (edge?.Enter(edge.Module("apps.marketplace", new BrainId("system"))))
        {
            people = await Marketplace().List().WaitAsync(ct);
        }
        return [.. await Shipped(), .. people];
    }

    public async Task<MarketplaceListing?> Read(string publisher, string name, CancellationToken ct)
    {
        if ((await Shipped()).FirstOrDefault(listing => listing.Publisher == publisher && listing.Name == name) is { } shipped)
        {
            return shipped;
        }
        var edge = neurons.GetService<EdgeAuthority>();
        using (edge?.Enter(edge.Module("apps.marketplace", new BrainId("system"))))
        {
            return await Marketplace().Read(publisher, name).WaitAsync(ct);
        }
    }

    public async Task<IReadOnlyList<ExperienceManifest>> ListExperiences(CancellationToken ct)
    {
        ExperienceManifest[] listed;
        var edge = neurons.GetService<EdgeAuthority>();
        using (edge?.Enter(edge.Module("apps.marketplace", new BrainId("system"))))
        {
            listed = await Marketplace().ListExperiences().WaitAsync(ct);
        }

        var byId = new Dictionary<string, ExperienceManifest>(StringComparer.OrdinalIgnoreCase);
        foreach (var reg in neurons.GetServices<ShippedExperienceRegistration>())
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
        ExperienceBundle? found;
        var edge = neurons.GetService<EdgeAuthority>();
        using (edge?.Enter(edge.Module("apps.marketplace", new BrainId("system"))))
        {
            found = await Marketplace().ReadExperience(experienceId).WaitAsync(ct);
        }

        if (found is not null)
        {
            return found;
        }

        return neurons.GetServices<ShippedExperienceRegistration>()
            .Select(static r => r.Bundle)
            .FirstOrDefault(b => string.Equals(b.Manifest.ExperienceId, experienceId, StringComparison.OrdinalIgnoreCase));
    }

    private IMarketplace Marketplace()
        => neurons.GetService<INeuronProxies>() is { } proxies
            ? proxies.Get<IMarketplace>(new NeuronId(new BrainId("system"), "apps.marketplace", "main"))
            : SiloNeurons.Get<IMarketplace>(neurons, IMarketplace.Key);

    private async Task<IReadOnlyList<MarketplaceListing>> Shipped()
    {
        var compiled = await catalog.Listings();
        var seen = compiled.Select(item => (item.Publisher, item.Name)).ToHashSet();
        var extra = ShippedPackages.All
            .Where(pkg => !seen.Contains((ShippedPackages.Publisher, pkg.Key)))
            .Select(pkg => pkg.ToMarketplaceListing());
        return [.. compiled, .. extra];
    }
}
