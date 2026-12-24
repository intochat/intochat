using DigitalBrain.Runtime.Orleans.Hosting;
using IntoChat.Software;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Orleans.TestingHost;

namespace IntoChat.Testing;

public sealed class SoftwareSiloConfigurator<TSoftware> : ISiloConfigurator
    where TSoftware : ISoftware
{
    public void Configure(ISiloBuilder siloBuilder)
    {
        var descriptor = TSoftware.Descriptor;
        _ = siloBuilder
            .UseDigitalBrainOrleans()
            .ConfigureServices(services =>
            {
                if (descriptor.ConfigureServicesAction is { } configure)
                {
                    configure(services, new ConfigurationBuilder().Build());
                }
            });
    }
}
