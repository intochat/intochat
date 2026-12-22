using System.Text.Json;
using DigitalBrain;
using IntoChat.OS.Invocation;
using IntoChat.OS.Testing;
using IntoChat.OS.UI;
using IntoChat.OS.Units;
using IntoChat.OS.Apps.Settings;

namespace IntoChat.OS.Apps.Tests.Unit.Settings;

internal static class SettingsTestExtensions
{
    public static TestOS RegisterSettingsSubScreens(this TestOS os) => os;

    public static TestOS RegisterConnectionCatalog(this TestOS os)
        => os.Register<IntoChat.OS.Capabilities.Connections.Catalog.ConnectionCatalogNeuron>();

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
            "workspace" => settings.App.State with { Section = "variables", SubPage = null },
            "connections" => settings.App.State with { Section = "connections", SubPage = null },
            "models" => settings.App.State with { Section = "models", SubPage = null },
            "apps" => settings.App.State with { Section = "apps", SubPage = null },
            _ => settings.App.State with { Section = "general", SubPage = null },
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
        using (settings.OS.Edge.Enter(TestCallers.Stand(settings.OS.Edge.Person("local", "local", b), IntoChat.OS.Access.Standing.Owner)))
        {
            await settings.Screen.Dispatch(new Command(normalizedPath, alias, JsonSerializer.SerializeToElement(command, command.GetType(), JsonSerializerOptions.Web)));
        }

        await settings.OS.Idle();
    }
}
