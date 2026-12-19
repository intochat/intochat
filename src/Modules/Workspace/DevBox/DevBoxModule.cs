using System.Reflection;
using DigitalBrain.Modules;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;

namespace IntoChat.OS.Modules.Workspace.DevBox;

public sealed class DevBoxModule : DigitalBrain.Modules.Module
{
    internal const string ManifestName = "devbox";

    public static ModuleManifest Manifest { get; } = new(
        Name: ManifestName,
        Title: "DevBox",
        Description: "Isolated code/Roslyn/Aspire runtime boundary supporting LocalDirect and OrchestratedSlot placements.",
        ConfigureServices: ConfigureServices);

    public static Assembly? Contracts => null;

    public static void ConfigureServices(IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);

        services.TryAddSingleton<DevBoxAspireLocalSupervisor>();
        services.TryAddSingleton<DevContainerSlotPoolClient>();
        services.TryAddSingleton<ICompartmentSlotPool>(static sp => sp.GetRequiredService<DevContainerSlotPoolClient>());
        services.TryAddSingleton<IOrchestratorSlotOperations>(static sp => sp.GetRequiredService<DevContainerSlotPoolClient>());
        services.TryAddSingleton<OrchestratedSlotIdleTracker>();
        services.TryAddSingleton<SlotProxyAuthBridge>();
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IHostedService, SlotProxyAuthBridgeHostedService>());
        services.TryAddSingleton<DevBoxBackendRouter>();
    }
}
