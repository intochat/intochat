using IntoChat.Browser;
using IntoChat.Capabilities;
using IntoChat.CiRunners;
using IntoChat.Host.Configuration;
using IntoChat.Host.Devices;
using IntoChat.Modules;
using IntoChat.Modules.Cli;
using IntoChat.Modules.Configuration;
using IntoChat.Modules.Devices;
using IntoChat.Modules.Infrastructure.HostEdge;
using IntoChat.Modules.Mcp;
using IntoChat.Modules.Passenger;
using IntoChat.Modules.Tools;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace IntoChat.Provisioning;

[Module(ManifestName)]
public sealed class ProvisioningModule : IModule
{
    public const string ManifestName = "provisioning";

    public static ModuleDescriptor Descriptor { get; } = new(
        new IntoChat.Modules.Options.ModuleId(ManifestName), typeof(ProvisioningModule), ConfigureServices)
    {
        ContractsAssembly = typeof(IMcpToolConnection).Assembly,
        Provides = [Capability.Storage.V1, Capability.Tools.V1],
        Needs =
        [
            Need.HttpClient("mcp", requestsPerMinute: 120),
            Need.HttpClient(PassengerBinary.HttpClientName, requestsPerMinute: 10),
        ],
        SubModuleIds =
        [
            CiRunnersModule.ManifestName,
            BrowserModule.ManifestName,
            "host-edge",
            "cli",
            "mcp",
            "tools",
            "passenger",
        ],
        Settings =
        [
            Setting.Of<CiRunnerOptions>(ModuleConfiguration.ModuleOptionsSection(CiRunnersModule.ManifestName)),
            Setting.Of<McpModuleOptions>(ModuleConfiguration.ModuleOptionsSection(McpHosting.ManifestName)),
        ],
        Actions = McpHosting.Actions,
        Connectors = [McpHosting.Connector],
    };

    public static void ConfigureServices(IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);

        services.TryAddSingleton<IHardwareProbe, HardwareProbe>();
        services.TryAddSingleton<IConsentedFolderRootProvider, HostAccessRootProvider>();
        services.TryAddSingleton<IntoChat.Host.Execution.IProcessRunner, IntoChat.Host.Execution.SystemProcessRunner>();
        services.TryAddSingleton<IntoChat.Host.Execution.IConfinedProcessRunner>(static sp =>
            IntoChat.Host.Execution.ConfinedProcessRunners.ForCurrentPlatform(sp.GetService<Microsoft.Extensions.Logging.ILoggerFactory>()));

        HostEdgeHosting.ConfigureServices(services, configuration);
        CiRunnersModule.ConfigureServices(services, configuration);
        BrowserModule.ConfigureServices(services, configuration);
        if (LocalRunDefaults.IsEnabled(configuration, CliHosting.ManifestName)) { CliHosting.ConfigureServices(services, configuration); }
        if (LocalRunDefaults.IsEnabled(configuration, McpHosting.ManifestName)) { McpHosting.ConfigureServices(services, configuration); }
        if (LocalRunDefaults.IsEnabled(configuration, "tools")) { ToolsHosting.ConfigureServices(services, configuration); }
        if (LocalRunDefaults.IsEnabled(configuration, PassengerHosting.ManifestName)) { PassengerHosting.ConfigureServices(services, configuration); }
    }
}
