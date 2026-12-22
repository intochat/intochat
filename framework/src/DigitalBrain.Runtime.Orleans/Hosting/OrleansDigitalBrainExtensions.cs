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
using Microsoft.Extensions.Options;

namespace DigitalBrain.Runtime.Orleans.Hosting;

public sealed class OrleansBrainFactory(
    IGrainFactory grainFactory,
    INeuronRuntime neuronRuntime,
    ISignalStream signalStream,
    OrleansJsonCodec codec,
    IOptions<BrainOptions>? defaultOptions = null,
    TimeProvider? timeProvider = null)
{
    private readonly TimeProvider _timeProvider = timeProvider ?? TimeProvider.System;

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
        => new(
            brainId,
            options ?? defaultOptions?.Value ?? BrainOptions.Default,
            grainFactory,
            neuronRuntime,
            signalStream,
            codec,
            _timeProvider);
}

public static class OrleansDigitalBrainExtensions
{
    public static ISiloBuilder UseDigitalBrainOrleans(
        this ISiloBuilder siloBuilder,
        Func<BrainOptions, BrainOptions>? configureBrain = null,
        Action<DigitalBrainJsonRegistry>? configureRegistry = null)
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
        Action<DigitalBrainJsonRegistry>? configureRegistry)
    {
        var brainOptions = (configureBrain?.Invoke(BrainOptions.Default) ?? BrainOptions.Default).Validate();
        services.TryAddSingleton(Options.Create(brainOptions));

        var registry = new DigitalBrainJsonRegistry();
        configureRegistry?.Invoke(registry);
        var jsonOptions = registry.CreateJsonSerializerOptions();

        services.TryAddSingleton(registry);
        services.TryAddSingleton(jsonOptions);
        services.TryAddSingleton<OrleansJsonCodec>();
        services.TryAddSingleton<OrleansNeuronRegistry>();
        services.TryAddSingleton<IBrainPersistenceStore, InMemoryBrainPersistenceStore>();
        services.TryAddSingleton<INeuronRuntime, OrleansNeuronRuntime>();
        services.TryAddSingleton<ISignalStream, OrleansSignalStream>();
        services.TryAddSingleton<OrleansBrainFactory>();
    }
}
