using IntoChat.OS.Host.Configuration;
using IntoChat.OS.Modules.RelateDb;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace IntoChat.OS.Tests.Unit.RelateDb;

public sealed class RelateDbTopologyFacts
{
    [Theory]
    [InlineData(IntoChatOSNames.TopologyCloud, false)]
    [InlineData(IntoChatOSNames.TopologyLocal, true)]
    [InlineData(IntoChatOSNames.TopologyLocalCloud, true)]
    public void Only_a_local_topology_registers_the_relate_graphs(string topology, bool registered)
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { [IntoChatOSNames.TopologyKey] = topology })
            .Build();
        var services = new ServiceCollection();

        RelateDbModule.ConfigureServices(services, configuration);

        Assert.Equal(registered, services.Any(d => d.ServiceType == typeof(IRelateGraphs)));
        Assert.Equal(registered, services.Any(d => d.ServiceType == typeof(IRelateGraph)));
    }
}
