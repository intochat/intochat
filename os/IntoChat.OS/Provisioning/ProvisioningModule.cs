using IntoChat.Capabilities;
using IntoChat.Host.Devices;
using IntoChat.Host.Execution;
using IntoChat.Modules.Devices;
using IntoChat.Modules.Mcp;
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

    public static SoftwareDescriptor Descriptor { get; } = new SoftwareDescriptor(new SoftwareId("intochat", ManifestName), "1.0.0")
    {
        SoftwareType = typeof(ProvisioningModule),
        ConfigureServicesAction = ConfigureServices,
        ContractsAssembly = typeof(IMcpToolConnection).Assembly,
        Provides = [Capability.Storage.V1, Capability.Tools.V1],
    }.WithConnectors(McpHosting.Connector);

    public static void ConfigureServices(IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);

        services.TryAddSingleton<IHardwareProbe, HostHardwareProbe>();
        services.TryAddSingleton<IConsentedFolderRootProvider, HostAccessRootProvider>();
        services.TryAddSingleton<IntoChat.Host.Execution.IProcessRunner, IntoChat.Host.Execution.SystemProcessRunner>();

        if (SoftwareConfiguration.IsEnabled(configuration, "intochat", McpHosting.ManifestName)) { McpHosting.ConfigureServices(services, configuration); }
        if (SoftwareConfiguration.IsEnabled(configuration, "intochat", "tools")) { ToolsHosting.ConfigureServices(services, configuration); }
    }
}
