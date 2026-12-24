using System.Reflection;
using IntoChat.Chat;
using IntoChat.Ino;
using IntoChat.Kernel.Composition.Capabilities;
using IntoChat.Knowledge;
using IntoChat.Marketplace;
using IntoChat.Memory;
using IntoChat.Modules.Identity;
using IntoChat.Postgres;
using IntoChat.Provisioning;
using IntoChat.Relate;
using IntoChat.Software;
using IntoChat.UI.Host;

namespace IntoChat.Kernel;

public static class RuntimeModules
{
    public const string ModuleMetadataKey = "IntoChat.Module";

    public static IReadOnlyList<SoftwareDescriptor> All { get; } =
    [
        .. new[]
        {
            IdentityModule.Descriptor,
            PostgresSoftware.Descriptor,
            RelateSoftware.Descriptor,
            ChatSoftware.Descriptor,
            MemorySoftware.Descriptor,
            MarketplacePackage.Descriptor,
            UiHostPackage.Descriptor,
            KnowledgeSoftware.Descriptor,
            InoSoftware.Descriptor,
            ProvisioningModule.Descriptor,
            HttpConnectionHosting.Descriptor,
        }.OrderBy(static m => m.Order).ThenBy(static m => m.Id.Name, StringComparer.Ordinal)
    ];

    public static IReadOnlyList<SoftwareDescriptor> LocalInProcess { get; } =
        [.. All.Where(static module => !module.RequiresContainer && module.SupportsTopology("local"))];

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
