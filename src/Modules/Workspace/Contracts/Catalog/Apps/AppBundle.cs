using System.Collections.Concurrent;
using IntoChat.OS.Components;

namespace IntoChat.OS.Modules.Apps;

public static class CompiledAppBundles
{
    private static readonly ConcurrentDictionary<Type, Func<AppBundle>> ByType = new();
    private static readonly ConcurrentDictionary<string, Type> ByName = new(StringComparer.Ordinal);

    public static void Register(Type appType, Func<AppBundle> factory)
    {
        ArgumentNullException.ThrowIfNull(appType);
        ArgumentNullException.ThrowIfNull(factory);
        ByType[appType] = factory;
        if (appType.AssemblyQualifiedName is { Length: > 0 } aqn) { ByName[aqn] = appType; }
        if (appType.FullName is { Length: > 0 } fn) { ByName[fn] = appType; }
    }

    public static bool TryGet(Type appType, out AppBundle? bundle)
    {
        if (ByType.TryGetValue(appType, out var factory))
        {
            bundle = factory();
            return true;
        }
        bundle = null;
        return false;
    }

    public static bool IsRegisteredType(string typeName) => ByName.ContainsKey(typeName);

    public static IEnumerable<(Type AppType, AppBundle Bundle)> ForAssembly(System.Reflection.Assembly assembly)
    {
        ArgumentNullException.ThrowIfNull(assembly);
        foreach (var (appType, factory) in ByType)
        {
            if (appType.Assembly == assembly)
            {
                yield return (appType, factory());
            }
        }
    }
}

public sealed record AppBundle(
    string Name,
    string Version,
    AppManifest Manifest,
    string Spec,
    Dictionary<string, string> Files,
    string? CompiledType = null)
{
    public static AppBundle FromScreen<TApp>(
        string name, string version, string? description = null, AppOperation[]? operations = null,
        AppSetting[]? settings = null, AppSlot[]? slots = null, AppToolbarEntry[]? toolbar = null,
        AppRequirements? requires = null, bool headless = false, double? sideWidth = null,
        bool studio = false, string spec = "", Dictionary<string, string>? files = null)
    {
        var type = typeof(TApp);
        var componentId = new ComponentId("app." + name);
        var component = ComponentManifests.Of(type) ?? ComponentManifests.Of(componentId);
        var baseManifest = component is { Face: not null } ? AppManifest.From(component) : FromScreenAttribute(type, name);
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
        if (operations is { Length: > 0 }) { RegisterOperations(type, name, componentId, component, operations); }
        return new AppBundle(name, version, manifest, spec, files ?? new Dictionary<string, string>(StringComparer.Ordinal), type.AssemblyQualifiedName);
    }

    private static void RegisterOperations(
        Type type, string name, ComponentId componentId, ComponentManifest? component, AppOperation[] operations)
    {
        var signalMap = IntoChat.OS.UI.ScreenSignals.For(type);
        var specs = operations.Select(op =>
        {
            var alias = op.Name.Contains('.', StringComparison.Ordinal) ? op.Name : $"{name}.{op.Name}";
            var signalType = signalMap.GetValueOrDefault(alias) ?? signalMap.GetValueOrDefault(op.Name);
            var paramsJson = signalType is not null ? IntoChat.OS.Contracts.ToolSchemas.SchemaJsonOf(signalType) : null;
            return new OperationSpec(op.Name, op.Description, signalType, paramsJson, signalType is not null ? alias : null);
        }).ToArray();
        ComponentManifests.Register(type, new ComponentManifest(componentId, Face: component?.Face, Operations: specs));
    }

    public static AppManifest FromScreenAttribute(Type type, string fallbackName)
    {
        ArgumentNullException.ThrowIfNull(type);
        var screen = System.Reflection.CustomAttributeExtensions.GetCustomAttribute<IntoChat.OS.UI.ScreenAttribute>(type, inherit: false);
        var desc = System.Reflection.CustomAttributeExtensions.GetCustomAttribute<System.ComponentModel.DescriptionAttribute>(type, inherit: false)?.Description ?? string.Empty;
        var title = !string.IsNullOrWhiteSpace(screen?.Title) ? screen.Title! : fallbackName;
        var dock = screen is { Dock: >= 0 } ? (int?)screen.Dock : null;
        var launch = screen?.Launch ?? IntoChat.OS.UI.AppLaunch.Windowed;
        var isStudio = string.Equals(screen?.Category, "Studio", StringComparison.OrdinalIgnoreCase)
            || string.Equals(screen?.Category, "Studios", StringComparison.OrdinalIgnoreCase);
        return new AppManifest(title, desc, [], [], [], Icon: screen?.Icon, Dock: dock, Studio: isStudio, Category: screen?.Category, Launch: launch);
    }
}
