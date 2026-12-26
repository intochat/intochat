using IntoChat.Access;
using IntoChat.Sdk.Identity;
using IntoChat.Sdk.Identity.Access;
using Microsoft.Extensions.Logging;

namespace IntoChat.Sdk.Identity.Friends;

public static class FriendRelay
{
    public const string ShadowSite = "friends.relay";

    public static UnauthorizedAccessException Refused() => new("Sharing is refused for this caller.");

    public static Task<(string Account, BrainId Brain)> Require(Caller? caller, string relayType, IBrainOwners owners, ILogger? logger = null)
        => Require(caller, relayType, owners, resolvePeerAccount: null, allowVerifiedRemoteHandshake: false, logger: logger);

    public static bool OwnerThroughRelay(Caller? caller, string relayType)
        => caller is { Actor: Actor.Person, Standing: Standing.Owner, Agency: Agency.Delegated { OwnerPresentOrigin: true, Delegate: var relay }, Via: { } via }
            && via.Brain == caller.Brain
            && string.Equals(via.Type, relayType, StringComparison.Ordinal)
            && string.Equals(relay, relayType, StringComparison.Ordinal);

    public static async Task<(string Account, BrainId Brain)> Require(
        Caller? caller,
        string relayType,
        IBrainOwners owners,
        Func<BrainId, CancellationToken, ValueTask<string?>>? resolvePeerAccount,
        bool allowVerifiedRemoteHandshake = false,
        CancellationToken ct = default,
        ILogger? logger = null)
    {
        ArgumentNullException.ThrowIfNull(owners);
        var account = await Admits(caller, relayType, owners, resolvePeerAccount, allowVerifiedRemoteHandshake, ct).ConfigureAwait(true);
        AuthorityShadow.Compare(ShadowSite, account is not null, OwnerThroughRelay(caller, relayType), caller, logger);
        return account is not null ? (account, caller!.Brain) : throw Refused();
    }

    private static async Task<string?> Admits(
        Caller? caller, string relayType, IBrainOwners owners,
        Func<BrainId, CancellationToken, ValueTask<string?>>? resolvePeerAccount,
        bool allowVerifiedRemoteHandshake, CancellationToken ct)
    {
        if (caller is not { Inside: true, Actor: Actor.Person person, Via: { } via }
            || string.IsNullOrEmpty(person.Account) || via.Brain != caller.Brain
            || !string.Equals(via.Type, relayType, StringComparison.Ordinal))
        { return null; }
        var owner = await owners.OwnerAccount(caller.Brain, ct).ConfigureAwait(true);
        if (!string.IsNullOrWhiteSpace(owner))
        { return string.Equals(owner, person.Account, StringComparison.Ordinal) ? person.Account : null; }
        if (resolvePeerAccount is not null)
        {
            var peerAccount = await resolvePeerAccount(caller.Brain, ct).ConfigureAwait(true);
            if (!string.IsNullOrWhiteSpace(peerAccount))
            { return string.Equals(peerAccount, person.Account, StringComparison.Ordinal) ? person.Account : null; }
        }
        return allowVerifiedRemoteHandshake && caller.RemoteVerified ? person.Account : null;
    }
}
