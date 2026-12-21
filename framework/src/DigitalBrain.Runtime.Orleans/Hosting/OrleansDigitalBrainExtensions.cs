using System.Text.Json;
using DigitalBrain.Configuration;
using DigitalBrain.Neurons;
using DigitalBrain.Runtime.Orleans.Neurons;
using DigitalBrain.Runtime.Orleans.Persistence;
using DigitalBrain.Runtime.Orleans.Placement;
using DigitalBrain.Runtime.Orleans.Serialization;
using DigitalBrain.Runtime.Orleans.Streams;
using DigitalBrain.Serialization;
using DigitalBrain.Streams;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Orleans.Hosting;

namespace DigitalBrain.Runtime.Orleans.Hosting;

public sealed class OrleansBrainFactory(
    INeuronRuntime neuronRuntime,
    ISignalStream signalStream,
    TimeProvider? timeProvider = null)
{
    private readonly INeuronRuntime _neuronRuntime = neuronRuntime ?? throw new ArgumentNullException(nameof(neuronRuntime));
    private readonly ISignalStream _signalStream = signalStream ?? throw new ArgumentNullException(nameof(signalStream));
    private readonly TimeProvider _timeProvider = timeProvider ?? TimeProvider.System;

    public IBrain CreateBrain(BrainId brainId, BrainConfig? config = null)
        => new BrainBuilder(brainId, config)
            .WithNeuronRuntime(_neuronRuntime)
            .WithSignalStream(_signalStream)
            .WithTimeProvider(_timeProvider)
            .Build();
}

public static class OrleansDigitalBrainExtensions
{
    public static ISiloBuilder UseDigitalBrainOrleans(
        this ISiloBuilder siloBuilder,
        Action<DigitalBrainPolymorphicRegistry>? configureRegistry = null)
    {
        ArgumentNullException.ThrowIfNull(siloBuilder);

        _ = siloBuilder.AddPlacementDirector<BrainAffinePlacementStrategy, BrainAffinePlacementDirector>();
        _ = siloBuilder.AddMemoryGrainStorage("PubSubStore");
        _ = siloBuilder.AddMemoryStreams(OrleansSignalStream.PersistentStreamProviderName);
        _ = siloBuilder.AddBroadcastChannel(OrleansSignalStream.EphemeralBroadcastProviderName);

        _ = siloBuilder.ConfigureServices(services => RegisterCoreServices(services, configureRegistry));
        return siloBuilder;
    }

    private static void RegisterCoreServices(
        IServiceCollection services,
        Action<DigitalBrainPolymorphicRegistry>? configureRegistry)
    {
        var registry = new DigitalBrainPolymorphicRegistry();
        configureRegistry?.Invoke(registry);
        var options = registry.CreateJsonSerializerOptions();

        services.TryAddSingleton(registry);
        services.TryAddSingleton(options);
        services.TryAddSingleton<OrleansJsonCodec>();
        services.TryAddSingleton<OrleansNeuronRegistry>();
        services.TryAddSingleton<IBrainPersistenceStore, InMemoryBrainPersistenceStore>();
        services.TryAddSingleton<INeuronRuntime, OrleansNeuronRuntime>();
        services.TryAddSingleton<ISignalStream, OrleansSignalStream>();
        services.TryAddSingleton<OrleansBrainFactory>();
    }
}
