using IntoChat.Access;
using IntoChat.Sdk.Identity;
using IntoChat.Sdk.Identity.Access;
using IntoChat.Sdk.Identity.Friends;

namespace IntoChat.Software.Marketplace.Runtime.Workspace.Shell.Shared;

internal static class ShellPresenceGate
{
    public static void RequireDirectPerson(Caller? caller, string scope)
    {
        if (!IsOwnerInPerson(caller, scope))
        {
            throw new UnauthorizedAccessException("Only the brain's owner, signed in or presence-proved, can answer a confirmation.");
        }
    }

    public static bool IsOwnerInPerson(Caller? caller, string scope)
        => caller is not null && string.Equals(caller.Brain.Value, scope, StringComparison.Ordinal)
            && caller.IsPersonInPerson(caller.Brain) && caller.IsOwnerPresent;
}
