using DigitalBrain.Engine;
using DigitalBrain.Runtime.Orleans.Hosting;
using DigitalBrain.Runtime.Orleans.Neurons;
using DigitalBrain.Runtime.Orleans.Serialization;
using IntoChat.Host.Kernel;
using IntoChat.Host.Runtime;
using IntoChat.Invocation;
using IntoChat.Neurons;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;
using Orleans.Serialization;

namespace IntoChat.Host.Orleans;

public static class IntoChatDigitalBrainRuntimeExtensions
{
    public static ISiloBuilder UseIntoChatDigitalBrainRuntime(
        this ISiloBuilder siloBuilder,
        Action<OrleansJsonRegistry>? configureRegistry = null)
    {
        ArgumentNullException.ThrowIfNull(siloBuilder);

        _ = siloBuilder.UseDigitalBrainOrleans(configureRegistry: registry =>
        {
            var catalog = new OsNeuronTypeCatalog();
            catalog.PopulateJsonRegistry(registry);
            configureRegistry?.Invoke(registry);
        });

        _ = siloBuilder.ConfigureServices(services =>
        {
            _ = services.AddSerializer(static serializer =>
                _ = serializer.AddAssembly(typeof(IntoChatDigitalBrainRuntimeExtensions).Assembly));
            _ = services.AddIntoChatDigitalBrainRuntime(configureRegistry);
        });
        return siloBuilder;
    }

    public static IServiceCollection AddIntoChatDigitalBrainRuntime(
        this IServiceCollection services,
        Action<OrleansJsonRegistry>? configureRegistry = null)
    {
        ArgumentNullException.ThrowIfNull(services);

        RuntimeProtocol.Register(OsRuntimeBridgeJsonContext.Default);
        services.AddHostCapabilitiesAndCallerPropagation();
        services.TryAddSingleton<InMemoryNeuronStateStore>();
        services.TryAddSingleton<InMemoryNeuronRuntime>();
        services.TryAddSingleton<HostWireRegistry>();
        services.TryAddSingleton<IOptions<BrainOptions>>(
            Options.Create(new BrainOptions { Learning = new LearningOptions { EnableCausalShortcuts = true } }));
        services.TryAddSingleton<INeuronTurnDispatcher>(static _ =>
        {
            var dispatcher = new OsNeuronTurnDispatcher();
            Neuron.TurnDispatcher ??= dispatcher;
            return dispatcher;
        });

        services.TryAddSingleton<OsNeuronTypeCatalog>(static sp =>
            new OsNeuronTypeCatalog(sp.GetService<CompiledTypes>()));
        services.TryAddSingleton<DefaultBrainTopologyInitializer>();

        if (configureRegistry is not null)
        {
            services.AddSingleton(new OrleansJsonRegistryConfigurer(configureRegistry));
        }

        services.Replace(ServiceDescriptor.Singleton<OrleansJsonRegistry>(static sp =>
        {
            var registry = new OrleansJsonRegistry();
            sp.GetRequiredService<OsNeuronTypeCatalog>().PopulateJsonRegistry(registry);
            foreach (var configurer in sp.GetServices<OrleansJsonRegistryConfigurer>())
            {
                configurer.Configure(registry);
            }

            return registry;
        }));

        services.Replace(ServiceDescriptor.Singleton<OrleansNeuronRegistry>(sp =>
        {
            var catalog = sp.GetRequiredService<OsNeuronTypeCatalog>();
            var registrations = new List<NeuronFactoryRegistration>();
            foreach (var (neuronType, clrType) in catalog.GetNeuronClasses())
            {
                var capturedType = clrType;
                registrations.Add(new NeuronFactoryRegistration(
                    neuronType,
                    (provider, id) => catalog.CreateHostedNeuron(provider, id, capturedType)));
            }

            foreach (var explicitRegistration in sp.GetServices<NeuronFactoryRegistration>())
            {
                registrations.Add(explicitRegistration);
            }

            return new OrleansNeuronRegistry(registrations);
        }));

        services.TryAddSingleton<IOrleansNeuronInvoker>(static sp =>
        {
            var grainFactory = sp.GetService<IGrainFactory>();
            var codec = sp.GetService<OrleansJsonCodec>();
            var signalStream = sp.GetService<ISignalStream>();
            var heldSynapses = sp.GetService<IntoChat.Kernel.IHeldSynapses>();
            var wireRegistry = sp.GetService<HostWireRegistry>();
            if (grainFactory is not null && codec is not null)
            {
                return new OrleansDigitalBrainNeuronInvoker(grainFactory, codec, signalStream, heldSynapses, wireRegistry);
            }

            var catalog = sp.GetRequiredService<OsNeuronTypeCatalog>();
            var localRuntime = sp.GetRequiredService<InMemoryNeuronRuntime>();
            return new LocalDigitalBrainNeuronInvoker(sp, catalog, localRuntime, signalStream);
        });

        return services;
    }

    private sealed record OrleansJsonRegistryConfigurer(Action<OrleansJsonRegistry> Configure);
}
