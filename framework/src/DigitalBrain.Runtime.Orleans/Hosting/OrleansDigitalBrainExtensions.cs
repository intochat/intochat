using DigitalBrain.Runtime.Orleans.Placement;
using DigitalBrain.Runtime.Orleans.Topology;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Orleans;
using Orleans.Hosting;

namespace DigitalBrain.Runtime.Orleans.Hosting;

public sealed class OrleansBrainFactory(IGrainFactory grainFactory, IClusterClient? clusterClient = null, IServiceProvider? services = null)
{
    public IBrain CreateBrain(BrainId brainId)
        => new OrleansBrain(brainId, grainFactory, clusterClient, services);

    public ValueTask<IBrain> OpenBrainAsync(BrainId brainId, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        return ValueTask.FromResult<IBrain>(new OrleansBrain(brainId, grainFactory, clusterClient, services));
    }
}

public static class OrleansDigitalBrainExtensions
{
    public static ISiloBuilder UseDigitalBrainOrleans(this ISiloBuilder siloBuilder, bool configureMemoryStreams = true)
    {
        ArgumentNullException.ThrowIfNull(siloBuilder);

        if (configureMemoryStreams)
        {
            _ = siloBuilder.AddMemoryStreams(BrainStorage.StreamProvider);
            _ = siloBuilder.AddMemoryGrainStorage("PubSubStore");
        }

        _ = siloBuilder.AddPlacementDirector<BrainAffinePlacementStrategy, BrainAffinePlacementDirector>();
        _ = siloBuilder.ConfigureServices(static services =>
        {
            services.TryAddSingleton<OrleansBrainFactory>();
        });
        return siloBuilder;
    }
}
