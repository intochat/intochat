using DigitalBrain;
using DigitalBrain.Access;

namespace IntoChat.OS.Apps.Ino;

// Ino's sub-neurons are [Internal] plumbing of app.ino. The calls that act for the owner (approve a PR, pin an app, choose a model,
// save a credential) also refuse any sender but this brain's Ino screen, whose own handlers hold the person-only guards.
internal static class InoCallers
{
    public const string ScreenType = "app.ino";

    public static void RequireInoScreen(Caller? caller, BrainId brain, string action)
    {
        if (caller is not { Via: { Type: ScreenType } via } || via.Brain != brain || caller.Brain != brain)
        {
            throw new UnauthorizedAccessException($"{action} is reachable only through the brain owner's Chat screen.");
        }
    }
}
