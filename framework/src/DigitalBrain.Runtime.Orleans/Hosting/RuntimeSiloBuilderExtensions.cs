using System.Reflection;
using DigitalBrain.Access;
using DigitalBrain.Components;
using DigitalBrain.Kernel;
using DigitalBrain.Limits;
using DigitalBrain.Neurons;
using DigitalBrain.Runtime.Orleans.Access;
using DigitalBrain.Runtime.Orleans.Capabilities;
using DigitalBrain.Runtime.Orleans.Compute;
using DigitalBrain.Runtime.Orleans.Hosting;
using DigitalBrain.Runtime.Orleans.Signalling;
using DigitalBrain.Runtime.Orleans.Synapses;
using DigitalBrain.Runtime.Synapses;
using DigitalBrain.Units;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Orleans;
using Orleans.Hosting;
using Orleans.Runtime;

namespace DigitalBrain.Runtime.Orleans;

public static class RuntimeSiloBuilderExtensions
{
    public static ISiloBuilder AddDigitalBrainRuntime(this ISiloBuilder silo, params Assembly[] modules)
        => silo.AddDigitalBrainRuntime(null, modules);

    public static ISiloBuilder AddDigitalBrainRuntime(this ISiloBuilder silo, RuntimeOptions? options, params Assembly[] modules)
    {
        ArgumentNullException.ThrowIfNull(silo);
        ArgumentNullException.ThrowIfNull(modules);
        if (silo.Services.Any(descriptor => descriptor.ServiceType == typeof(RuntimeAdded)))
        {
            throw new InvalidOperationException("AddDigitalBrainRuntime was already called on this silo; ConfigureTopologySilo calls it once.");
        }

        silo.Services.AddSingleton(new RuntimeAdded());
        ConfigureOptions(silo.Services, options);
        _ = silo.AddNeuronHosting(modules);
        OrleansRuntimeAot.Register(silo.Services);
        RegisterSynapseRuntime(silo, modules);
        RegisterDeliveryAndAccess(silo);
        return silo;
    }

    public static ISiloBuilder AddDigitalBrainCallerPropagation(this ISiloBuilder silo)
    {
        ArgumentNullException.ThrowIfNull(silo);
        silo.Services.TryAddSingleton<ICallerAmbient>(OrleansCallerAmbient.Instance);
        silo.Services.TryAddSingleton<ICallerCarrier>(OrleansCallerAmbient.Instance);
        silo.Services.TryAddSingleton(new EdgeAuthority(OrleansCallerAmbient.Instance));
        silo.Services.TryAddEnumerable(ServiceDescriptor.Singleton<IIncomingGrainCallFilter, CallerEdgeFilter>());
        DigitalBrain.Brains.CallerAdmission.Register(OrleansCallerAmbient.Instance);
        return silo;
    }

    public static ISiloBuilder AddDigitalBrainCallFilter(this ISiloBuilder silo)
    {
        ArgumentNullException.ThrowIfNull(silo);
        silo.Services.TryAddEnumerable(ServiceDescriptor.Singleton<IIncomingGrainCallFilter, DigitalBrainCallFilter>());
        silo.Services.TryAddEnumerable(ServiceDescriptor.Singleton<IOutgoingGrainCallFilter, DigitalBrainCallFilter>());
        return silo;
    }

    private static void ConfigureOptions(IServiceCollection services, RuntimeOptions? options)
    {
        if (options is not null)
        {
            _ = services.RemoveAll<RuntimeOptions>();
            services.AddSingleton(options);
            return;
        }

        services.TryAddSingleton(RuntimeOptions.Default);
    }

    private static void RegisterSynapseRuntime(ISiloBuilder silo, Assembly[] modules)
    {
        silo.Services.TryAddSingleton<IReadOnlyList<ActionDescriptor>>(sp =>
        {
            var fromTopology = sp.GetService<TopologyContext>()?.Modules.SelectMany(m => m.Actions) ?? [];
            var fromRegistry = sp.GetRequiredService<NeuronTypeRegistry>().Actions;
            return [.. fromTopology.Concat(fromRegistry).DistinctBy(a => a.Name, StringComparer.Ordinal)];
        });
        silo.Services.TryAddSingleton<IUnitLoader>(CreateUnitLoader);
        silo.Services.TryAddSingleton(sp => (UnitLoader)sp.GetRequiredService<IUnitLoader>());
        silo.Services.TryAddSingleton<LiveBindings>();
        silo.Services.TryAddSingleton(sp => new SynapseCatalogSource(sp.GetRequiredService<NeuronTypeRegistry>().Catalog, sp.GetRequiredService<IUnitLoader>()));
        silo.Services.TryAddSingleton<ISynapseCatalogSource>(sp => sp.GetRequiredService<SynapseCatalogSource>());
        silo.Services.TryAddSingleton<IInstallHooks, OrleansInstallHooks>();
        silo.Services.TryAddSingleton(_ => SynapseCompiler.Default);
        RegisterUnitServices(silo.Services);
        _ = silo.Services.AddSingleton<ILifecycleParticipant<ISiloLifecycle>, LiveBindingsClusterListener>();
        _ = silo.Services.AddJournalPayloads(modules);
    }

