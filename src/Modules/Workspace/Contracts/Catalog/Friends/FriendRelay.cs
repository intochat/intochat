using DigitalBrain;
using DigitalBrain.Access;
using Microsoft.Extensions.Logging;

namespace IntoChat.OS.Modules.Apps;

public static class FriendRelay
{
    // One message for every refusal: it tells a caller nothing about which shares or groups exist.
    public static UnauthorizedAccessException Refused() => new("Sharing is refused for this caller.");

    // A cross-brain call from a person's relay neuron in their own brain: Inside is true, Via is that relay neuron in
    // caller.Brain, the actor is a person, and that person's account owns caller.Brain (either via local IBrainOwners,
    // persisted friendship metadata for a remote brain, or a cryptographically verified remote handshake).
    public static Task<(string Account, BrainId Brain)> Require(Caller? caller, string relayType, IBrainOwners owners, ILogger? logger = null)
        => Require(caller, relayType, owners, resolvePeerAccount: null, allowVerifiedRemoteHandshake: false, logger: logger);

    public const string ShadowSite = "friends.relay";

    // The stamped predicate for the owner part of this check: the owner of caller.Brain, present when the call began, through
    // that brain's own relay neuron of relayType (the hop through the relay made them delegated). A relay of another brain is not theirs.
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
        // Shadow mode (item 857, step 1a): the stamped predicate is compared and logged; this check still decides.
        AuthorityShadow.Compare(ShadowSite, account is not null, OwnerThroughRelay(caller, relayType), caller, logger);
        return account is not null ? (account, caller!.Brain) : throw Refused();
    }

    // The account that acts, or null when this caller may not.
    private static async Task<string?> Admits(
        Caller? caller,
        string relayType,
        IBrainOwners owners,
        Func<BrainId, CancellationToken, ValueTask<string?>>? resolvePeerAccount,
        bool allowVerifiedRemoteHandshake,
        CancellationToken ct)
    {
        if (caller is not { Inside: true, Actor: Actor.Person person, Via: { } via }
            || string.IsNullOrEmpty(person.Account)
            || via.Brain != caller.Brain
            || !string.Equals(via.Type, relayType, StringComparison.Ordinal))
        {
            return null;
        }

        var owner = await owners.OwnerAccount(caller.Brain, ct).ConfigureAwait(true);
        if (!string.IsNullOrWhiteSpace(owner))
        {
            return string.Equals(owner, person.Account, StringComparison.Ordinal) ? person.Account : null;
        }

        if (resolvePeerAccount is not null)
        {
            var peerAccount = await resolvePeerAccount(caller.Brain, ct).ConfigureAwait(true);
            if (!string.IsNullOrWhiteSpace(peerAccount))
            {
                return string.Equals(peerAccount, person.Account, StringComparison.Ordinal) ? person.Account : null;
            }
        }

        if (allowVerifiedRemoteHandshake && caller.RemoteVerified)
        {
            return person.Account;
        }

        return null;
    }
}
