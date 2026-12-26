using IntoChat.Access;
using IntoChat.Sdk.Identity;
using IntoChat.Sdk.Identity.Access;
using IntoChat.Sdk.Identity.Friends;

namespace IntoChat.Capabilities.Identity;

public sealed record BrainOwnerStamp(string PrincipalId, string AccountId, BrainId Brain)
{
    public Caller ToPersonCaller(CallerAuthority edge)
    {
        ArgumentNullException.ThrowIfNull(edge);
        return edge.Person(PrincipalId, AccountId, Brain);
    }

    public Caller ToRelayedCaller(CallerAuthority edge, NeuronId via, bool inside = true)
    {
        ArgumentNullException.ThrowIfNull(edge);
        return edge.RelayedPerson(PrincipalId, AccountId, Brain, via: via, inside: inside);
    }

    public Caller ToAppCaller(CallerAuthority edge, string appKey)
    {
        ArgumentNullException.ThrowIfNull(edge);
        return edge.App(appKey, new Actor.Person(PrincipalId, AccountId), Brain);
    }
}

public static class BrainOwners
{
    public static async Task<Account?> VerifiedOwnerAsync(IIdentityClient identity, string brainId, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(identity);
        var owner = await identity.OwnerOfBrain(brainId).WaitAsync(cancellationToken).ConfigureAwait(false);
        if (owner is null) { return null; }
        var member = await identity.Membership(brainId, owner.OwnerPrincipalId).WaitAsync(cancellationToken).ConfigureAwait(false);
        return member is not null && member.AccountId == owner.AccountId && member.PrincipalId == owner.OwnerPrincipalId
            && member.BrainId == brainId && member.Role == MemberRole.Owner
            ? owner
            : null;
    }

    public static async ValueTask<BrainOwnerStamp?> ResolveOwnerStampAsync(
        IIdentityClient? identity,
        BrainId brain,
        CancellationToken cancellationToken = default)
    {
        if (identity is null || string.IsNullOrWhiteSpace(brain.Value))
        {
            return null;
        }

        var owner = await identity.OwnerOfBrain(brain.Value).WaitAsync(cancellationToken).ConfigureAwait(false);
        if (owner is null || string.IsNullOrWhiteSpace(owner.OwnerPrincipalId) || string.IsNullOrWhiteSpace(owner.AccountId))
        {
            return null;
        }

        return new BrainOwnerStamp(owner.OwnerPrincipalId, owner.AccountId, brain);
    }

    public static async ValueTask<BrainOwnerStamp> ResolveOrFallbackStampAsync(
        IIdentityClient? identity,
        BrainId brain,
        CancellationToken cancellationToken = default)
        => await ResolveOwnerStampAsync(identity, brain, cancellationToken).ConfigureAwait(false)
            ?? new BrainOwnerStamp(brain.Value, brain.Value, brain);
}
