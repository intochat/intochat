using DigitalBrain.Capabilities.Http;
using DigitalBrain.Invocation;
using DigitalBrain.Modules;
using IntoChat.OS.Host.Execution;
using IntoChat.OS.Modules.Apps.DevBox;
using IntoChat.SoftwareEngineering.Contracts;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;

namespace IntoChat.OS.Modules.Workspace.DevBox;

[Module(ManifestName)]
public sealed class DevBoxModule : DigitalBrain.Modules.Module
{
    internal const string ManifestName = "devbox";

    public static ModuleManifest Manifest { get; } = new(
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

        RuntimeProtocol.Register(DevBoxJson.Default);
        RuntimeProtocol.Register(DevBoxWireJson.Default);
        RuntimeProtocol.Register(SweSignalsJsonContext.Default);

        services.TryAddSingleton(TimeProvider.System);
        services.TryAddSingleton<IProcessRunner, SystemProcessRunner>();
        services.AddEgressClient("devbox.agent", EgressPolicy.LoopbackAllowed)
            .ConfigureHttpClient(static client => client.Timeout = TimeSpan.FromMinutes(15));
        services.AddEgressClient("devbox.slot-proxy", EgressPolicy.Public)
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
