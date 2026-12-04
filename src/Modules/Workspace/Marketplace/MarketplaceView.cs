using Microsoft.Extensions.DependencyInjection;
using Orleans;

namespace IntoChat.OS.Modules.Apps;

// The Marketplace as a person browses it: the shipped catalog, then what people published.
// The IMarketplace grain holds only the people's listings and Experiences.
public sealed class MarketplaceView(IServiceProvider services, FeatureCatalog catalog)
{
    public async Task<IReadOnlyList<MarketplaceListing>> List(CancellationToken ct)
    {
        var people = await Marketplace().List().WaitAsync(ct);
        return [.. await Shipped(), .. people];
    }

    public async Task<MarketplaceListing?> Read(string publisher, string name, CancellationToken ct)
    {
        if ((await Shipped()).FirstOrDefault(listing => listing.Publisher == publisher && listing.Name == name) is { } shipped)
        {
            return shipped;
        }
        return await Marketplace().Read(publisher, name).WaitAsync(ct);
    }

    public async Task<IReadOnlyList<ExperienceManifest>> ListExperiences(CancellationToken ct)
    {
        var listed = await Marketplace().ListExperiences().WaitAsync(ct);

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
        var found = await Marketplace().ReadExperience(experienceId).WaitAsync(ct);
        if (found is not null)
        {
            return found;
        }

        return services.GetServices<ShippedExperienceRegistration>()
            .Select(static r => r.Bundle)
            .FirstOrDefault(b => string.Equals(b.Manifest.ExperienceId, experienceId, StringComparison.OrdinalIgnoreCase));
    }

    private IMarketplace Marketplace()
        => services.GetRequiredService<IGrainFactory>().GetGrain<IMarketplace>(IMarketplace.Key);

    private Task<IReadOnlyList<MarketplaceListing>> Shipped()
        => catalog.Listings();
}
