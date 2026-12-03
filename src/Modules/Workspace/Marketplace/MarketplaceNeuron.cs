using DigitalBrain.Access;
using DigitalBrain.Invocation;
using DigitalBrain.Log;
using IntoChat.OS.Host.Configuration;

namespace IntoChat.OS.Modules.Apps;

[GenerateSerializer, Alias("apps.marketplace-state")]
internal sealed record MarketplaceState
{
    [Id(0)] public MarketplaceListing[] Listings { get; init; } = [];
    [Id(1)] public ExperienceBundle[]? Experiences { get; init; }
    [Id(2)] public PublicProfileMetadata[]? PublicProfiles { get; init; }
}

[DigitalBrain.Signal("apps.marketplace-changed")]
internal sealed record MarketplaceChanged(int ListingCount) : DigitalBrain.Signal;

/// <summary>
/// Durable cluster-wide Marketplace directory storing community-published listings, portable <see cref="AppPackage"/> definitions,
/// SHA-256-locked <see cref="ExperienceBundle"/> entries, and explicitly published <see cref="PublicProfileMetadata"/>.
/// </summary>
[DigitalBrain.Neurons.Neuron("apps.marketplace")]
internal sealed class MarketplaceNeuron(
    FeatureCatalog? catalog = null,
    IEnumerable<ShippedExperienceRegistration>? shippedExperiences = null)
    : DigitalBrain.Neurons.Neuron<MarketplaceState>, IMarketplace
{
    static MarketplaceNeuron()
    {
        RuntimeProtocol.Register(MarketplaceContractsJson.Default);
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

        await Save(State with { Listings = nextListings }, new MarketplaceChanged(nextListings.Length));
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

        await Save(State with { Listings = nextListings }, new MarketplaceChanged(nextListings.Length));
    }

    private IReadOnlyList<ExperienceBundle> AllExperiences()
    {
        var byId = new Dictionary<string, ExperienceBundle>(StringComparer.OrdinalIgnoreCase);
        if (shippedExperiences is not null)
        {
            foreach (var reg in shippedExperiences)
            {
                if (reg?.Bundle?.Manifest?.ExperienceId is { Length: > 0 } shippedId)
                {
                    byId[shippedId] = reg.Bundle;
                }
            }
        }

        foreach (var stored in State.Experiences ?? [])
        {
            if (stored?.Manifest?.ExperienceId is { Length: > 0 } storedId)
            {
                byId[storedId] = stored;
            }
        }

        return [.. byId.Values.OrderBy(static b => b.Manifest.ExperienceId, StringComparer.OrdinalIgnoreCase)];
    }

    public Task<ExperienceManifest[]> ListExperiences()
        => Task.FromResult(AllExperiences().Select(static b => b.Manifest).ToArray());

    public Task<ExperienceBundle?> ReadExperience(string experienceId)
    {
        if (string.IsNullOrWhiteSpace(experienceId))
        {
            return Task.FromResult<ExperienceBundle?>(null);
        }

        var normalized = experienceId.Trim();
        var match = AllExperiences().FirstOrDefault(b =>
            string.Equals(b.Manifest.ExperienceId, normalized, StringComparison.OrdinalIgnoreCase));
        return Task.FromResult(match);
    }

    public async Task UpsertExperience(ExperienceBundle bundle)
    {
        ArgumentNullException.ThrowIfNull(bundle);
        ArgumentNullException.ThrowIfNull(bundle.Manifest);
        ArgumentException.ThrowIfNullOrWhiteSpace(bundle.Manifest.ExperienceId);
        ArgumentException.ThrowIfNullOrWhiteSpace(bundle.Manifest.Publisher);
        ArgumentException.ThrowIfNullOrWhiteSpace(bundle.Manifest.Version);

        if (catalog is not null
            && Context.Caller is { Actor: not Actor.Kernel and not Actor.Module }
            && await catalog.IsOwner(bundle.Manifest.Publisher))
        {
            throw new UnauthorizedAccessException($"{bundle.Manifest.Publisher} owns the shipped catalog's apps; no one publishes under it.");
        }

        if (Context.Caller is { Actor: Actor.Person person }
            && !OwnsPublisher(person, Context.Caller.Brain.Value, bundle.Manifest.Publisher))
        {
            throw new UnauthorizedAccessException($"Caller '{person.Account}' may not publish Experiences under publisher '{bundle.Manifest.Publisher}'.");
        }

        var computed = bundle.WithComputedDigest();
        var publishedAt = computed.Manifest.PublishedAt ?? Context.Time.GetUtcNow();
        var normalizedBundle = computed with { Manifest = computed.Manifest with { PublishedAt = publishedAt } };

        var remaining = (State.Experiences ?? [])
            .Where(item => !string.Equals(item.Manifest.ExperienceId, normalizedBundle.Manifest.ExperienceId, StringComparison.OrdinalIgnoreCase))
            .ToList();
        remaining.Add(normalizedBundle);
        ExperienceBundle[] nextExperiences = [.. remaining.OrderBy(item => item.Manifest.ExperienceId, StringComparer.OrdinalIgnoreCase)];

        await Save(State with { Experiences = nextExperiences }, new MarketplaceChanged((State.Listings ?? []).Length + nextExperiences.Length));
    }

    public async Task RemoveExperience(string experienceId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(experienceId);
        var normalized = experienceId.Trim();
        var existing = State.Experiences ?? [];
        var target = existing.FirstOrDefault(item => string.Equals(item.Manifest.ExperienceId, normalized, StringComparison.OrdinalIgnoreCase));
        if (target is null)
        {
            return;
        }

        if (Context.Caller is { Actor: Actor.Person person }
            && !OwnsPublisher(person, Context.Caller.Brain.Value, target.Manifest.Publisher))
        {
            throw new UnauthorizedAccessException($"Caller '{person.Account}' may not remove Experiences owned by '{target.Manifest.Publisher}'.");
        }

        var nextExperiences = existing
            .Where(item => !string.Equals(item.Manifest.ExperienceId, normalized, StringComparison.OrdinalIgnoreCase))
            .ToArray();
        await Save(State with { Experiences = nextExperiences }, new MarketplaceChanged((State.Listings ?? []).Length + nextExperiences.Length));
    }

    private bool OwnsPublisher(Actor.Person person, string callerBrainId, string publisher)
    {
        if (string.IsNullOrWhiteSpace(person.Account))
        {
            return true;
        }

        var normalized = publisher.Trim().TrimStart('@');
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

        var publishedExperiences = (State.Experiences ?? [])
            .Select(static b => b.Manifest)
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

    public async Task UpsertPublicProfile(PublicProfileMetadata profile)
    {
        ArgumentNullException.ThrowIfNull(profile);
        ArgumentException.ThrowIfNullOrWhiteSpace(profile.Handle);
        ArgumentException.ThrowIfNullOrWhiteSpace(profile.BrainId);

        if (Context.Caller is { Actor: not Actor.Kernel and not Actor.Module } caller
            && !string.Equals(caller.Brain.Value, profile.BrainId, StringComparison.Ordinal))
        {
            throw new UnauthorizedAccessException($"Caller from brain '{caller.Brain.Value}' may not publish public profile metadata for brain '{profile.BrainId}'.");
        }

        var normalizedHandle = profile.Handle.Trim().TrimStart('@').ToLowerInvariant();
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

        await Store(State with { PublicProfiles = nextProfiles });
    }

    internal static string? OwnerKey(MarketplaceListing listing)
        => CatalogEntry.ResolveOwnerKey(listing);
}
