using IntoChat.Sdk.Sandbox;
using IntoChat.Sdk.Sandbox.Catalog;
using IntoChat.Sdk.Sandbox.Marketplace;
using IntoChat.Sdk.Sandbox.Packages;
using System.ComponentModel;
using System.Reflection;
using IntoChat.Sdk.UI.Screens;
using IntoChat.Sdk.UI.Signals;
using IntoChat.Sdk.UI.Theme;
using IntoChat.Sdk.UI.Controls;

namespace IntoChat.Sdk.Sandbox.Apps;

[GenerateSerializer]
public sealed record SoftwareAppPackage(
    [property: Id(0)] string Name,
    [property: Id(1)] string Version,
    [property: Id(2)] SoftwareScreenSpec Manifest,
    [property: Id(3)] string Spec,
    [property: Id(4)] Dictionary<string, string> Files,
    [property: Id(5)] string? CompiledType = null)
{
    public static SoftwareAppPackage FromScreen<TApp>(
        string name,
        string version,
        string? description = null,
        AppOperation[]? operations = null,
        AppSetting[]? settings = null,
        AppSlot[]? slots = null,
        AppToolbarEntry[]? toolbar = null,
        AppRequirements? requires = null,
        bool headless = false,
        double? sideWidth = null,
        bool studio = false,
        string spec = "",
        Dictionary<string, string>? files = null)
    {
        var type = typeof(TApp);
        var baseManifest = FromScreenAttribute(type, name);
        var manifest = baseManifest with
        {
            Description = !string.IsNullOrWhiteSpace(description) ? description : baseManifest.Description,
            Operations = operations is { Length: > 0 } ? operations : baseManifest.Operations,
            Settings = settings is { Length: > 0 } ? settings : baseManifest.Settings,
            Slots = slots is { Length: > 0 } ? slots : baseManifest.Slots,
            Toolbar = toolbar ?? baseManifest.Toolbar,
            Requires = requires ?? baseManifest.Requires,
            Headless = headless || baseManifest.Headless,
            SideWidth = sideWidth ?? baseManifest.SideWidth,
            Studio = studio || baseManifest.Studio,
        };
        return new SoftwareAppPackage(name, version, manifest, spec, files ?? new Dictionary<string, string>(StringComparer.Ordinal), type.AssemblyQualifiedName);
    }

    public static SoftwareScreenSpec FromScreenAttribute(Type type, string fallbackName)
    {
        ArgumentNullException.ThrowIfNull(type);
        var screen = type.GetCustomAttribute<ScreenAttribute>(inherit: false);
        var desc = type.GetCustomAttribute<DescriptionAttribute>(inherit: false)?.Description ?? string.Empty;
        var title = !string.IsNullOrWhiteSpace(screen?.Title) ? screen.Title! : fallbackName;
        var dock = screen is { Dock: >= 0 } ? (int?)screen.Dock : null;
        var launch = screen?.Launch ?? AppLaunch.Windowed;
        var isStudio = string.Equals(screen?.Category, "Studio", StringComparison.OrdinalIgnoreCase)
            || string.Equals(screen?.Category, "Studios", StringComparison.OrdinalIgnoreCase);
        var window = screen?.ToWindowSpec();
        if (isStudio && window is { Role: WindowRole.Workspace })
        {
            window = window with { Role = WindowRole.Studio };
        }
        var stage = screen?.Stage ?? ScreenStage.Ready;
        return new SoftwareScreenSpec(
            title, desc, [], [], [], Icon: screen?.Icon, Headless: stage is ScreenStage.Hidden, Dock: dock, Studio: isStudio,
            Category: screen?.Category, Launch: launch, Window: window, Preview: stage is ScreenStage.Preview);
    }
}
