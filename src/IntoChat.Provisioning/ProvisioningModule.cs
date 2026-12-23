using IntoChat.Browser;
using IntoChat.Capabilities;
using IntoChat.CiRunners;
using IntoChat.Host.Devices;
using IntoChat.Host.Execution;
using IntoChat.Modules;
using IntoChat.Modules.Configuration;
using IntoChat.Modules.Devices;
using IntoChat.Modules.Mcp;
using IntoChat.Modules.Passenger;
using IntoChat.Modules.Tools;
using IntoChat.Software;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace IntoChat.Provisioning;

[SoftwarePackage("intochat", ManifestName, "1.0.0")]
public sealed class ProvisioningModule : ISoftware
{
    public const string ManifestName = "provisioning";

    public static SoftwareDescriptor Descriptor { get; } = new(new SoftwareId("intochat", ManifestName), "1.0.0")
    {
        SoftwareType = typeof(ProvisioningModule),
        ConfigureServicesAction = ConfigureServices,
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
            "mcp",
            "tools",
            "passenger",
        ],
        Settings =
        [
            Setting.Of<CiRunnerOptions>(ModuleConfiguration.ModuleOptionsSection(CiRunnersModule.ManifestName)),
            Setting.Of<McpModuleOptions>(ModuleConfiguration.ModuleOptionsSection(McpHosting.ManifestName)),
        ],
        Connectors = [McpHosting.Connector],
    };

    public static void ConfigureServices(IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);

        services.TryAddSingleton<IHardwareProbe, HostHardwareProbe>();
        services.TryAddSingleton<IConsentedFolderRootProvider, HostAccessRootProvider>();
        services.TryAddSingleton<IntoChat.Host.Execution.IProcessRunner, IntoChat.Host.Execution.SystemProcessRunner>();

        if (ModuleConfiguration.IsEnabled(configuration, CiRunnersModule.ManifestName)) { CiRunnersModule.ConfigureServices(services, configuration); }
        if (ModuleConfiguration.IsEnabled(configuration, BrowserModule.ManifestName)) { BrowserModule.ConfigureServices(services, configuration); }
        if (ModuleConfiguration.IsEnabled(configuration, McpHosting.ManifestName)) { McpHosting.ConfigureServices(services, configuration); }
        if (ModuleConfiguration.IsEnabled(configuration, "tools")) { ToolsHosting.ConfigureServices(services, configuration); }
        if (ModuleConfiguration.IsEnabled(configuration, PassengerHosting.ManifestName)) { PassengerHosting.ConfigureServices(services, configuration); }
    }
}
