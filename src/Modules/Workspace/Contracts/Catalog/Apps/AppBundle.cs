using System.ComponentModel;
using System.Reflection;
using IntoChat.OS.Components;
using IntoChat.OS.Contracts;
using IntoChat.OS.UI;

namespace IntoChat.OS.Modules.Apps;

public sealed record AppBundle(
    string Name,
    string Version,
    AppManifest Manifest,
    string Spec,
    Dictionary<string, string> Files,
    string? CompiledType = null)
{
    public static AppBundle FromScreen<TApp>(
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
        ScreenOperationsCatalog.RegisterScreenType(type);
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
        if (operations is { Length: > 0 })
        {
            RegisterOperations(type, name, manifest.Title, operations);
        }

        return new AppBundle(name, version, manifest, spec, files ?? new Dictionary<string, string>(StringComparer.Ordinal), type.AssemblyQualifiedName);
    }

    private static void RegisterOperations(Type type, string name, string title, AppOperation[] operations)
    {
        var componentId = new ComponentId("app." + name);
        var signalMap = ScreenSignals.For(type);
        var specs = operations.Select(op =>
        {
            var alias = op.Name.Contains('.', StringComparison.Ordinal) ? op.Name : $"{name}.{op.Name}";
            var signalType = signalMap.GetValueOrDefault(alias) ?? signalMap.GetValueOrDefault(op.Name);
            var paramsJson = signalType is not null ? ToolSchemas.SchemaJsonOf(signalType) : null;
            return new OperationSpec(op.Name, op.Description, signalType, paramsJson, signalType is not null ? alias : null);
        }).ToArray();
        ScreenOperationsCatalog.Register(componentId, title, specs);
    }

    public static AppManifest FromScreenAttribute(Type type, string fallbackName)
    {
        ArgumentNullException.ThrowIfNull(type);
        var screen = type.GetCustomAttribute<ScreenAttribute>(inherit: false);
        var desc = type.GetCustomAttribute<DescriptionAttribute>(inherit: false)?.Description ?? string.Empty;
        var title = !string.IsNullOrWhiteSpace(screen?.Title) ? screen.Title! : fallbackName;
        var dock = screen is { Dock: >= 0 } ? (int?)screen.Dock : null;
        var launch = screen?.Launch ?? AppLaunch.Windowed;
        var isStudio = string.Equals(screen?.Category, "Studio", StringComparison.OrdinalIgnoreCase)
            || string.Equals(screen?.Category, "Studios", StringComparison.OrdinalIgnoreCase);
        return new AppManifest(title, desc, [], [], [], Icon: screen?.Icon, Dock: dock, Studio: isStudio, Category: screen?.Category, Launch: launch);
    }
}
