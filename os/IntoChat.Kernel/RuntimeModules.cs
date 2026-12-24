using System.Reflection;
using IntoChat.Kernel.Composition.Capabilities;
using IntoChat.Modules.Identity;
using IntoChat.Provisioning;
using IntoChat.Software;

[assembly: ComposeSoftwareCatalog]

namespace IntoChat.Kernel;

public static class RuntimeModules
{
    public const string ModuleMetadataKey = "IntoChat.Module";

    public static IReadOnlyList<SoftwareDescriptor> All { get; } =
    [
        IdentityModule.Descriptor,
        ProvisioningModule.Descriptor,
        HttpConnectionHosting.Descriptor,
        .. IntoChat.Generated.CompiledSoftwareCatalog_IntoChat_Kernel.All,
    ];

    public static IReadOnlyList<SoftwareDescriptor> LocalInProcess { get; } =
        [.. All.Where(static module => module.OciImage is null && module.Isolation != SoftwareIsolation.DevContainer)];

    public static IReadOnlyList<Assembly> ComponentAssemblies { get; } =
        [.. All.Select(static module => module.SoftwareType?.Assembly).OfType<Assembly>().Distinct().Where(DeclaresModule)];

    public static bool DeclaresModule(Assembly assembly)
    {
        ArgumentNullException.ThrowIfNull(assembly);
        return assembly.GetCustomAttributes<AssemblyMetadataAttribute>()
            .Any(static entry => entry.Key == ModuleMetadataKey && string.Equals(entry.Value, "true", StringComparison.Ordinal));
    }

    public static IServiceCollection AddRuntimeApps(this IServiceCollection services)
        => services.AddOperatingSystemApps();
}
