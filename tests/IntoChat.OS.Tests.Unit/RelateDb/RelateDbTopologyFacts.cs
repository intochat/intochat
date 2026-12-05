using IntoChat.OS.Host.Configuration;
using IntoChat.OS.Kernel.AspireServer;
using IntoChat.OS.Modules.RelateDb;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace IntoChat.OS.Tests.Unit.RelateDb;

public sealed class RelateDbTopologyFacts
{
    [Theory]
    [InlineData(IntoChatOSNames.TopologyCloud, null, false)]
    [InlineData(IntoChatOSNames.TopologyCloud, "false", false)]
    [InlineData(IntoChatOSNames.TopologyCloud, "true", true)]
    [InlineData(IntoChatOSNames.TopologyLocal, null, true)]
    [InlineData(IntoChatOSNames.TopologyLocalCloud, null, true)]
    public void Relate_graphs_register_on_local_topologies_or_cloud_with_AllowInCloud_opt_in(string topology, string? allowInCloud, bool registered)
    {
        var values = new Dictionary<string, string?>
        {
            [IntoChatOSNames.TopologyKey] = topology,
        };
        if (allowInCloud is not null)
        {
            values[RelateDbModule.AllowInCloudKey] = allowInCloud;
        }

        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(values)
            .Build();
        var services = new ServiceCollection();

        RelateDbModule.ConfigureServices(services, configuration);

        Assert.Equal(registered, services.Any(d => d.ServiceType == typeof(IRelateGraphs)));
        Assert.DoesNotContain(services, d => d.ServiceType == typeof(IRelateGraph));
    }

    [Fact]
    public void Relate_studio_dashboard_stays_strictly_local_only_on_cloud_topology()
    {
        Assert.False(RelateDashboard.MapsOn(dashboard: true, IntoChatOSNames.TopologyCloud));
        Assert.True(RelateDashboard.MapsOn(dashboard: true, IntoChatOSNames.TopologyLocal));
        Assert.True(RelateDashboard.MapsOn(dashboard: true, IntoChatOSNames.TopologyLocalCloud));
    }
}
