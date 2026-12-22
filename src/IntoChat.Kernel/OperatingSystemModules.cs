using System.Reflection;
using IntoChat.Kernel.AspireServer;
using IntoChat.Kernel.Composition;
using IntoChat.Kernel.Composition.Capabilities;
using IntoChat.Kernel.Http;
using IntoChat.Modules;

namespace IntoChat.Kernel;

public static partial class OperatingSystemModules
{
    public const string ModuleMetadataKey = "IntoChat.Module";

    [GeneratedModuleRegistry]
    private static partial IReadOnlyList<ModuleDescriptor> GeneratedBuiltInModules();

    private static IReadOnlyList<ModuleDescriptor> BuiltInDescriptors()
        => [.. GeneratedBuiltInModules()
            .Append(OrleansModuleHosting.Descriptor)
            .Append(HttpConnectionHosting.Descriptor)];

    public static IReadOnlyList<ModuleDescriptor> Modules { get; } = BuildCatalog(BuiltInDescriptors());

    public static IReadOnlyList<ModuleDescriptor> InProcessModules { get; } =
        [.. Modules.Where(static module => !module.RequiresContainer && module.SupportsTopology("local"))];

    public static IReadOnlyList<Assembly> ComponentAssemblies { get; } =
        [.. Modules.Select(static module => module.ModuleType.Assembly).Distinct().Where(IsComponentAssembly)];

    public static bool DeclaresModule(Assembly assembly)
    {
        ArgumentNullException.ThrowIfNull(assembly);
        return assembly.GetCustomAttributes<AssemblyMetadataAttribute>()
            .Any(entry => entry.Key is ModuleMetadataKey or "IntoChat.OS.Module" && string.Equals(entry.Value, "true", StringComparison.Ordinal));
    }

    public static IReadOnlyList<ModuleDescriptor> Discover(Assembly? root = null)
    {
        var self = typeof(OperatingSystemModules).Assembly;
        if (root is null || root == self) { return Modules; }
        var extra = root.GetCustomAttributes<IntoChatModuleAttribute>().Select(static attribute => ModuleCatalog.Resolve(attribute.ModuleType));
        return BuildCatalog(BuiltInDescriptors().Concat(extra));
    }

    public static IReadOnlyList<ModuleDescriptor> Discover(IEnumerable<Type> additionalModuleTypes)
    {
        ArgumentNullException.ThrowIfNull(additionalModuleTypes);
        return BuildCatalog(BuiltInDescriptors().Concat(additionalModuleTypes.Select(ModuleCatalog.Resolve)));
    }

    public static IReadOnlyList<ModuleDescriptor> WithWindowsEdge(Assembly? root = null) => root is null ? Modules : Discover(root);

    private static IReadOnlyList<ModuleDescriptor> BuildCatalog(IEnumerable<ModuleDescriptor> candidates)
    {
        var modules = new List<ModuleDescriptor>();
        var seen = new HashSet<Type>();
        foreach (var descriptor in candidates)
        {
            if (descriptor is not null && seen.Add(descriptor.ModuleType) && descriptor.ModuleType.Name != "SampleModule")
            {
                modules.Add(descriptor);
            }
        }

        return [.. modules.OrderBy(static m => m.Order).ThenBy(static m => m.Id.Value, StringComparer.Ordinal)];
    }

    private static bool IsComponentAssembly(Assembly assembly) => DeclaresModule(assembly);

    public static IntoChatOSServerBuilder AddOperatingSystem(this IntoChatOSServerBuilder server, IReadOnlyList<ModuleDescriptor>? modules = null)
    {
        ArgumentNullException.ThrowIfNull(server);
        var selected = modules ?? Modules;
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var module in selected)
        {
            if (seen.Add(module.Id.ToString())) { _ = server.AddModule(module); }
        }

        _ = server.ConfigureServices(services =>
        {
            _ = services.AddMeteredHttpPipelines(selected);
            _ = services.AddOperatingSystemApps();
        });
        return server;
    }
}
