using DigitalBrain.Access;

namespace IntoChat.OS.Modules.Flutter;

// Edge presence helper for OS shell UI routes: a person-gated action (such as answering a confirmation) needs the person
// calling directly, outside any conversation; an app, an agent (MCP) or no caller at all is refused.
internal static class ShellPresenceGate
{
    public static void RequireDirectPerson(Caller? caller, string scope)
    {
        // Answering is the brain's owner's act, in person (owner ruling, item 906): a member it was shared with is refused too.
        if (!IsOwnerInPerson(caller, scope))
        {
            throw new UnauthorizedAccessException("Only the brain's owner, signed in or presence-proved, can answer a confirmation.");
        }
    }

    // The owner, in person, in the brain the route names (by its id, so an @-scope brain is compared as it is written).
    public static bool IsOwnerInPerson(Caller? caller, string scope)
        => caller is not null && string.Equals(caller.Brain.Value, scope, StringComparison.Ordinal)
            && caller.IsPersonInPerson(caller.Brain) && caller.IsOwnerPresent;
}
