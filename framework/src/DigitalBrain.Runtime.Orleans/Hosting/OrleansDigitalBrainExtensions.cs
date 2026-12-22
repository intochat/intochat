using DigitalBrain.Engine;
using DigitalBrain.Engine.Physics;
using DigitalBrain.Engine.Runtime;
using DigitalBrain.Runtime.Orleans.Neurons;
using DigitalBrain.Runtime.Orleans.Persistence;
using DigitalBrain.Runtime.Orleans.Placement;
using DigitalBrain.Runtime.Orleans.Serialization;
using DigitalBrain.Runtime.Orleans.Streams;
using DigitalBrain.Runtime.Orleans.Topology;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;

namespace DigitalBrain.Runtime.Orleans.Hosting;

public sealed class OrleansBrainFactory(
    IGrainFactory grainFactory,
    INeuronRuntime neuronRuntime,
    ISignalStream signalStream,
    OrleansJsonCodec codec,
    IOptions<BrainOptions>? defaultOptions = null)
{
    public IBrain CreateBrain(BrainId brainId, BrainOptions? options = null)
        => BuildBrain(brainId, options);

    public async ValueTask<IBrain> OpenBrainAsync(BrainId brainId, BrainOptions? options = null, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        var brain = BuildBrain(brainId, options);
        _ = await brain.GetSynapsesAsync(ct);
        return brain;
    }

    private OrleansBrain BuildBrain(BrainId brainId, BrainOptions? options)
    {
        _ = options ?? defaultOptions?.Value;
        return new OrleansBrain(brainId, grainFactory, neuronRuntime, signalStream, codec);
    }
}

public static class OrleansDigitalBrainExtensions
{
    public static ISiloBuilder UseDigitalBrainOrleans(
        this ISiloBuilder siloBuilder,
        Func<BrainOptions, BrainOptions>? configureBrain = null,
        Action<OrleansJsonRegistry>? configureRegistry = null)
    {
        ArgumentNullException.ThrowIfNull(siloBuilder);

        _ = siloBuilder.AddPlacementDirector<BrainAffinePlacementStrategy, BrainAffinePlacementDirector>();
        _ = siloBuilder.ConfigureServices(services => RegisterCoreServices(services, configureBrain, configureRegistry));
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
        Func<BrainOptions, BrainOptions>? configureBrain,
        Action<OrleansJsonRegistry>? configureRegistry)
    {
        var brainOptions = configureBrain?.Invoke(new BrainOptions()) ?? new BrainOptions();
        brainOptions.Validate();
        services.TryAddSingleton(Options.Create(brainOptions));

        var registry = new OrleansJsonRegistry();
        configureRegistry?.Invoke(registry);

        services.TryAddSingleton(registry);
        services.TryAddSingleton<OrleansJsonCodec>();
        services.TryAddSingleton<OrleansNeuronRegistry>();
        services.TryAddSingleton<IBrainPersistenceStore, InMemoryBrainPersistenceStore>();
        services.TryAddSingleton<IBrainEngine>(sp => new ResonanceEngine(sp.GetRequiredService<IOptions<BrainOptions>>().Value));
        services.TryAddSingleton<INeuronRuntime, OrleansNeuronRuntime>();
        services.TryAddSingleton<ISignalStream, OrleansSignalStream>();
        services.TryAddSingleton<OrleansBrainFactory>();
    }
}
