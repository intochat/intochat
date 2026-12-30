using DigitalBrain.Engine;
using DigitalBrain.Runtime.Orleans.Hosting;
using IntoChat.Invocation;
using IntoChat.Sdk.Identity.Keys;
using IntoChat.Sdk.Identity.Relay;
using IntoChat.Neurons;
using IntoChat.Sdk.Orleans.Serialization;
using IntoChat.Software;
using IntoChat.Sdk.Connectors;
using IntoChat.Sdk.Tools;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Orleans.Hosting;
using Orleans.Serialization;
using Orleans.Storage;
using Orleans.TestingHost;

namespace IntoChat.Testing;

public sealed class SoftwareSiloConfigurator<TSoftware> : ISiloConfigurator
    where TSoftware : ISoftware
{
    public void Configure(ISiloBuilder siloBuilder)
    {
        var descriptor = TSoftware.Descriptor;
        ContractGrainBridge.SetSiloDetector(static sp => sp.GetService<IGrainFactory>() is not null);

        _ = siloBuilder
            .AddMemoryGrainStorageAsDefault()
            .AddMemoryGrainStorage(BrainStorage.Store)
            .AddMemoryGrainStorage("brain-state")
            .AddMemoryGrainStorage("platform")
            .AddMemoryGrainStorage("cluster")
            .UseInMemoryReminderService()
            .AddBroadcastChannel("ai.transfer-progress")
            .UseDigitalBrainOrleans()
            .ConfigureServices(services =>
            {
                services.Replace(ServiceDescriptor.Singleton<IGrainStorageSerializer, HybridOrleansGrainStorageSerializer>());
                services.TryAddSingleton<IContractBridgeResolver, ServiceProviderContractBridgeResolver>();
                services.TryAddSingleton<INeuronProxies>(static sp => new InMemorySoftwareRuntime.BridgeNeuronProxies(sp, sp.GetService<IInvocationSink>()));
                services.TryAddSingleton<IGrainBrainResolver, SiloGrainBrainResolver>();
                services.TryAddSingleton<IGrainSignalSink, SiloGrainSignalSink>();
                RegisterLoadedOrleansAotCodecs(services);
                if (descriptor.ConfigureServicesAction is { } configure)
                {
                    configure(services, new ConfigurationBuilder().Build());
                }
            });
    }

    internal static void RegisterLoadedOrleansAotCodecs(IServiceCollection services)
    {
        foreach (var assembly in AppDomain.CurrentDomain.GetAssemblies())
        {
            if (assembly.IsDynamic)
            {
                continue;
            }

            Type[] types;
            try
            {
                types = assembly.GetTypes();
            }
            catch (System.Reflection.ReflectionTypeLoadException ex)
            {
                types = [.. ex.Types.OfType<Type>()];
            }

            foreach (var type in types)
            {
                if (!type.IsClass || !type.IsAbstract || !type.IsSealed)
                {
                    continue;
                }

                foreach (var method in type.GetMethods(System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.DeclaredOnly))
                {
                    if (!method.Name.StartsWith("Add", StringComparison.Ordinal)
                        || !method.Name.EndsWith("OrleansAotCodecs", StringComparison.Ordinal))
                    {
                        continue;
                    }

                    var parameters = method.GetParameters();
                    if (parameters.Length == 1 && parameters[0].ParameterType == typeof(IServiceCollection))
                    {
                        _ = method.Invoke(null, [services]);
                    }
                }
            }
        }
    }

    private sealed class SiloGrainBrainResolver(OrleansBrainFactory factory, IServiceProvider services) : IGrainBrainResolver
    {
        public IBrain ResolveBrain(BrainId brainId)
        {
            var brain = factory.CreateBrain(brainId);
            return new SoftwareTestHarness<TSoftware>.ContractResolvingBrain(brain, services);
        }
    }

    private sealed class SiloGrainSignalSink(ISignalStream? stream = null) : IGrainSignalSink
    {
        public Task PublishAsync(NeuronId source, Signal signal, bool ephemeral = false, CancellationToken ct = default)
            => stream is not null
                ? stream.PublishAsync(source.Brain, new Impulse<Signal>(CauseId.New(), source, signal), ct).AsTask()
                : Task.CompletedTask;
    }
}
