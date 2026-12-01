using DigitalBrain.Access;

namespace IntoChat.OS.Modules.Flutter;

// Edge presence helper for OS shell UI routes: a person-gated action (such as answering a confirmation) needs the person
// calling directly, outside any conversation; an app, an agent (MCP) or no caller at all is refused.
internal static class ShellPresenceGate
{
    public static void RequireDirectPerson(Caller? caller, DigitalBrain.BrainId brain)
    {
        if (caller?.IsPersonInPerson(brain) != true)
        {
            throw new UnauthorizedAccessException("Only a signed-in or presence-proved person can answer a confirmation.");
        }
    }
}
