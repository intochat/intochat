using System.Reflection;
using IntoChat.Kernel.Composition.Capabilities;
using IntoChat.Identity;
using IntoChat.Sdk.Identity;
using IntoChat.Provisioning;
using IntoChat.Software;
using IntoChat.Sdk.Connectors;
using IntoChat.Sdk.Sandbox.Hosting;
using IntoChat.Sdk.Tools;

[assembly: ComposeSoftwareCatalog]

namespace IntoChat.Kernel;

public static class RuntimeModules
{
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
        [.. All.Select(static module => module.SoftwareType?.Assembly).OfType<Assembly>().Distinct()];

    public static IServiceCollection AddRuntimeApps(this IServiceCollection services)
        => services.AddOperatingSystemApps();
}
