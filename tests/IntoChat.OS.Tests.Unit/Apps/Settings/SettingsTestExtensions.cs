using System.Text.Json;
using DigitalBrain;
using DigitalBrain.Invocation;
using DigitalBrain.Testing;
using DigitalBrain.UI;
using DigitalBrain.Units;
using IntoChat.OS.Apps.Settings;
using IntoChat.OS.UI;

namespace IntoChat.OS.Apps.Tests.Unit.Settings;

internal static class SettingsTestExtensions
{
    public static TestOS RegisterSettingsSubScreens(this TestOS os) => os;

    public static TestOS RegisterConnectionCatalog(this TestOS os)
        => os.Register<DigitalBrain.Capabilities.Connections.Catalog.ConnectionCatalogNeuron>();

    public static string NormalizeChildTargetPath(string targetPath)
    {
        if (targetPath is "general" or "devices" or "connections" or "models" or "workspace" or "apps")
        {
            return ".";
        }

        var slash = targetPath.IndexOf('/', StringComparison.Ordinal);
        if (slash > 0 && targetPath[..slash] is "general" or "devices" or "connections" or "models" or "workspace" or "apps")
        {
            return targetPath[(slash + 1)..];
        }

        return targetPath;
    }

    public static async Task<PublishedView> ReadChildViewAsync(this InstalledApp<SettingsApp> settings, string childKey, BrainId? brain = null)
    {
        var b = brain ?? new BrainId("local");
        using var person = settings.OS.Edge.Enter(settings.OS.Edge.Person("local", "local", b));
        var view = await settings.Screen.Read();
        Assert.NotNull(view);
        if (SettingsApp.SubScreenOf(settings.App.State.Section, settings.App.State.SubPage) == childKey)
        {
            return view!;
        }

        var previewState = childKey switch
        {
            "devices" => settings.App.State with { Section = "general", SubPage = "devices" },
            "workspace" => settings.App.State with { Section = settings.App.State.Workspace.Section, SubPage = settings.App.State.Workspace.SubPage },
            "connections" => settings.App.State with { Section = settings.App.State.Connections.Section, SubPage = settings.App.State.Connections.SubPage },
            "models" => settings.App.State with { Section = settings.App.State.Models.Section, SubPage = settings.App.State.Models.SubPage },
            "apps" => settings.App.State with { Section = "apps", SubPage = settings.App.State.Apps.SubPage },
            _ => settings.App.State with { Section = settings.App.State.General.Section, SubPage = null },
        };
        var node = AggregateExplorer<SettingsAppState>.PreviewNode<SettingsApp>(previewState);
        var elem = JsonSerializer.SerializeToElement(new View("Settings", node), RuntimeProtocol.OptionsFor(typeof(View)));
        return view! with { View = elem };
    }

    public static async Task<string> ReadChildJsonAsync(this InstalledApp<SettingsApp> settings, string childKey, BrainId? brain = null)
    {
        var view = await settings.ReadChildViewAsync(childKey, brain);
        return view.View.GetRawText();
    }

    public static async Task SendChildCommandAsync(this InstalledApp<SettingsApp> settings, string targetPath, Signal command, BrainId? brain = null)
    {
        var b = brain ?? new BrainId("local");
        var normalizedPath = NormalizeChildTargetPath(targetPath);
        var alias = command.GetType().GetCustomAttributes(typeof(SignalAttribute), false).Cast<SignalAttribute>().Single().Alias;
        using (settings.OS.Edge.Enter(TestCallers.Stand(settings.OS.Edge.Person("local", "local", b), DigitalBrain.Access.Standing.Owner)))
        {
            await settings.Screen.Dispatch(new Command(normalizedPath, alias, JsonSerializer.SerializeToElement(command, command.GetType(), JsonSerializerOptions.Web)));
        }

        await settings.OS.Idle();
    }
}
