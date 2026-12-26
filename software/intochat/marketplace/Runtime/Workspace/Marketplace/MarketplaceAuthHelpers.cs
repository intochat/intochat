using IntoChat.Software.Marketplace.Runtime.Workspace.Features;
using IntoChat.Sdk.Sandbox.Apps;
using IntoChat.Sdk.Sandbox.Marketplace;
using IntoChat.Access;
using IntoChat.Sdk.Identity;
using IntoChat.Sdk.Identity.Access;
using IntoChat.Sdk.Identity.Friends;

namespace IntoChat.Software.Marketplace.Runtime.Workspace.Marketplace;

internal static class MarketplaceAuthHelpers
{
    public static Caller EnsureAuthenticatedCaller(ICallerAmbient? callerAmbient, string action)
    {
        var caller = callerAmbient?.Current ?? throw new UnauthorizedAccessException($"Caller authentication is required to {action} Skills.");
        if (caller.Actor is Actor.Kernel or Actor.Module) { return caller; }
        if (caller.Actor is not Actor.Person person || string.IsNullOrWhiteSpace(person.Account) || string.IsNullOrWhiteSpace(caller.Brain.Value))
        {
            throw new UnauthorizedAccessException($"Caller may not {action} Skills.");
        }
        return caller;
    }

    public static async Task EnsureSkillWriteAuthorizedAsync(
        ICallerAmbient? callerAmbient, FeatureCatalog? catalog, MarketplaceState state, string publisher, string skillId, string action)
    {
        var caller = EnsureAuthenticatedCaller(callerAmbient, action);
        if (caller.Actor is Actor.Kernel or Actor.Module) { return; }
        if (await IsReservedPublisherAsync(catalog, publisher))
        {
            throw new UnauthorizedAccessException($"{publisher} is a reserved publisher; only the platform kernel or module may {action} its Skills.");
        }
        if (skillId.Trim().IndexOf('/') is > 0 and var slash && await IsReservedPublisherAsync(catalog, skillId.Trim()[..slash]))
        {
            throw new UnauthorizedAccessException($"Skill '{skillId}' targets a reserved publisher; only the platform kernel or module may {action} it.");
        }
        if (caller.Actor is not Actor.Person person || !OwnsPublisher(state, person, caller.Brain.Value, publisher))
        {
            var account = (caller.Actor as Actor.Person)?.Account ?? string.Empty;
            throw new UnauthorizedAccessException($"Caller '{account}' may not {action} Skills under publisher '{publisher}'.");
        }
    }

    public static async Task<bool> IsReservedPublisherAsync(FeatureCatalog? catalog, string publisher)
    {
        var normalized = publisher.Trim().TrimStart('@');
        if (string.Equals(normalized, "into-chat", StringComparison.OrdinalIgnoreCase)
            || string.Equals(normalized, "intochat", StringComparison.OrdinalIgnoreCase)
            || string.Equals(normalized, BuiltInSoftware.Publisher, StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }
        return catalog is not null && (await catalog.IsOwner(publisher) || await catalog.IsOwner(normalized));
    }

    public static bool OwnsPublisher(MarketplaceState state, Actor.Person person, string callerBrainId, string publisher)
    {
        if (string.IsNullOrWhiteSpace(person.Account) || string.IsNullOrWhiteSpace(callerBrainId)) { return false; }
        var normalized = publisher.Trim().TrimStart('@');
        if (string.IsNullOrWhiteSpace(normalized)) { return false; }
        if (string.Equals(person.Account, normalized, StringComparison.OrdinalIgnoreCase)
            || string.Equals(person.Principal, normalized, StringComparison.OrdinalIgnoreCase)
            || string.Equals(callerBrainId, normalized, StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }
        return (state.PublicProfiles ?? []).Any(p =>
            string.Equals(p.Handle, normalized, StringComparison.OrdinalIgnoreCase)
            && string.Equals(p.BrainId, callerBrainId, StringComparison.Ordinal));
    }

    public static async Task<MarketplaceState> ValidateAndBuildPublicProfileUpdateAsync(
        MarketplaceState state, FeatureCatalog? catalog, ICallerAmbient? callerAmbient, PublicProfileMetadata profile)
    {
        ArgumentNullException.ThrowIfNull(profile);
        ArgumentException.ThrowIfNullOrWhiteSpace(profile.Handle);
        ArgumentException.ThrowIfNullOrWhiteSpace(profile.BrainId);
        var normalizedHandle = profile.Handle.Trim().TrimStart('@').ToLowerInvariant();
        ArgumentException.ThrowIfNullOrWhiteSpace(normalizedHandle);
        if (await IsReservedPublisherAsync(catalog, normalizedHandle))
        {
            throw new UnauthorizedAccessException($"Handle '@{normalizedHandle}' is reserved and cannot be claimed as a public profile.");
        }
        ValidateProfileCaller(callerAmbient, profile);
        var existing = (state.PublicProfiles ?? []).FirstOrDefault(p => string.Equals(p.Handle, normalizedHandle, StringComparison.OrdinalIgnoreCase));
        if (existing is not null && !string.Equals(existing.BrainId, profile.BrainId, StringComparison.Ordinal))
        {
            throw new UnauthorizedAccessException($"Handle '@{normalizedHandle}' is already claimed by another brain.");
        }
        var clean = profile with
        {
            Handle = normalizedHandle,
            DisplayName = string.IsNullOrWhiteSpace(profile.DisplayName) ? normalizedHandle : profile.DisplayName.Trim(),
            Bio = profile.Bio ?? string.Empty,
            AvatarUrl = profile.AvatarUrl ?? string.Empty,
            PublishedSkills = profile.PublishedSkills ?? [],
        };
        var next = (state.PublicProfiles ?? []).Where(p => !string.Equals(p.Handle, normalizedHandle, StringComparison.OrdinalIgnoreCase)
            && !string.Equals(p.BrainId, clean.BrainId, StringComparison.Ordinal)).Append(clean)
            .OrderBy(static p => p.Handle, StringComparer.OrdinalIgnoreCase).ToArray();
        return state with { PublicProfiles = next };
    }

    private static void ValidateProfileCaller(ICallerAmbient? callerAmbient, PublicProfileMetadata profile)
    {
        var caller = callerAmbient?.Current ?? throw new UnauthorizedAccessException("Caller authentication is required to publish public profile metadata.");
        if (caller.Actor is Actor.Kernel or Actor.Module) { return; }
        if (caller.Actor is not Actor.Person person || string.IsNullOrWhiteSpace(person.Account)
            || string.IsNullOrWhiteSpace(caller.Brain.Value) || !string.Equals(caller.Brain.Value, profile.BrainId, StringComparison.Ordinal))
        {
            throw new UnauthorizedAccessException($"Caller from brain '{caller.Brain.Value}' may not publish public profile metadata for brain '{profile.BrainId}'.");
        }
    }
}
