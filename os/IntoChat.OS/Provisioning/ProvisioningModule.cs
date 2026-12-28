using IntoChat.Capabilities;
using IntoChat.Sdk.Identity.Access;
using IntoChat.Host.Devices;
using IntoChat.Host.Execution;
using IntoChat.Devices;
using IntoChat.Sdk.AI.Devices;
using IntoChat.Sdk.Cloud.Devices;
using IntoChat.Sdk.Cloud.Devices.Enrollment;
using IntoChat.Sdk.Cloud.Devices.Routing;
using IntoChat.Mcp;
using IntoChat.Sdk.Tools;
using IntoChat.Tools;
using IntoChat.Software;
using IntoChat.Sdk.Connectors;
using IntoChat.Sdk.Sandbox.Hosting;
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
        services.TryAddSingleton<IntoChat.Sdk.Storage.Confinement.ILocalFolderLeaseBroker, HostAccessFolderLeaseBroker>();
        services.TryAddSingleton<IntoChat.Host.Execution.IProcessRunner, IntoChat.Host.Execution.SystemProcessRunner>();

        if (SoftwareConfiguration.IsEnabled(configuration, "intochat", McpHosting.ManifestName)) { McpHosting.ConfigureServices(services, configuration); }
        if (SoftwareConfiguration.IsEnabled(configuration, "intochat", "tools")) { ToolsHosting.ConfigureServices(services, configuration); }
    }
}
