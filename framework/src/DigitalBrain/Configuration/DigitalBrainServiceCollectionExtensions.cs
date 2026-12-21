using DigitalBrain.Neurons;
using DigitalBrain.Plasticity;
using DigitalBrain.Propagation;
using DigitalBrain.Streams;
using DigitalBrain.Topology;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;

namespace DigitalBrain.Configuration;

public static class DigitalBrainServiceCollectionExtensions
{
    public static IServiceCollection AddDigitalBrain(
        this IServiceCollection services,
        BrainId brainId,
        Action<BrainOptions>? configure = null)
    {
        ArgumentNullException.ThrowIfNull(services);
        EnsureValidBrainId(brainId);

        RegisterSharedValidatorsAndDefaults(services);
        var optionsBuilder = services.AddOptions<BrainOptions>(brainId.Value);
        if (configure is not null)
        {
            _ = optionsBuilder.Configure(configure);
        }

        _ = optionsBuilder.ValidateOnStart();
        RegisterBrainServices(services, brainId);
        return services;
    }

    public static IServiceCollection AddDigitalBrain(
        this IServiceCollection services,
        BrainId brainId,
        IConfiguration configurationSection)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configurationSection);
        EnsureValidBrainId(brainId);

        RegisterSharedValidatorsAndDefaults(services);
        _ = services.AddOptions<BrainOptions>(brainId.Value)
            .Bind(configurationSection)
            .ValidateOnStart();

        RegisterBrainServices(services, brainId);
        return services;
    }

    private static void EnsureValidBrainId(BrainId brainId)
    {
        if (string.IsNullOrEmpty(brainId.Value))
        {
            throw new ArgumentException("AddDigitalBrain requires a valid BrainId.", nameof(brainId));
        }
    }

    private static void RegisterSharedValidatorsAndDefaults(IServiceCollection services)
    {
        services.TryAddSingleton(TimeProvider.System);
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IValidateOptions<BrainOptions>, BrainOptionsValidator>());
    }

    private static void RegisterBrainServices(IServiceCollection services, BrainId brainId)
    {
        services.TryAddKeyedSingleton<IBrain>(brainId, (sp, _) => CreateBrainFromServices(sp, brainId));
        services.TryAddSingleton<IBrain>(sp => sp.GetRequiredKeyedService<IBrain>(brainId));
    }

    private static IBrain CreateBrainFromServices(IServiceProvider sp, BrainId brainId)
    {
        var optionsFactory = sp.GetRequiredService<IOptionsFactory<BrainOptions>>();
        var namedOptions = Options.Create(optionsFactory.Create(brainId.Value));
        var clock = sp.GetService<TimeProvider>() ?? TimeProvider.System;

        var builder = new BrainBuilder(brainId, namedOptions)
            .WithTimeProvider(clock);

        if (sp.GetKeyedService<INeuronRuntime>(brainId) is { } runtime) { _ = builder.WithNeuronRuntime(runtime); }
        if (sp.GetKeyedService<ISynapseGraph>(brainId) is { } graph) { _ = builder.WithSynapseGraph(graph); }
        if (sp.GetKeyedService<ISignalPropagator>(brainId) is { } propagator) { _ = builder.WithSignalPropagator(propagator); }
        if (sp.GetKeyedService<ISynapsePlasticity>(brainId) is { } plasticity) { _ = builder.WithPlasticity(plasticity); }
        if (sp.GetKeyedService<ISignalStream>(brainId) is { } stream) { _ = builder.WithSignalStream(stream); }

        return builder.Build();
    }
}
