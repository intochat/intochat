using IntoChat.OS.Capabilities.Connections.Connectors;
using IntoChat.OS.Modules;
using IntoChat.OS.Kernel.Composition.Kernel;
using IntoChat.OS.Host.Configuration;
using IntoChat.OS.Host.Cluster;
using IntoChat.OS.Host.Modules;

namespace IntoChat.OS.Kernel.Composition;

public static class OrleansModuleHosting
{
    public const int Order = -1;

    public static System.Reflection.Assembly? Contracts => typeof(ICluster).Assembly;

    public static IntegrationSchema Integration { get; } = IntegrationSchema.For(OrleansIntegrationNames.Id, "Orleans");

    public static ConnectorDefinition Connector => new("orleans", "Orleans", ["deployment"], ["orleans"])
    {
        Neurons = [typeof(ICluster)],
        Signals = [typeof(ClusterChanged)],
    };

    public static IntoChat.OS.Modules.ModuleDescriptor Descriptor { get; } = new(
        new IntoChat.OS.Modules.Options.ModuleId(OrleansIntegrationNames.Id),
        typeof(OrleansModuleHosting),
        [],
        [],
        [typeof(ClusterChanged)])
    {
        Order = Order,
        ContractsAssembly = Contracts,
        Settings = [Setting.Of<OrleansOptions>(IntoChat.OS.Modules.Configuration.ModuleConfiguration.ModuleOptionsSection(OrleansIntegrationNames.Id))],
        Integrations = [Integration],
        Connectors = [Connector],
        ConfigureServicesAction = ConfigureServices,
    };

    public static void ConfigureServices(IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        OrleansHostWiring.ConfigureServices(services, configuration);
    }
}
