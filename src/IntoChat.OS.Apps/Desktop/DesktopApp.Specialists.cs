using DigitalBrain;
using static IntoChat.OS.UI.Kit;

namespace IntoChat.OS.Apps.Desktop;

public sealed partial class DesktopApp
{
    private async Task<bool> TryRouteSpecialistToInoAsync(string appId)
    {
        var isAgent = (State.Tiles ?? []).Any(t =>
            string.Equals(t.Id, appId, StringComparison.OrdinalIgnoreCase)
            && string.Equals(t.Kind, "agent", StringComparison.OrdinalIgnoreCase));

        if (!isAgent)
        {
            isAgent = await TryReadOptionalSlotAsync(
                async () => (await Brain.Get<IntoChat.OS.Modules.Apps.IApp>($"apps/{appId}").Read())?.Manifest?.Agent is not null,
                fallback: false,
                $"Could not check whether app '{appId}' is a specialist.");
        }

        if (!isAgent) { return false; }

        await TryInvokeOptionalSlotAsync(async () =>
        {
            var command = Sends(new IntoChat.OS.Apps.Ino.InoOpenSpecialist(appId));
            await (InoScreen ?? Brain.Get<IScreen>("app.ino")).Dispatch(command);
        }, $"Could not route specialist '{appId}' to InoApp.");

        var brain = TryCurrentBrain();
        await ApplyDesktopWorkspaceChangeAsync(s => DesktopAppState.OpenWorkspaceApp(s, "ino", brain: brain), _ => null);
        return true;
    }
}
