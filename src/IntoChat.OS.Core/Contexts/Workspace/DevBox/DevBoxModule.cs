using DigitalBrain.Capabilities.Http;
using DigitalBrain.Modules;
using IntoChat.OS.Host.Execution;
using IntoChat.OS.Modules.Apps.DevBox;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;

namespace IntoChat.OS.Modules.Workspace.DevBox;

[DigitalBrain.Modules.Module(ManifestName)]
public sealed class DevBoxModule : DigitalBrain.Modules.Module
{
    internal const string ManifestName = "devbox";

    public static DigitalBrain.Modules.ModuleManifest Manifest { get; } = new(
        Provides: [],
        Requires: [],
        Needs: [],
        Settings: [],
        Secrets: []);

    public static System.Reflection.Assembly? Contracts => null;

    public static void ConfigureServices(IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);

        DigitalBrain.Invocation.RuntimeProtocol.Register(DevBoxJson.Default);
        DigitalBrain.Invocation.RuntimeProtocol.Register(DevBoxWireJson.Default);
        DigitalBrain.Invocation.RuntimeProtocol.Register(IntoChat.SoftwareEngineering.Contracts.SweSignalsJsonContext.Default);

        services.TryAddSingleton(TimeProvider.System);
        services.TryAddSingleton<IProcessRunner, SystemProcessRunner>();
        services.AddEgressClient("devbox.agent", DigitalBrain.Capabilities.Http.EgressPolicy.LoopbackAllowed)
            .ConfigureHttpClient(static client => client.Timeout = TimeSpan.FromMinutes(15));
        services.AddEgressClient("devbox.slot-proxy", DigitalBrain.Capabilities.Http.EgressPolicy.Public)
            .ConfigureHttpClient(static client => client.Timeout = TimeSpan.FromMinutes(5));
        services.TryAddSingleton<DevBoxAspireLocalSupervisor>();
        services.TryAddSingleton<LocalDevBoxExecutor>();
        services.TryAddSingleton<ILocalDevBoxExecutor>(static sp => sp.GetRequiredService<LocalDevBoxExecutor>());
        services.TryAddSingleton<DevContainerSlotPoolClient>();
        services.TryAddSingleton<ICompartmentSlotPool>(static sp => sp.GetRequiredService<DevContainerSlotPoolClient>());
        services.TryAddSingleton<IOrchestratorSlotOperations>(static sp => sp.GetRequiredService<DevContainerSlotPoolClient>());
        services.TryAddSingleton<OrchestratedSlotIdleTracker>();
        services.TryAddSingleton<SlotProxyAuthBridge>();
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IHostedService, SlotProxyAuthBridgeHostedService>());
        services.TryAddSingleton<DevBoxBackendRouter>();
    }
}
