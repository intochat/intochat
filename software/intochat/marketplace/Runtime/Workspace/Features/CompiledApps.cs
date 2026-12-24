using System.Collections.Concurrent;
using System.Reflection;
using System.Runtime.CompilerServices;
using IntoChat.Modules.AI.Agents.Tools;
using IntoChat.Software;

namespace IntoChat.Modules.Apps;

internal static class CompiledApps
{
    internal readonly record struct Compiled(string Owner, AppBundle Bundle, Assembly Origin, Type AppType);

    private static readonly ConcurrentDictionary<Type, Func<AppBundle>> RegisteredBundles = new();

    private static readonly ConcurrentDictionary<Type, SoftwareDescriptor> RegisteredModules = new();

    static CompiledApps()
    {
        RegisterModule(IntoChat.BrainHost.BrainHostModule.Descriptor);
        RegisterBuiltIn(typeof(ChatShelfNeuron), ChatShelfNeuron.Bundle);
    }

    internal static void RegisterModule(SoftwareDescriptor descriptor)
    {
        ArgumentNullException.ThrowIfNull(descriptor);
        if (descriptor.SoftwareType is not null)
        {
            RegisteredModules[descriptor.SoftwareType] = descriptor;
        }
        foreach (var screen in descriptor.Screens)
        {
            ScreenOperationsCatalog.RegisterScreenType(screen.ScreenType);
        }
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
        => !string.IsNullOrWhiteSpace(typeName) && ScreenOperationsCatalog.IsRegisteredScreenType(typeName);

    internal static IEnumerable<Compiled> Of(Assembly assembly)
    {
        ArgumentNullException.ThrowIfNull(assembly);
        RuntimeHelpers.RunModuleConstructor(assembly.ManifestModule.ModuleHandle);
        var emitted = new HashSet<string>(StringComparer.Ordinal);

        foreach (var (type, factory) in RegisteredBundles.OrderBy(static kv => kv.Key.FullName, StringComparer.Ordinal))
        {
            if (type.Assembly != assembly) { continue; }
            var bundle = factory();
            if (bundle.Name.Length == 0 || !emitted.Add(bundle.Name)) { continue; }
            ScreenOperationsCatalog.RegisterScreenType(type);
            yield return new Compiled(ShippedApps.Publisher, bundle with { CompiledType = bundle.CompiledType ?? type.AssemblyQualifiedName }, assembly, type);
        }

        foreach (var descriptor in RegisteredModules.Values.Where(d => d.SoftwareType?.Assembly == assembly))
        {
            foreach (var screen in descriptor.Screens)
            {
                if (!screen.NeuronType.StartsWith("app.", StringComparison.Ordinal)) { continue; }
                if (screen.AppName.Length == 0 || !emitted.Add(screen.AppName)) { continue; }
                ScreenOperationsCatalog.RegisterScreenType(screen.ScreenType);
                yield return new Compiled(ShippedApps.Publisher, ResolveScreenBundle(screen), assembly, screen.ScreenType);
            }
        }
    }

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
