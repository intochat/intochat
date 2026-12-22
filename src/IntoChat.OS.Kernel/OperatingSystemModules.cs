using System.Reflection;
using IntoChat.OS.Modules;
using IntoChat.OS.Host.Modules;
using IntoChat.OS.Kernel.AspireServer;
using IntoChat.OS.Kernel.Http;

namespace IntoChat.OS.Kernel;

public static partial class OperatingSystemModules
{
    public const string ModuleMetadataKey = "IntoChat.OS.Module";

    [GeneratedModuleRegistry]
    private static partial IReadOnlyList<Type> GeneratedBuiltInModuleTypes();

    private static IReadOnlyList<Type> BuiltInModuleTypes()
        => [.. GeneratedBuiltInModuleTypes()
            .Append(typeof(IntoChat.OS.Modules.Microsoft.Roslyn.RoslynModule))
            .Append(typeof(IntoChat.Mesh.MeshModule))
            .Distinct()];

    public static IReadOnlyList<OsModule> Modules { get; } = BuildCatalog(BuiltInModuleTypes());

    public static IReadOnlyList<OsModule> InProcessModules { get; } = [.. Modules.Where(module => !module.RequiresContainer && module.LoadsUnder("local"))];

    public static IReadOnlyList<Assembly> ComponentAssemblies { get; } =
    [
        .. Modules.Select(static module => module.Type.Assembly).Distinct().Where(IsComponentAssembly),
    ];

    public static bool DeclaresModule(Assembly assembly)
    {
        ArgumentNullException.ThrowIfNull(assembly);
        return assembly.GetCustomAttributes<AssemblyMetadataAttribute>()
            .Any(entry => entry.Key == ModuleMetadataKey && string.Equals(entry.Value, "true", StringComparison.Ordinal));
    }

    internal static bool IsExcluded(Type type)
        => type == typeof(IntoChat.OS.Modules.Microsoft.Windows.WindowsModule) || type.Name == "SampleModule";

    public static IReadOnlyList<OsModule> Discover(Assembly? root = null)
    {
        var self = typeof(OperatingSystemModules).Assembly;
        if (root is null || root == self) { return Modules; }
        var extra = root.GetCustomAttributes<RegisteredModuleAttribute>().Select(static attribute => attribute.ModuleType);
        return BuildCatalog(BuiltInModuleTypes().Concat(extra));
    }

    public static IReadOnlyList<OsModule> Discover(IEnumerable<Type> additionalModuleTypes)
    {
        ArgumentNullException.ThrowIfNull(additionalModuleTypes);
        return BuildCatalog(BuiltInModuleTypes().Concat(additionalModuleTypes));
    }

    [System.Diagnostics.CodeAnalysis.UnconditionalSuppressMessage("Trimming", "IL2072", Justification = "BuiltInModuleTypes and RegisteredModuleAttribute types are statically preserved [Module] classes.")]
    private static IReadOnlyList<OsModule> BuildCatalog(IEnumerable<Type> candidateTypes)
    {
        var modules = new List<OsModule>();
        var seen = new HashSet<Type>();
        foreach (var type in candidateTypes)
        {
            if (seen.Add(type) && !type.IsAbstract && IsProductModule(type) && !IsExcluded(type))
            {
                modules.Add(OsModule.FromDigital(type));
            }
        }

        var companions = modules.Where(module => module.Neurons is { } neurons && neurons != module.Type).Select(module => module.Neurons!).ToHashSet();
        _ = modules.RemoveAll(module => companions.Contains(module.Type));
        return [.. modules.OrderBy(module => module.Order).ThenBy(module => module.Id.Value, StringComparer.Ordinal)];
    }

    private static bool IsComponentAssembly(Assembly assembly)
        => assembly.GetName().Name is { } name
            && name.StartsWith("IntoChat.", StringComparison.Ordinal)
            && !name.StartsWith("IntoChat.OS.", StringComparison.Ordinal)
            && !string.Equals(name, "IntoChat.OS", StringComparison.Ordinal);

    private static bool IsProductModule(Type type)
    {
        if (!typeof(IntoChat.OS.Modules.Module).IsAssignableFrom(type) || type.GetCustomAttribute<ModuleAttribute>() is null) { return false; }
        if (type == typeof(Composition.OrleansModule)
            || type == typeof(Composition.Capabilities.HttpModule)
            || type == typeof(IntoChat.OS.Modules.Identity.IdentityModule))
        {
            return true;
        }

        return DeclaresModule(type.Assembly);
    }

    public static IReadOnlyList<OsModule> WithWindowsEdge(Assembly? root = null)
    {
        var baseModules = root is null ? Modules : Discover(root);
        var windows = OsModule.FromDigital(typeof(IntoChat.OS.Modules.Microsoft.Windows.WindowsModule));
        return baseModules.Any(module => module.Type == windows.Type) ? baseModules : [.. baseModules, windows];
    }

    public static IntoChatOSServerBuilder AddOperatingSystem(this IntoChatOSServerBuilder server, IReadOnlyList<OsModule>? modules = null)
    {
        ArgumentNullException.ThrowIfNull(server);
        var selected = modules ?? Modules;
        OsModule[] builtInFeatures =
        [
            OsModule.FromDigital(typeof(IntoChat.OS.Apps.ShippedShellAppsModule)),
            OsModule.FromDigital(typeof(IntoChat.CreativeStudio.CreativeStudioModule)),
            OsModule.FromDigital(typeof(IntoChat.Markdraw.MarkdrawModule)),
            OsModule.FromDigital(typeof(IntoChat.SoftwareEngineering.SoftwareEngineeringModule)),
        ];
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var module in selected.Concat(builtInFeatures))
        {
            if (seen.Add(module.Id.ToString())) { _ = server.AddModule(module); }
        }
        _ = server.ConfigureServices(services => { _ = services.AddMeteredHttpPipelines(selected); _ = services.AddOperatingSystemApps(); });
        return server;
    }
}
