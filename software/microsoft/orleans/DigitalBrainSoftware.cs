using Orleans;
using Orleans.Concurrency;
using Orleans.Runtime;
using DigitalBrain.Runtime.Orleans.Hosting;
using IntoChat.Software;
using IntoChat.Sdk.Connectors;
using IntoChat.Sdk.Sandbox.Hosting;
using IntoChat.Sdk.Tools;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Orleans.Hosting;

namespace Microsoft.Software.Orleans;

[SoftwarePackage("intochat", "digitalbrain", "1.0.0")]
public sealed class DigitalBrainSoftware : ISoftware
{
    public static SoftwareDescriptor Descriptor { get; } = new(new SoftwareId("intochat", "digitalbrain"), "1.0.0")
    {
        SoftwareType = typeof(DigitalBrainSoftware),
        Title = "DigitalBrain Orleans Runtime",
        Description = "Decentralized DigitalBrain Neuron : Grain runtime, P2P synapses, and Orleans grain storage.",
        Isolation = SoftwareIsolation.HostTrusted,
        AllowOsNativeFallback = true,
        ConfigureServicesAction = ConfigureServices,
    };

    public static void ConfigureServices(IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);
        services.TryAddSingleton<OrleansBrainFactory>();
    }

    public static void ConfigureSilo(ISiloBuilder silo, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(silo);
        ArgumentNullException.ThrowIfNull(configuration);

        // Storage providers are configured centrally by IOrleansStorageProvider; do not hardcode memory storage here.
        _ = silo.UseDigitalBrainOrleans();
    }
}
