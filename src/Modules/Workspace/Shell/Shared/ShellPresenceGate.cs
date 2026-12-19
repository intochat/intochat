using DigitalBrain.Access;

namespace IntoChat.OS.Modules.Flutter;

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
