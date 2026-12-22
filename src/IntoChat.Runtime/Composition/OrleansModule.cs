using IntoChat.Capabilities.Connections.Connectors;
using IntoChat.Modules;
using IntoChat.Kernel.Composition.Kernel;
using IntoChat.Host.Configuration;
using IntoChat.Host.Cluster;
using IntoChat.Host.Modules;

namespace IntoChat.Kernel.Composition;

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

    public static IntoChat.Modules.ModuleDescriptor Descriptor { get; } = new(
        new IntoChat.Modules.Options.ModuleId(OrleansIntegrationNames.Id),
        typeof(OrleansModuleHosting),
        [],
        [],
        [typeof(ClusterChanged)])
    {
        Order = Order,
        ContractsAssembly = Contracts,
        Settings = [Setting.Of<OrleansOptions>(IntoChat.Modules.Configuration.ModuleConfiguration.ModuleOptionsSection(OrleansIntegrationNames.Id))],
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
