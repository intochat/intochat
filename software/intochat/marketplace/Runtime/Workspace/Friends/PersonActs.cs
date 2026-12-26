using IntoChat.Access;
using IntoChat.Sdk.Identity;
using IntoChat.Sdk.Identity.Access;
using IntoChat.Sdk.Identity.Friends;
using Microsoft.Extensions.Logging;

namespace IntoChat.Software.Marketplace.Runtime.Workspace.Friends;

internal static class PersonActs
{
    public static UnauthorizedAccessException Refused() => FriendRelay.Refused();

    public static async Task<(string Account, BrainId Brain)> Require(Caller? caller, IBrainOwners owners, ILogger? logger = null)
    {
        ArgumentNullException.ThrowIfNull(owners);
        if (caller is not { Inside: true, Actor: Actor.Person person } || string.IsNullOrWhiteSpace(person.Account))
        {
            logger?.LogDebug("Friend action refused for caller {Caller}.", caller?.Brain.Value);
            throw Refused();
        }
        var owner = await owners.OwnerAccount(caller.Brain).ConfigureAwait(true);
        if (string.IsNullOrWhiteSpace(owner) || !string.Equals(owner, person.Account, StringComparison.Ordinal))
        {
            logger?.LogDebug("Friend action refused: caller account did not match brain owner.");
            throw Refused();
        }
        return (person.Account, caller.Brain);
    }
}
