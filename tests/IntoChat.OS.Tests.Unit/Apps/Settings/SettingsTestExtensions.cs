using System.Text.Json;
using DigitalBrain;
using DigitalBrain.Testing;
using DigitalBrain.UI;
using DigitalBrain.Units;
using IntoChat.OS.Apps.Settings;

namespace IntoChat.OS.Apps.Tests.Unit.Settings;

internal static class SettingsTestExtensions
{
    public static TestOS RegisterSettingsSubScreens(this TestOS os)
        => os
            .Register<GeneralAppearanceSettings>()
            .Register<DevicesSettings>()
            .Register<ConnectionsSettings>()
            .Register<ModelsBillingSettings>()
            .Register<WorkspacePrivacySettings>()
            .Register<AppsSettings>();

    public static async Task<PublishedView> ReadChildViewAsync(this InstalledApp<SettingsApp> settings, string childKey, BrainId? brain = null)
    {
        var b = brain ?? new BrainId("local");
        using var person = settings.OS.Edge.Enter(settings.OS.Edge.Person("local", "local", b));
        var view = await settings.Screen.ReadChild(childKey);
        Assert.NotNull(view);
        return view!;
    }

    public static async Task<string> ReadChildJsonAsync(this InstalledApp<SettingsApp> settings, string childKey, BrainId? brain = null)
    {
        var view = await settings.ReadChildViewAsync(childKey, brain);
        return view.View.GetRawText();
    }

    public static async Task SendChildCommandAsync(this InstalledApp<SettingsApp> settings, string targetPath, Signal command, BrainId? brain = null)
    {
        var b = brain ?? new BrainId("local");
        var alias = command.GetType().GetCustomAttributes(typeof(SignalAttribute), false).Cast<SignalAttribute>().Single().Alias;
        using (settings.OS.Edge.Enter(settings.OS.Edge.Person("local", "local", b)))
        {
            await settings.Screen.Dispatch(new Command(targetPath, alias, JsonSerializer.SerializeToElement(command, command.GetType(), JsonSerializerOptions.Web)));
        }
        await settings.OS.Idle();
    }
}