    private static UnitLoader CreateUnitLoader(IServiceProvider sp)
    {
        var loader = new UnitLoader();
        loader.Loaded += (_, signals) =>
        {
            if (sp.GetService<SignalTypeMap>() is { } map)
            {
                foreach (var signal in signals) { map.Replace(signal); }
            }
        };
        loader.Unloading += (_, signals) =>
        {
            if (sp.GetService<SignalTypeMap>() is { } map)
            {
                foreach (var signal in signals)
                {
                    if (map.TryAliasOf(signal, out var alias)) { map.Unregister(alias); }
                }
            }
        };
        return loader;
    }

    private static void RegisterUnitServices(IServiceCollection services)
    {
        services.TryAddSingleton(sp => new UnitDeployer(
            sp.GetRequiredService<SynapseCompiler>(),
            sp.GetRequiredService<IUnitLoader>(),
            id => NeuronHosting.Get<ISources>(sp, id),
            id => NeuronHosting.Get<IUnitDeployment>(sp, id),
            id => NeuronHosting.Get<IInstalls>(sp, id)));
        services.TryAddSingleton(sp => new UnitResolver(
            sp.GetRequiredService<IUnitLoader>(),
            sp.GetRequiredService<ISynapseCatalogSource>(),
            sp.GetRequiredService<LiveBindings>(),
            id => NeuronHosting.Get<ISources>(sp, id),
            id => NeuronHosting.Get<IUnitDeployment>(sp, id),
            () => sp.GetRequiredService<SynapseCompiler>().ContractAbiHash,
            brain => KernelHop.Enter(brain),
            sp.GetRequiredService<UnitDeployer>()));
        services.TryAddSingleton<IUnitResolver>(sp => sp.GetRequiredService<UnitResolver>());
        services.TryAddSingleton<IUnitSourceRebuilder>(sp => sp.GetRequiredService<UnitDeployer>());
        services.TryAddSingleton<DigitalBrain.Units.ISynapseHost>(sp => sp.GetRequiredService<UnitDeployer>());
    }

    private static void RegisterDeliveryAndAccess(ISiloBuilder silo)
    {
        silo.Services.TryAddSingleton<HeldSynapses>();
        silo.Services.TryAddSingleton<IHeldSynapses>(sp => sp.GetRequiredService<HeldSynapses>());
        silo.Services.TryAddSingleton<INudge, GrainNudge>();
        silo.Services.TryAddSingleton<IAdmission, GrainAdmission>();
        _ = silo.Services.AddSingleton<ILifecycleParticipant<ISiloLifecycle>, SubscriptionSweep>();
        silo.Services.TryAddSingleton<IBrainActivityTap>(NoOpBrainActivityTap.Instance);
        silo.Services.TryAddSingleton<PublishFaults>();
        _ = silo.Services.AddSingleton<SynapseCounters>();
        _ = silo.Services.AddSingleton<DeliveryCounters>(sp => sp.GetRequiredService<SynapseCounters>());
        _ = silo.AddSynapseRetention();
        _ = silo.AddRuntimeServices();
        silo.Services.AddCapabilityBroker();
        _ = silo.AddDigitalBrainCallerPropagation();
        RegisterAccessGate(silo.Services);
        silo.Services.TryAddEnumerable(ServiceDescriptor.Singleton<IIncomingGrainCallFilter, DigitalBrainCallFilter>());
        silo.Services.TryAddEnumerable(ServiceDescriptor.Singleton<IOutgoingGrainCallFilter, DigitalBrainCallFilter>());
        silo.Services.TryAddEnumerable(ServiceDescriptor.Singleton<IOutgoingGrainCallFilter, TraceOutgoingFilter>());
    }

    private static void RegisterAccessGate(IServiceCollection services)
    {
        services.TryAddSingleton(sp => new AccessGate(
            sp.GetRequiredService<ICallerAmbient>(),
            async (target, account, ct) =>
            {
                if (string.Equals(target.Type, AccessGate.OffersType, StringComparison.Ordinal)) { return null; }
                var offers = NeuronHosting.Get<IOffers>(sp, new NeuronId(target.Brain, AccessGate.OffersType, IOffers.DefaultKey));
                using (KernelHop.Enter(target.Brain))
                {
                    return await offers.RoleOf(target, account, ct).ConfigureAwait(true);
                }
            },
            () => sp.GetServices<IAccessAdmissionStage>()));
    }

    private sealed class RuntimeAdded;
}
