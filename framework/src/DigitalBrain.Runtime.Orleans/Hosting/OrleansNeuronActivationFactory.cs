using DigitalBrain.Access;
using DigitalBrain.Components;
using DigitalBrain.Invocation;
using DigitalBrain.Kernel;
using DigitalBrain.Neurons;
using DigitalBrain.Runtime.Orleans.Storage;
using DigitalBrain.Runtime.Orleans.Synapses;
using DigitalBrain.Units;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Orleans;
using Orleans.Runtime;

namespace DigitalBrain.Runtime.Orleans.Hosting;

internal readonly record struct ActivatedNeuron(
    Neuron Neuron,
    Type NeuronClass,
    Delivery Delivery,
    (BrainId Brain, UnitHandle Handle)? Unit);

/// <summary>
/// Composes a hosted neuron activation (registration, journal, delivery, fanout, store, and <see cref="HostNeuronContext"/>)
/// outside <see cref="NeuronHostGrainBase"/> so grain lifecycle code stays focused on dispatch and Orleans turn semantics.
/// </summary>
internal sealed class OrleansNeuronActivationFactory(
    IServiceProvider serviceProvider,
    NeuronTypeRegistry types,
    IGrainFactory grains)
{
    public async Task<ActivatedNeuron> ActivateAsync(
        NeuronId id,
        GrainId grainId,
        string expectedGrainTypeName,
        ISignalConsumer consumer,
        IHostTicks ticks,
        Action<Func<Task>> defer,
        ICallerCarrier callers,
        Func<NeuronId, NeuronRegistration, IBrainJournal, ISignalNudge, Func<Stamp>, INeuronStore>? storeFactory = null,
        CancellationToken cancellationToken = default)
    {
        (BrainId Brain, UnitHandle Handle)? unit = null;
        try
        {
            var (registration, resolvedUnit) = await ResolveRegistrationAsync(id, cancellationToken).ConfigureAwait(true);
            unit = resolvedUnit;

            var neuronClass = registration.Class;
            var expected = NeuronTypeRegistry.GrainTypeOf(registration.Policy);
            if (expected != expectedGrainTypeName)
            {
                throw new BindingException($"{neuronClass.FullName} is hosted by {expected}, not {expectedGrainTypeName}.");
            }

            var bound = new NeuronServices(serviceProvider, id, serviceProvider.GetServices<NeuronBinding>());
            var neuron = Construct(bound, neuronClass);

            var time = serviceProvider.GetKeyedService<TimeProvider>("DigitalBrain.VirtualNeuronClock")
                ?? (TimeProvider?)serviceProvider.GetService(typeof(TimeProvider))
                ?? TimeProvider.System;
            var coordinator = serviceProvider.GetService<OrleansBrainCoordinator>();
            var brainJournal = coordinator?.For(id.Brain.Value);
            IBrainJournal journal = (IBrainJournal?)brainJournal ?? UnregisteredJournal.Instance;
            IJournalView view = (IJournalView?)brainJournal ?? (IJournalView)journal;

            var payloads = serviceProvider.GetService<JournalPayloads>();
            var signalTypes = payloads?.Types;
            Func<string, Type?> signalTypeOf = alias => signalTypes is not null && signalTypes.TryResolve(alias, out var signalType) ? signalType : null;
            Func<string, Type?> neuronClassOf = neuronType => types.TryGetRegistration(neuronType, out var r) ? r.Class : null;

            var declarativeReacts = serviceProvider.GetService<DeclarativeReactsIndex>();
            var isDeclarative = declarativeReacts?.IsDeclarativeSubscriber(id) == true;
            var loggerFactory = serviceProvider.GetService<ILoggerFactory>();
            var activityTap = serviceProvider.GetService<IBrainActivityTap>();

            var delivery = await CreateDeliveryAsync(
                id, journal, view, consumer, signalTypeOf, neuronClassOf, time,
                declarativeReacts, isDeclarative, activityTap, loggerFactory, cancellationToken).ConfigureAwait(true);

            var nudge = CreateNudge(id, brainJournal, view, payloads, signalTypeOf, neuronClassOf, declarativeReacts, loggerFactory);

            var context = CreateContext(
                id, registration, bound, time, brainJournal, journal, nudge, delivery, ticks, defer, activityTap, loggerFactory, storeFactory);

            NeuronAttachment.Attach(neuron, context);
            // An activation resumes stored work: it runs as the scheduler of its brain, whoever's call woke it (owner decision 3,
            // 17 Nov). The waking call's caller is restored for the call itself.
            using (callers.Enter(Caller.OfScheduler(id.Brain)))
            {
                await NeuronAttachment.Activate(neuron, cancellationToken).ConfigureAwait(true);
            }

            return new ActivatedNeuron(neuron, neuronClass, delivery, unit);
        }
        catch
        {
            unit?.Handle.Dispose();
            throw;
        }
    }

    private async Task<(NeuronRegistration Registration, (BrainId Brain, UnitHandle Handle)? Unit)> ResolveRegistrationAsync(
        NeuronId id,
        CancellationToken cancellationToken)
    {
        if (types.TryGetRegistration(id.Type, out var registration))
        {
            return (registration, null);
        }

        var resolver = serviceProvider.GetService<UnitResolver>();
        if (resolver is not null && await resolver.Resolve(id.Brain, id.Type, UnitView.Live, cancellationToken).ConfigureAwait(true) is { } handle)
        {
            return (NeuronTypeRegistry.StateRegistration(id.Type, handle.StateOf(id.Type)), (id.Brain, handle));
        }

        throw new BindingException($"No neuron class is hosted for type '{id.Type}'.");
    }

    private async Task<Delivery> CreateDeliveryAsync(
        NeuronId id,
        IBrainJournal journal,
        IJournalView view,
        ISignalConsumer consumer,
        Func<string, Type?> signalTypeOf,
        Func<string, Type?> neuronClassOf,
        TimeProvider time,
        DeclarativeReactsIndex? declarativeReacts,
        bool isDeclarative,
        IBrainActivityTap? activityTap,
        ILoggerFactory? loggerFactory,
        CancellationToken cancellationToken)
    {
        var counters = serviceProvider.GetService<DeliveryCounters>() ?? new DeliveryCounters();
        var deliveryHub = serviceProvider.GetService<DeliveryHub>();

        Action<SignalDelivery>? observeDelivery = deliveryHub is not null || activityTap is not null
            ? observed =>
            {
                deliveryHub?.Publish(id.Brain.Value, observed);
                if (activityTap is { IsEnabled: true })
                {
                    activityTap.Record(new BrainActivityEvent(
                        BrainActivityKind.SignalDelivered,
                        id.Brain,
                        NeuronId.TryParse(observed.From, out var sourceId) ? sourceId : null,
                        id,
                        observed.Signal,
                        Method: null,
                        CurrentCause.Stamp().TraceId,
                        DurationUs: 0,
                        IsError: false,
                        time.GetUtcNow()));
                }
            }
        : null;

        var delivery = new Delivery(
            id,
            journal,
            view,
            consumer,
            signalTypeOf,
            time,
            counters,
            observe: observeDelivery,
            acceptBrainWide: isDeclarative
                ? (publisher, alias) => declarativeReacts!.Accepts(id, publisher, alias, neuronClassOf, signalTypeOf)
                : null,
            logger: loggerFactory?.CreateLogger<Delivery>());

        await delivery.Initialize(cancellationToken).ConfigureAwait(true);
        if (isDeclarative)
        {
            delivery.SeedDeclarative(declarativeReacts!.AliasesOf(id), time.GetUtcNow());
        }

        return delivery;
    }

    private Fanout CreateNudge(
        NeuronId id,
        OrleansBrainJournal? brainJournal,
        IJournalView view,
        JournalPayloads? payloads,
        Func<string, Type?> signalTypeOf,
        Func<string, Type?> neuronClassOf,
        DeclarativeReactsIndex? declarativeReacts,
        ILoggerFactory? loggerFactory)
        => brainJournal?.Fanout ?? new Fanout(
            view,
            new GrainNudge(grains, types, payloads, logger: loggerFactory?.CreateLogger<GrainNudge>(), units: serviceProvider.GetService<UnitResolver>()),
            signalTypeOf,
            (pub, sigs) => serviceProvider.GetService<Signalling.ClusterListeners>()?.Offer(pub, sigs),
            declarativeReacts,
            neuronClassOf,
            id.Brain,
            loggerFactory?.CreateLogger<Fanout>());

    private HostNeuronContext CreateContext(
        NeuronId id,
        NeuronRegistration registration,
        IServiceProvider boundServices,
        TimeProvider time,
        ISignalHistory? signalHistory,
        IBrainJournal journal,
        ISignalNudge nudge,
        Delivery delivery,
        IHostTicks ticks,
        Action<Func<Task>> defer,
        IBrainActivityTap? activityTap,
        ILoggerFactory? loggerFactory,
        Func<NeuronId, NeuronRegistration, IBrainJournal, ISignalNudge, Func<Stamp>, INeuronStore>? storeFactory = null)
    {
        var silo = serviceProvider.GetRequiredService<ILocalSiloDetails>().SiloAddress.ToString();
        var admission = new GrainAdmission(grains, types);
        var wires = new Subscribing(id, registration.Policy == HostPolicy.Stateless, delivery, admission, time);
        var timers = new HostTimers(ticks, registration);

        Func<Stamp> stamp = () => new Stamp(CurrentCause.Stamp().TraceId, CurrentCause.Stamp().CausationId);
        INeuronStore store = storeFactory is not null
            ? storeFactory(id, registration, journal, nudge, stamp)
            : journal is OrleansBrainJournal orleansJournal
                ? new OrleansNeuronStore(
                    id,
                    registration.StateName,
                    registration.Policy == HostPolicy.Stateless,
                    orleansJournal,
                    nudge,
                    stamp,
                    ticks.Deactivate)
                : new KernelNeuronStore(new KernelState(
                    id,
                    registration.StateName,
                    registration.Policy == HostPolicy.Stateless,
                    journal,
                    nudge,
                    stamp,
                    ticks.Deactivate));
        if (activityTap is not null)
        {
            store = new InstrumentedNeuronStore(store, id, activityTap, time, () => CurrentCause.Stamp().TraceId);
        }

        var proxies = new NeuronProxyFactory(
            id,
            registration.Class,
            grains,
            types,
            boundServices.GetService<IBrainTransport>(),
            activityTap,
            time);

        var detachedLogger = loggerFactory?.CreateLogger(typeof(HostNeuronContext).FullName!) ?? NullLogger.Instance;
        var detached = new DetachedWorkRunner(ticks, detachedLogger);

        var callerAmbient = boundServices.GetService<ICallerAmbient>() ?? Access.OrleansCallerAmbient.Instance;
        var appLifetime = boundServices.GetService<IHostApplicationLifetime>();

        return new HostNeuronContext(
            id,
            registration,
            silo,
            boundServices,
            time,
            types,
            callerAmbient,
            appLifetime,
            signalHistory,
            store,
            proxies,
            timers,
            ticks,
            wires,
            delivery,
            admission,
            detached,
            defer,
            (owner, stateName, ct) => journal.ReadRecord(owner, stateName, ct));
    }

    // ActivatorUtilities caches constructors per type in a process-wide map, which would pin the load context of a generated
    // (collectible) neuron class for good; a collectible class is built from its widest public constructor with services instead.
    // Generated neuron classes are UnitNeuron<TRecord>, whose single public constructor takes only services, so the choice is unambiguous.
    [System.Diagnostics.CodeAnalysis.UnconditionalSuppressMessage("Trimming", "IL2067", Justification = "Neuron classes and their public constructors are preserved at compile time by AotPreservationGenerator.")]
    [System.Diagnostics.CodeAnalysis.UnconditionalSuppressMessage("Trimming", "IL2070", Justification = "Neuron classes and their public constructors are preserved at compile time by AotPreservationGenerator.")]
    private static Neuron Construct(IServiceProvider services, Type neuronClass)
    {
        if (!neuronClass.IsCollectible) { return (Neuron)ActivatorUtilities.CreateInstance(services, neuronClass); }
        var constructor = neuronClass.GetConstructors().OrderByDescending(candidate => candidate.GetParameters().Length).First();
        return (Neuron)constructor.Invoke([.. constructor.GetParameters().Select(parameter => services.GetRequiredService(parameter.ParameterType))]);
    }
}
