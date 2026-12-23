using System.Reflection;
using IntoChat.BrainHost;
using IntoChat.Kernel.AspireServer;
using IntoChat.Kernel.Composition.Capabilities;
using IntoChat.Modules;
using IntoChat.Modules.Identity;
using IntoChat.Modules.Infrastructure;
using IntoChat.Provisioning;

namespace IntoChat.Kernel;

public static class RuntimeModules
{
    public const string ModuleMetadataKey = "IntoChat.Module";

    public static IReadOnlyList<ModuleDescriptor> All { get; } =
    [
        .. new[]
        {
            IdentityModule.Descriptor,
            InfrastructureModule.Descriptor,
            ProvisioningModule.Descriptor,
            BrainHostModule.Descriptor,
            HttpConnectionHosting.Descriptor,
        }.OrderBy(static m => m.Order).ThenBy(static m => m.Id.Value, StringComparer.Ordinal)
    ];

    public static IReadOnlyList<ModuleDescriptor> LocalInProcess { get; } =
        [.. All.Where(static module => !module.RequiresContainer && module.SupportsTopology("local"))];

    public static IReadOnlyList<Assembly> ComponentAssemblies { get; } =
        [.. All.Select(static module => module.ModuleType.Assembly).Distinct().Where(DeclaresModule)];

    public static bool DeclaresModule(Assembly assembly)
    {
        ArgumentNullException.ThrowIfNull(assembly);
        return assembly.GetCustomAttributes<AssemblyMetadataAttribute>()
            .Any(static entry => entry.Key == ModuleMetadataKey && string.Equals(entry.Value, "true", StringComparison.Ordinal));
    }

    public static IntoChatOSServerBuilder AddRuntimeModules(this IntoChatOSServerBuilder server, IReadOnlyList<ModuleDescriptor>? modules = null)
    {
        ArgumentNullException.ThrowIfNull(server);
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var module in modules ?? All)
        {
            if (seen.Add(module.Id.ToString())) { _ = server.AddModule(module); }
        }

        _ = server.ConfigureServices(static services => _ = services.AddOperatingSystemApps());
        return server;
    }
}
