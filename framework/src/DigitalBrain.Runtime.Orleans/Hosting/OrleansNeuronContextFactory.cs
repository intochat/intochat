using DigitalBrain.Access;
using DigitalBrain.Invocation;
using DigitalBrain.Kernel;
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

internal static class OrleansNeuronContextFactory
{
    public static Fanout CreateNudge(
        IServiceProvider serviceProvider, IGrainFactory grains, NeuronTypeRegistry types, NeuronId id,
        OrleansBrainJournal? brainJournal, IJournalView view, JournalPayloads? payloads,
        DeclarativeReactsIndex? declarativeReacts, ILoggerFactory? loggerFactory)
    {
        if (brainJournal?.Fanout is { } existing) { return existing; }
        var signalTypes = payloads?.Types;
        return new Fanout(
            view,
            new GrainNudge(grains, types, payloads, logger: loggerFactory?.CreateLogger<GrainNudge>(), units: serviceProvider.GetService<UnitResolver>()),
            alias => signalTypes is not null && signalTypes.TryResolve(alias, out var signalType) ? signalType : null,
            (pub, sigs) => serviceProvider.GetService<Signalling.ClusterListeners>()?.Offer(pub, sigs),
            declarativeReacts,
            neuronType => types.TryGetRegistration(neuronType, out var r) ? r.Class : null,
            id.Brain,
            loggerFactory?.CreateLogger<Fanout>());
    }

    public static HostNeuronContext CreateContext(
        IServiceProvider serviceProvider, IGrainFactory grains, NeuronTypeRegistry types, NeuronId id,
        NeuronRegistration registration, IServiceProvider boundServices, TimeProvider time,
        ISignalHistory? signalHistory, IBrainJournal journal, ISignalNudge nudge, Delivery delivery,
        IHostTicks ticks, Action<Func<Task>> defer, IBrainActivityTap? activityTap, ILoggerFactory? loggerFactory,
        Func<NeuronId, NeuronRegistration, IBrainJournal, ISignalNudge, Func<Stamp>, INeuronStore>? storeFactory)
    {
        var silo = serviceProvider.GetRequiredService<ILocalSiloDetails>().SiloAddress.ToString();
        var admission = new GrainAdmission(grains, types);
        var wires = new Subscribing(id, registration.Policy == HostPolicy.Stateless, delivery, admission, time);
        var timers = new HostTimers(ticks, registration);
        var store = CreateStore(id, registration, journal, nudge, ticks, activityTap, time, storeFactory);
        var proxies = new NeuronProxyFactory(id, registration.Class, grains, types, boundServices.GetService<IBrainTransport>(), activityTap, time);
        var detached = new DetachedWorkRunner(ticks, loggerFactory?.CreateLogger(typeof(HostNeuronContext).FullName!) ?? NullLogger.Instance);
        var callerAmbient = boundServices.GetService<ICallerAmbient>() ?? Access.OrleansCallerAmbient.Instance;
        return new HostNeuronContext(
            id, registration, silo, boundServices, time, types, callerAmbient, boundServices.GetService<IHostApplicationLifetime>(),
            signalHistory, store, proxies, timers, ticks, wires, delivery, admission, detached, defer,
            (owner, stateName, ct) => journal.ReadRecord(owner, stateName, ct));
    }

    private static INeuronStore CreateStore(
        NeuronId id, NeuronRegistration registration, IBrainJournal journal, ISignalNudge nudge, IHostTicks ticks,
        IBrainActivityTap? activityTap, TimeProvider time,
        Func<NeuronId, NeuronRegistration, IBrainJournal, ISignalNudge, Func<Stamp>, INeuronStore>? storeFactory)
    {
        Func<Stamp> stamp = () => new Stamp(CurrentCause.Stamp().TraceId, CurrentCause.Stamp().CausationId);
        INeuronStore store = storeFactory is not null
            ? storeFactory(id, registration, journal, nudge, stamp)
            : journal is OrleansBrainJournal orleansJournal
                ? new OrleansNeuronStore(id, registration.StateName, registration.Policy == HostPolicy.Stateless, orleansJournal, nudge, stamp, ticks.Deactivate)
                : new KernelNeuronStore(new KernelState(id, registration.StateName, registration.Policy == HostPolicy.Stateless, journal, nudge, stamp, ticks.Deactivate));
        return activityTap is not null
            ? new InstrumentedNeuronStore(store, id, activityTap, time, () => CurrentCause.Stamp().TraceId)
            : store;
    }
}
