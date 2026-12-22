using System.Reflection;
using IntoChat.OS.Components;
using IntoChat.OS.Host.Kernel;
using IntoChat.OS.Modules.Apps.Swarm;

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

    static CompiledApps()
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
        if (BuiltInTypesByName.ContainsKey(typeName) || CompiledAppBundles.IsRegisteredType(typeName)) { return true; }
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
            var overlay = BuiltInBundles.GetValueOrDefault(reg.ClrType)
                ?? (CompiledAppBundles.TryGet(reg.ClrType, out var registered) ? registered : null);
            if (component is null && overlay is null) { continue; }
            yield return CreateCompiled(name, reg.ClrType, component, overlay, origin);
        }

        foreach (var (type, bundle) in CompiledAppBundles.ForAssembly(assembly))
        {
            if (bundle.Name.Length == 0 || !emitted.Add(bundle.Name)) { continue; }
            yield return CreateCompiled(bundle.Name, type, ComponentManifests.Of(type), bundle, origin);
        }

        foreach (var scanned in ScanScreenTypes(assembly, emitted, origin))
        {
            yield return scanned;
        }
    }

    [System.Diagnostics.CodeAnalysis.UnconditionalSuppressMessage("Trimming", "IL2026", Justification = "Screen classes and Bundle properties are preserved by AotPreservationGenerator.")]
    [System.Diagnostics.CodeAnalysis.UnconditionalSuppressMessage("Trimming", "IL2075", Justification = "Screen classes and Bundle properties are preserved by AotPreservationGenerator.")]
    private static IEnumerable<Compiled> ScanScreenTypes(Assembly assembly, HashSet<string> emitted, FeatureOrigin.ModuleSource origin)
    {
        Type[] types;
        try { types = assembly.GetTypes(); }
        catch (ReflectionTypeLoadException ex) { types = [.. ex.Types.Where(static t => t is not null)!]; }
        foreach (var type in types.OrderBy(static t => t.FullName, StringComparer.Ordinal))
        {
            if (!type.IsClass || type.IsAbstract) { continue; }
            if (type.GetCustomAttribute<IntoChat.OS.UI.ScreenAttribute>(inherit: false) is not { } screen) { continue; }
            var neuronType = type.GetCustomAttribute<IntoChat.OS.Neurons.NeuronAttribute>(inherit: false)?.Type ?? screen.Alias;
            if (string.IsNullOrWhiteSpace(neuronType) || !neuronType.StartsWith("app.", StringComparison.Ordinal)) { continue; }
            var name = neuronType["app.".Length..];
            if (name.Length == 0 || !emitted.Add(name)) { continue; }
            var overlay = type.GetProperty("Bundle", BindingFlags.Public | BindingFlags.Static)?.GetValue(null) as AppBundle
                ?? new AppBundle(name, "1.0.0", AppBundle.FromScreenAttribute(type, name), string.Empty, new Dictionary<string, string>(StringComparer.Ordinal), type.AssemblyQualifiedName);
            yield return CreateCompiled(name, type, ComponentManifests.Of(type), overlay, origin);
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
            Title = string.IsNullOrWhiteSpace(component.Face?.Title) && !string.IsNullOrWhiteSpace(extra.Title) ? extra.Title : baseManifest.Title,
            Icon = string.IsNullOrWhiteSpace(baseManifest.Icon) ? extra.Icon : baseManifest.Icon,
            Category = string.IsNullOrWhiteSpace(component.Face?.Category) && !string.IsNullOrWhiteSpace(extra.Category) ? extra.Category : baseManifest.Category,
            Dock = baseManifest.Dock ?? extra.Dock,
            Launch = component.Face is null ? extra.Launch : baseManifest.Launch,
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
        => [.. registrations
            .Select(r => r.Assembly)
            .Append(typeof(AppsModule).Assembly)
            .Distinct()
            .SelectMany(CompiledApps.Of)
            .Select(c => new CompiledApp(c.Bundle.Name, c.Bundle.Manifest.Title))];
}

internal sealed class CatalogHostedAppTypes(FeatureCatalog catalog) : IHostedAppTypes
{
    public bool IsHostLoaded(string appKey)
    {
        if (string.IsNullOrWhiteSpace(appKey)) { return false; }
        var name = IntoChat.OS.Host.Primitives.AppRef.TryParse(appKey, out var app)
            ? app.Name
            : !appKey.Contains('/') ? appKey : null;
        return name is not null && catalog.IsCompiledHostApp(name);
    }
}
