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
    IBrainPersistenceStore store,
    OrleansJsonCodec codec,
    TimeProvider? timeProvider = null)
{
    private readonly INeuronRuntime _neuronRuntime = neuronRuntime ?? throw new ArgumentNullException(nameof(neuronRuntime));
    private readonly ISignalStream _signalStream = signalStream ?? throw new ArgumentNullException(nameof(signalStream));
    private readonly IBrainPersistenceStore _store = store ?? throw new ArgumentNullException(nameof(store));
    private readonly OrleansJsonCodec _codec = codec ?? throw new ArgumentNullException(nameof(codec));
    private readonly TimeProvider _timeProvider = timeProvider ?? TimeProvider.System;

    public IBrain CreateBrain(BrainId brainId, BrainConfig? config = null)
        => BuildBrain(brainId, config, new PersistedSynapseGraph(brainId, _store, _codec, _timeProvider));

    public async ValueTask<IBrain> OpenBrainAsync(BrainId brainId, BrainConfig? config = null, CancellationToken ct = default)
    {
        var graph = new PersistedSynapseGraph(brainId, _store, _codec, _timeProvider);
        await graph.HydrateAsync(ct);
        return BuildBrain(brainId, config, graph);
    }

    private Brain BuildBrain(BrainId brainId, BrainConfig? config, PersistedSynapseGraph graph)
        => new(brainId, config, _neuronRuntime, graph, _signalStream, _timeProvider);
}

public static class OrleansDigitalBrainExtensions
{
    public static ISiloBuilder UseDigitalBrainOrleans(
        this ISiloBuilder siloBuilder,
        Action<DigitalBrainJsonRegistry>? configureRegistry = null)
    {
        ArgumentNullException.ThrowIfNull(siloBuilder);

        _ = siloBuilder.AddPlacementDirector<BrainAffinePlacementStrategy, BrainAffinePlacementDirector>();
        _ = siloBuilder.AddMemoryGrainStorage("PubSubStore");
        _ = siloBuilder.AddMemoryStreams(OrleansSignalStream.PersistentStreamProviderName);

        _ = siloBuilder.ConfigureServices(services => RegisterCoreServices(services, configureRegistry));
        return siloBuilder;
    }

    public static ISiloBuilder AddDigitalBrainNeuron(
        this ISiloBuilder siloBuilder,
        string neuronType,
        Func<IServiceProvider, NeuronId, INeuron> factory)
    {
        ArgumentNullException.ThrowIfNull(siloBuilder);
        ArgumentException.ThrowIfNullOrWhiteSpace(neuronType);
        ArgumentNullException.ThrowIfNull(factory);
        _ = siloBuilder.ConfigureServices(services => services.AddSingleton(new NeuronFactoryRegistration(neuronType, factory)));
        return siloBuilder;
    }

    private static void RegisterCoreServices(
        IServiceCollection services,
        Action<DigitalBrainJsonRegistry>? configureRegistry)
    {
        var registry = new DigitalBrainJsonRegistry();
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
