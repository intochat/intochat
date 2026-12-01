using DigitalBrain.Access;

namespace IntoChat.OS.Modules.Flutter;

// Edge presence helper for OS shell UI routes: a person-gated action (such as answering a confirmation) needs the person
// calling directly, outside any conversation; an app, an agent (MCP) or no caller at all is refused.
internal static class ShellPresenceGate
{
    public static void RequireDirectPerson(Caller? caller, DigitalBrain.BrainId brain)
    {
        // Answering is the brain's owner's act, in person (owner ruling, item 906): a member it was shared with is refused too.
        if (caller is null || !caller.IsPersonInPerson(brain) || !caller.IsOwnerPresent)
        {
            throw new UnauthorizedAccessException("Only the brain's owner, signed in or presence-proved, can answer a confirmation.");
        }
    }
}
