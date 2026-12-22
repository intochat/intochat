using System.Collections.Concurrent;
using System.Reflection;
using IntoChat.OS.Components;
using IntoChat.OS.Host.Kernel;
using IntoChat.OS.Host.Modules;
using IntoChat.OS.Modules.Apps.Swarm;
using IntoChat.OS.UI;

namespace IntoChat.OS.Modules.Apps;

internal abstract record FeatureOrigin
{
    public sealed record ModuleSource(Assembly Assembly) : FeatureOrigin;
}

internal static class CompiledApps
{
    internal readonly record struct Compiled(string Owner, AppBundle Bundle, FeatureOrigin.ModuleSource Origin, Type AppType);

    private static readonly ConcurrentDictionary<Type, Func<AppBundle>> RegisteredBundles = new();

    static CompiledApps()
    {
        RegisterBuiltIn(typeof(FilesBrowserNeuron), FilesBrowserNeuron.Bundle);
        RegisterBuiltIn(typeof(ChatWorkspaceNeuron), ChatWorkspaceNeuron.Bundle);
        RegisterBuiltIn(typeof(SwarmScreenNeuron), SwarmScreenNeuron.Bundle);
    }

    internal static void RegisterBuiltIn(Type appType, AppBundle bundle)
        => Register(appType, () => bundle);

    internal static void Register(Type appType, Func<AppBundle> bundleFactory)
    {
        ArgumentNullException.ThrowIfNull(appType);
        ArgumentNullException.ThrowIfNull(bundleFactory);
        RegisteredBundles[appType] = bundleFactory;
        ScreenOperationsCatalog.RegisterScreenType(appType);
    }

    internal static bool IsRegisteredCompiledType(string typeName)
    {
        if (string.IsNullOrWhiteSpace(typeName)) { return false; }
        if (ScreenOperationsCatalog.IsRegisteredScreenType(typeName)) { return true; }
        IndexLoadedModules();
        return ScreenOperationsCatalog.IsRegisteredScreenType(typeName);
    }

    internal static IEnumerable<Compiled> Of(Assembly assembly)
    {
        ArgumentNullException.ThrowIfNull(assembly);
        var origin = new FeatureOrigin.ModuleSource(assembly);
        var emitted = new HashSet<string>(StringComparer.Ordinal);

        foreach (var (type, factory) in RegisteredBundles.OrderBy(static kv => kv.Key.FullName, StringComparer.Ordinal))
        {
            if (type.Assembly != assembly) { continue; }
            var bundle = factory();
            if (bundle.Name.Length == 0 || !emitted.Add(bundle.Name)) { continue; }
            ScreenOperationsCatalog.RegisterScreenType(type);
            yield return new Compiled(ShippedApps.Publisher, bundle with { CompiledType = bundle.CompiledType ?? type.AssemblyQualifiedName }, origin, type);
        }

        foreach (var descriptor in IntoChatModuleDescriptorsOf(assembly))
        {
            foreach (var screen in descriptor.Screens)
            {
                if (!screen.NeuronType.StartsWith("app.", StringComparison.Ordinal)) { continue; }
                if (screen.AppName.Length == 0 || !emitted.Add(screen.AppName)) { continue; }
                ScreenOperationsCatalog.RegisterScreenType(screen.ScreenType);
                var bundle = ResolveScreenBundle(screen);
                yield return new Compiled(ShippedApps.Publisher, bundle, origin, screen.ScreenType);
            }
        }
    }

    private static void IndexLoadedModules()
    {
        foreach (var assembly in AppDomain.CurrentDomain.GetAssemblies())
        {
            if (assembly.IsDynamic) { continue; }
            foreach (var descriptor in IntoChatModuleDescriptorsOf(assembly))
            {
                foreach (var screen in descriptor.Screens)
                {
                    ScreenOperationsCatalog.RegisterScreenType(screen.ScreenType);
                }
            }
        }
    }

    private static IEnumerable<ModuleDescriptor> IntoChatModuleDescriptorsOf(Assembly assembly)
        => assembly.GetCustomAttributes<IntoChatModuleAttribute>()
            .Select(static attr => ModuleCatalog.Resolve(attr.ModuleType));

    private static AppBundle ResolveScreenBundle(ScreenDescriptor screen)
    {
        var overlay = screen.BundleAccessor?.Invoke() as AppBundle
            ?? new AppBundle(
                screen.AppName,
                "1.0.0",
                ManifestFromDescriptor(screen),
                string.Empty,
                new Dictionary<string, string>(StringComparer.Ordinal),
                screen.ScreenType.AssemblyQualifiedName);
        return overlay with { CompiledType = overlay.CompiledType ?? screen.ScreenType.AssemblyQualifiedName };
    }

    private static AppManifest ManifestFromDescriptor(ScreenDescriptor screen)
        => new(
            screen.Title,
            screen.Description,
            [],
            [],
            [],
            Icon: screen.Icon,
            Dock: screen.Dock,
            Studio: screen.IsStudio,
            Category: screen.Category,
            Launch: (AppLaunch)screen.LaunchMode);
}

internal sealed class CompiledAppsList(ModuleInventory? inventory = null) : ICompiledApps
{
    public IReadOnlyList<CompiledApp> List()
        => [.. (inventory?.ModuleAssemblies() ?? [])
            .Append(typeof(WorkspaceModule).Assembly)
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
            : !appKey.Contains('/', StringComparison.Ordinal) ? appKey : null;
        return name is not null && catalog.IsCompiledHostApp(name);
    }
}
