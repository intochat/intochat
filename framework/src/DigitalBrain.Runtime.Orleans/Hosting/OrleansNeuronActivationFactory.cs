using DigitalBrain.Access;
using DigitalBrain.Components;
using DigitalBrain.Invocation;
using DigitalBrain.Kernel;
using DigitalBrain.Neurons;
using DigitalBrain.Runtime.Orleans.Storage;
using DigitalBrain.Runtime.Orleans.Synapses;
using DigitalBrain.Units;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Orleans;
using Orleans.Runtime;

namespace DigitalBrain.Runtime.Orleans.Hosting;

internal readonly record struct ActivatedNeuron(
    Neuron Neuron,
    Type NeuronClass,
    Delivery Delivery,
    (BrainId Brain, UnitHandle Handle)? Unit);

internal sealed class OrleansNeuronActivationFactory(
    IServiceProvider serviceProvider,
    NeuronTypeRegistry types,
    IGrainFactory grains)
{
    public async Task<ActivatedNeuron> ActivateAsync(
        NeuronId id, GrainId grainId, string expectedGrainTypeName, ISignalConsumer consumer, IHostTicks ticks,
        Action<Func<Task>> defer, ICallerCarrier callers,
        Func<NeuronId, NeuronRegistration, IBrainJournal, ISignalNudge, Func<Stamp>, INeuronStore>? storeFactory = null,
        CancellationToken cancellationToken = default)
    {
        (BrainId Brain, UnitHandle Handle)? unit = null;
        try
        {
            var (registration, resolvedUnit) = await ResolveRegistrationAsync(id, cancellationToken).ConfigureAwait(true);
            unit = resolvedUnit;
            var neuronClass = EnsureGrainTypeMatches(registration, expectedGrainTypeName);
            var bound = new NeuronServices(serviceProvider, id, serviceProvider.GetServices<NeuronBinding>());
            var neuron = Construct(bound, neuronClass);
            var delivery = await ActivateNeuronContextAsync(id, registration, bound, consumer, ticks, defer, callers, storeFactory, neuron, cancellationToken).ConfigureAwait(true);
            return new ActivatedNeuron(neuron, neuronClass, delivery, unit);
        }
        catch
        {
            unit?.Handle.Dispose();
            throw;
        }
    }

    private static Type EnsureGrainTypeMatches(NeuronRegistration registration, string expectedGrainTypeName)
    {
        var expected = NeuronTypeRegistry.GrainTypeOf(registration.Policy);
        if (expected != expectedGrainTypeName)
        {
            throw new BindingException($"{registration.Class.FullName} is hosted by {expected}, not {expectedGrainTypeName}.");
        }
        return registration.Class;
    }

    private async Task<Delivery> ActivateNeuronContextAsync(
        NeuronId id, NeuronRegistration registration, NeuronServices bound, ISignalConsumer consumer, IHostTicks ticks,
        Action<Func<Task>> defer, ICallerCarrier callers,
        Func<NeuronId, NeuronRegistration, IBrainJournal, ISignalNudge, Func<Stamp>, INeuronStore>? storeFactory,
        Neuron neuron, CancellationToken cancellationToken)
    {
        var time = serviceProvider.GetKeyedService<TimeProvider>("DigitalBrain.VirtualNeuronClock")
            ?? serviceProvider.GetService<TimeProvider>() ?? TimeProvider.System;
        var brainJournal = serviceProvider.GetService<OrleansBrainCoordinator>()?.For(id.Brain.Value);
        IBrainJournal journal = (IBrainJournal?)brainJournal ?? UnregisteredJournal.Instance;
        var view = (IJournalView)journal;
        var payloads = serviceProvider.GetService<JournalPayloads>();
        var declarativeReacts = serviceProvider.GetService<DeclarativeReactsIndex>();
        var loggerFactory = serviceProvider.GetService<ILoggerFactory>();
        var activityTap = serviceProvider.GetService<IBrainActivityTap>();
        var delivery = await CreateDeliveryAsync(id, journal, view, consumer, payloads, time, declarativeReacts, activityTap, loggerFactory, cancellationToken).ConfigureAwait(true);
        var nudge = OrleansNeuronContextFactory.CreateNudge(serviceProvider, grains, types, id, brainJournal, view, payloads, declarativeReacts, loggerFactory);
        var context = OrleansNeuronContextFactory.CreateContext(
            serviceProvider, grains, types, id, registration, bound, time, brainJournal, journal, nudge, delivery, ticks, defer, activityTap, loggerFactory, storeFactory);
        NeuronAttachment.Attach(neuron, context);
        using (callers.Enter(Caller.OfScheduler(id.Brain)))
        {
            await NeuronAttachment.Activate(neuron, cancellationToken).ConfigureAwait(true);
        }
        return delivery;
    }

    private async Task<(NeuronRegistration Registration, (BrainId Brain, UnitHandle Handle)? Unit)> ResolveRegistrationAsync(
        NeuronId id, CancellationToken cancellationToken)
    {
        if (types.TryGetRegistration(id.Type, out var registration)) { return (registration, null); }
        var resolver = serviceProvider.GetService<UnitResolver>();
        if (resolver is not null && await resolver.Resolve(id.Brain, id.Type, UnitView.Live, cancellationToken).ConfigureAwait(true) is { } handle)
        {
            return (NeuronTypeRegistry.StateRegistration(id.Type, handle.StateOf(id.Type)), (id.Brain, handle));
        }
        throw new BindingException($"No neuron class is hosted for type '{id.Type}'.");
    }

    private async Task<Delivery> CreateDeliveryAsync(
        NeuronId id, IBrainJournal journal, IJournalView view, ISignalConsumer consumer, JournalPayloads? payloads,
        TimeProvider time, DeclarativeReactsIndex? declarativeReacts, IBrainActivityTap? activityTap, ILoggerFactory? loggerFactory,
        CancellationToken cancellationToken)
    {
        var signalTypes = payloads?.Types;
        Func<string, Type?> signalTypeOf = alias => signalTypes is not null && signalTypes.TryResolve(alias, out var signalType) ? signalType : null;
        Func<string, Type?> neuronClassOf = neuronType => types.TryGetRegistration(neuronType, out var r) ? r.Class : null;
        var isDeclarative = declarativeReacts?.IsDeclarativeSubscriber(id) == true;
        var delivery = new Delivery(
            id, journal, view, consumer, signalTypeOf, time,
            serviceProvider.GetService<DeliveryCounters>() ?? new DeliveryCounters(),
            CreateDeliveryObserver(id, serviceProvider.GetService<DeliveryHub>(), activityTap, time),
            isDeclarative ? (publisher, alias) => declarativeReacts!.Accepts(id, publisher, alias, neuronClassOf, signalTypeOf) : null,
            loggerFactory?.CreateLogger<Delivery>());
        await delivery.Initialize(cancellationToken).ConfigureAwait(true);
        if (isDeclarative) { delivery.SeedDeclarative(declarativeReacts!.AliasesOf(id), time.GetUtcNow()); }
        return delivery;
    }

    private static Action<SignalDelivery>? CreateDeliveryObserver(
        NeuronId id, DeliveryHub? deliveryHub, IBrainActivityTap? activityTap, TimeProvider time)
    {
        if (deliveryHub is null && activityTap is null) { return null; }
        return observed =>
        {
            deliveryHub?.Publish(id.Brain.Value, observed);
            if (activityTap is { IsEnabled: true })
            {
                activityTap.Record(new BrainActivityEvent(
                    BrainActivityKind.SignalDelivered, id.Brain,
                    NeuronId.TryParse(observed.From, out var sourceId) ? sourceId : null,
                    id, observed.Signal, Method: null, CurrentCause.Stamp().TraceId, DurationUs: 0, IsError: false, time.GetUtcNow()));
            }
        };
    }

    [System.Diagnostics.CodeAnalysis.UnconditionalSuppressMessage("Trimming", "IL2067", Justification = "Neuron classes and their public constructors are preserved at compile time by AotPreservationGenerator.")]
    [System.Diagnostics.CodeAnalysis.UnconditionalSuppressMessage("Trimming", "IL2070", Justification = "Neuron classes and their public constructors are preserved at compile time by AotPreservationGenerator.")]
    private static Neuron Construct(IServiceProvider services, Type neuronClass)
    {
        if (!neuronClass.IsCollectible) { return (Neuron)ActivatorUtilities.CreateInstance(services, neuronClass); }
        var constructor = neuronClass.GetConstructors().OrderByDescending(candidate => candidate.GetParameters().Length).First();
        return (Neuron)constructor.Invoke([.. constructor.GetParameters().Select(parameter => services.GetRequiredService(parameter.ParameterType))]);
    }
}
