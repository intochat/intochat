using System.Diagnostics.CodeAnalysis;
using System.Reflection;
using System.Runtime.CompilerServices;
using DigitalBrain.Components;
using IntoChat.OS.Host.Kernel;
using IntoChat.OS.Host.Primitives;

namespace IntoChat.OS.Modules.Apps;

internal abstract record FeatureOrigin
{
    public sealed record ModuleSource(Assembly Assembly) : FeatureOrigin;
}

internal static class CompiledApps
{
    internal readonly record struct Compiled(string Owner, AppBundle Bundle, FeatureOrigin.ModuleSource Origin, Type AppType);

    private static readonly Dictionary<Type, AppBundle> BuiltInBundles = new();
    private static readonly Dictionary<string, Type> BuiltInTypesByName = new(StringComparer.Ordinal);

    [ModuleInitializer]
    internal static void InitializeBuiltInApps()
    {
        RegisterBuiltIn(typeof(FilesBrowserNeuron), FilesBrowserNeuron.Bundle);
        RegisterBuiltIn(typeof(ChatWorkspaceNeuron), ChatWorkspaceNeuron.Bundle);
        RegisterBuiltIn(typeof(SwarmScreenNeuron), SwarmScreenNeuron.Bundle);
    }

    internal static void RegisterBuiltIn(Type appType, AppBundle bundle)
    {
        BuiltInBundles[appType] = bundle;
        if (appType.AssemblyQualifiedName is { Length: > 0 } aqn) { BuiltInTypesByName[aqn] = appType; }
        if (appType.FullName is { Length: > 0 } fn) { BuiltInTypesByName[fn] = appType; }
    }

    internal static bool IsRegisteredCompiledType(string typeName)
    {
        if (string.IsNullOrWhiteSpace(typeName)) { return false; }
        if (BuiltInTypesByName.ContainsKey(typeName)) { return true; }
        foreach (var reg in ComponentCatalog.All)
        {
            var clrType = reg switch
            {
                AppRegistration app => app.ClrType,
                ModuleRegistration mod => mod.ClrType,
                _ => null,
            };
            if (clrType is null) { continue; }
            if (string.Equals(clrType.AssemblyQualifiedName, typeName, StringComparison.Ordinal)
                || string.Equals(clrType.FullName, typeName, StringComparison.Ordinal))
            {
                return true;
            }
        }
        return false;
    }

    internal static IEnumerable<Compiled> Of(Assembly assembly)
    {
        ArgumentNullException.ThrowIfNull(assembly);
        var origin = new FeatureOrigin.ModuleSource(assembly);
        var emitted = new HashSet<string>(StringComparer.Ordinal);

        foreach (var (type, bundle) in BuiltInBundles)
        {
            if (type.Assembly != assembly || bundle.Name.Length == 0 || !emitted.Add(bundle.Name)) { continue; }
            yield return CreateCompiled(bundle.Name, type, ComponentManifests.Of(type), bundle, origin);
        }

        var apps = ComponentCatalog.All
            .OfType<AppRegistration>()
            .Where(r => r.ClrType.Assembly == assembly && r.Id.Value.StartsWith("app.", StringComparison.Ordinal))
            .OrderBy(r => r.Id.Value, StringComparer.Ordinal);

        foreach (var reg in apps)
        {
            var name = reg.Id.Value["app.".Length..];
            if (!emitted.Add(name)) { continue; }
            var component = ComponentManifests.Of(reg.ClrType) ?? ComponentManifests.Of(reg.Id);
            var overlay = BuiltInBundles.TryGetValue(reg.ClrType, out var builtIn) ? builtIn : TryReadLegacyBundle(reg.ClrType);
            if (component is null && overlay is null) { continue; }
            yield return CreateCompiled(name, reg.ClrType, component, overlay, origin);
        }
    }

    private static Compiled CreateCompiled(
        string name, Type appType, ComponentManifest? component, AppBundle? overlay, FeatureOrigin.ModuleSource origin)
    {
        var resolved = component is not null
            ? MergeWithBase(name, appType, component, overlay)
            : overlay! with { CompiledType = overlay.CompiledType ?? appType.AssemblyQualifiedName };
        return new(ShippedApps.Publisher, resolved, origin, appType);
    }

    [UnconditionalSuppressMessage("Trimming", "IL2075", Justification = "Legacy Core screens expose static Bundle until migrated out of IntoChat.OS.Core.")]
    private static AppBundle? TryReadLegacyBundle(Type clrType)
    {
        var property = clrType.GetProperty("Bundle", BindingFlags.Public | BindingFlags.Static);
        return property is { PropertyType: var kind, GetMethod: not null } && kind == typeof(AppBundle)
            ? property.GetValue(null) as AppBundle
            : null;
    }

    private static AppBundle MergeWithBase(string name, Type appType, ComponentManifest component, AppBundle? overlay)
    {
        var baseManifest = AppManifest.From(component);
        if (string.IsNullOrWhiteSpace(baseManifest.Title)) { baseManifest = baseManifest with { Title = name }; }
        if (overlay is null)
        {
            return new AppBundle(
                name, "1.0.0", baseManifest, string.Empty,
                new Dictionary<string, string>(StringComparer.Ordinal), appType.AssemblyQualifiedName);
        }

        var extra = overlay.Manifest;
        var merged = baseManifest with
        {
            Description = string.IsNullOrWhiteSpace(baseManifest.Description) ? extra.Description : baseManifest.Description,
            Operations = extra.Operations.Length > 0 ? extra.Operations : baseManifest.Operations,
            Settings = extra.Settings.Length > 0 ? extra.Settings : baseManifest.Settings,
            Slots = extra.Slots.Length > 0 ? extra.Slots : baseManifest.Slots,
            Toolbar = extra.Toolbar ?? baseManifest.Toolbar,
            Requires = extra.Requires ?? baseManifest.Requires,
            Headless = extra.Headless || baseManifest.Headless,
            SideWidth = extra.SideWidth ?? baseManifest.SideWidth,
            Studio = extra.Studio || baseManifest.Studio,
        };
        return overlay with { Manifest = merged, CompiledType = overlay.CompiledType ?? appType.AssemblyQualifiedName };
    }
}

internal sealed class CompiledAppsList(IEnumerable<CompiledAppsRegistration> registrations) : ICompiledApps
{
    public IReadOnlyList<CompiledApp> List()
    {
        var list = registrations
            .Select(r => r.Assembly)
            .Distinct()
            .SelectMany(CompiledApps.Of)
            .Select(c => new CompiledApp(c.Bundle.Name, c.Bundle, c.AppType))
            .ToList();
        return list;
    }
}

internal sealed class CatalogHostedAppTypes(FeatureCatalog catalog) : IHostedAppTypes
{
    public bool IsHostLoaded(string appKey)
    {
        if (string.IsNullOrWhiteSpace(appKey)) { return false; }
        var name = AppRef.TryParse(appKey, out var app)
            ? app.Name
            : !appKey.Contains('/') ? appKey : null;
        return name is not null && catalog.IsCompiledHostApp(name);
    }
}
