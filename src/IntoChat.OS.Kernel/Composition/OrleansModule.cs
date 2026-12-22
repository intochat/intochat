using IntoChat.OS.Capabilities.Connections.Connectors;
using IntoChat.OS.Modules;
using IntoChat.OS.Kernel.Composition.Kernel;
using IntoChat.OS.Host.Configuration;
using IntoChat.OS.Host.Cluster;
using IntoChat.OS.Host.Modules;

namespace IntoChat.OS.Kernel.Composition;

[Module(OrleansIntegrationNames.Id)]
public sealed class OrleansModule : Module, IOsModule
{
    public static int Order => -1;
    int IOsModule.Order => Order;

    public static System.Reflection.Assembly? Contracts => typeof(ICluster).Assembly;
    System.Reflection.Assembly? IOsModule.Contracts => Contracts;

    public static ModuleManifest Manifest { get; } = new(
        Provides: [],
        Requires: [],
        Needs: [],
        Settings: [Setting.Of<OrleansOptions>(IntoChat.OS.Modules.Configuration.ModuleConfiguration.ModuleOptionsSection(OrleansIntegrationNames.Id))],
        Secrets: []);

    public static IntegrationSchema Integration { get; } = IntegrationSchema.For(OrleansIntegrationNames.Id, "Orleans");

    public static ConnectorDefinition Connector => new("orleans", "Orleans", ["deployment"], ["orleans"])
    {
        Neurons = [typeof(ICluster)],
        Signals = [typeof(ClusterChanged)],
    };

    public IReadOnlyList<IntoChat.OS.Host.Orleans.ITopologyProfile> TopologyProfiles => OrleansHostWiring.TopologyProfiles;

    public static void ConfigureServices(IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        OrleansHostWiring.ConfigureServices(services, configuration);
    }

    void IOsModule.ConfigureServices(IServiceCollection services, IConfiguration configuration)
        => ConfigureServices(services, configuration);
}
