using DigitalBrain.Access;
using DigitalBrain.Runtime.Orleans.Hosting;
using IntoChat.OS.Host.Configuration;
using Orleans;
using Orleans.Runtime;

namespace IntoChat.OS.Modules.Apps;

[GenerateSerializer, Alias("apps.marketplace-state")]
internal sealed record MarketplaceState
{
    [Id(0)] public MarketplaceListing[] Listings { get; init; } = [];
    [Id(1)] public ExperienceBundle[]? Experiences { get; init; }
    [Id(2)] public PublicProfileMetadata[]? PublicProfiles { get; init; }
}

/// <summary>
/// Durable cluster-wide Marketplace directory storing community-published listings, portable <see cref="AppPackage"/> definitions,
/// SHA-256-locked <see cref="ExperienceBundle"/> entries, and explicitly published <see cref="PublicProfileMetadata"/>.
/// </summary>
[GrainType("apps.marketplace")]
internal sealed class MarketplaceGrain(
    [PersistentState("marketplace", IntoChatOSNames.PlatformGrainStorage)] IPersistentState<MarketplaceState> store,
    FeatureCatalog? catalog = null,
    IEnumerable<ShippedExperienceRegistration>? shippedExperiences = null,
    ICallerAmbient? callerAmbient = null,
    TimeProvider? time = null)
    : Grain, IMarketplace
{
    private MarketplaceState State => store.State;
    private Caller? CurrentCaller => callerAmbient?.Current;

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

        await EnsureExperienceWriteAuthorizedAsync(bundle.Manifest.Publisher, bundle.Manifest.ExperienceId, "publish");

        var computed = bundle.WithComputedDigest();
        var publishedAt = computed.Manifest.PublishedAt ?? (time ?? TimeProvider.System).GetUtcNow();
        var normalizedBundle = computed with { Manifest = computed.Manifest with { PublishedAt = publishedAt } };

        var remaining = (State.Experiences ?? [])
            .Where(item => !string.Equals(item.Manifest.ExperienceId, normalizedBundle.Manifest.ExperienceId, StringComparison.OrdinalIgnoreCase))
            .ToList();
        remaining.Add(normalizedBundle);
        ExperienceBundle[] nextExperiences = [.. remaining.OrderBy(item => item.Manifest.ExperienceId, StringComparer.OrdinalIgnoreCase)];

        await SaveState(State with { Experiences = nextExperiences });
    }

    public async Task RemoveExperience(string experienceId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(experienceId);
        var normalized = experienceId.Trim();
        var existing = State.Experiences ?? [];
        var target = existing.FirstOrDefault(item => string.Equals(item.Manifest.ExperienceId, normalized, StringComparison.OrdinalIgnoreCase));

        var targetPublisher = target?.Manifest.Publisher
            ?? shippedExperiences?
                .Select(static reg => reg?.Bundle?.Manifest)
                .FirstOrDefault(m => m is not null && string.Equals(m.ExperienceId, normalized, StringComparison.OrdinalIgnoreCase))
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
            .Where(item => !string.Equals(item.Manifest.ExperienceId, normalized, StringComparison.OrdinalIgnoreCase))
            .ToArray();
        await SaveState(State with { Experiences = nextExperiences });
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

    internal static string? OwnerKey(MarketplaceListing listing)
        => CatalogEntry.ResolveOwnerKey(listing);
}
