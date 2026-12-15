using DigitalBrain.Access;
using DigitalBrain.Components;
using DigitalBrain.Kernel;
using DigitalBrain.Neurons;
using DigitalBrain.Runtime.Orleans.Storage;
using DigitalBrain.Runtime.Orleans.Synapses;
using DigitalBrain.Synapses;
using Microsoft.Extensions.Hosting;
using Orleans.Runtime;

namespace DigitalBrain.Runtime.Orleans.Hosting;

internal interface IHostNeuronContext
{
    string Caller { get; }
    string Silo { get; }
}

/// <summary>
/// Thin Orleans adapter between a plain <see cref="Neuron"/> and its hosting grain.
/// Delegates persistence/telemetry to <see cref="INeuronStore"/>, proxy creation to <see cref="NeuronProxyFactory"/>,
/// detached work to <see cref="DetachedWorkRunner"/>, and synapse validation to <see cref="SynapseSubscription"/>.
/// </summary>
internal sealed class HostNeuronContext(
    NeuronId id,
    NeuronRegistration registration,
    string silo,
    IServiceProvider services,
    TimeProvider time,
    NeuronTypeRegistry types,
    ICallerAmbient callerAmbient,
    IHostApplicationLifetime? appLifetime,
    ISignalHistory? signalHistory,
    INeuronStore store,
    NeuronProxyFactory proxies,
    HostTimers timers,
    IHostTicks ticks,
    IWires wires,
    Delivery delivery,
    IAdmission admission,
    DetachedWorkRunner detached,
    Action<Func<Task>> defer,
    Func<NeuronId, string, CancellationToken, Task<JournalRecord?>> journalReader) : INeuronContext, INeuronSeat, IHostNeuronContext
{
    internal const string CallerKey = "db.caller";

    public NeuronId Id => id;

    public IServiceProvider Services => services;

    public TimeProvider Time => time;

    public ITimers Timers => timers;

    public IReminders Reminders => timers;

    public IWires Wires => wires;

    public Delivery Delivery => delivery;

    internal IAdmission Admission => admission;

    public string? TraceId => CurrentCause.Stamp().TraceId;

    public string Caller => (RequestContext.Get(CallerKey) as string) ?? string.Empty;

    DigitalBrain.Access.Caller? INeuronContext.Caller => callerAmbient.Current;

    public string Silo => silo;

    ISignalHistory? INeuronContext.SignalHistory => signalHistory;

    public async Task<DigitalBrain.Neurons.StoredState?> ReadStoredStateAsync(NeuronId owner, string stateName, CancellationToken ct = default)
    {
        if (owner.Brain != Id.Brain) { throw new ArgumentException($"Neuron {owner} belongs to another brain than {Id}.", nameof(owner)); }
        var record = await journalReader(owner, stateName, ct).ConfigureAwait(true);
        return record is null ? null : new DigitalBrain.Neurons.StoredState(record.Bytes, record.Version);
    }

    public Task Publish(Signal signal) => store.Publish(signal);

    public Task PublishEphemeral(Signal signal) => store.PublishEphemeral(signal);

    public Task<TState?> Load<TState>() where TState : class => store.Load<TState>();

    public Task Save<TState>(TState next, IReadOnlyList<Signal> signals) where TState : class => store.Save(next, signals);

    public Task Clear() => store.Clear();

    public Type? ClassOf(string neuronType) => types.TryGet(neuronType, out var neuronClass) ? neuronClass : null;

    public T Get<T>(NeuronId target) where T : class => proxies.CreateLocal<T>(target);

    public T Get<T>(BindingTarget target) where T : class => proxies.Create<T>(target);

    public void Defer(Func<Task> work)
    {
        ArgumentNullException.ThrowIfNull(work);
        defer(work);
    }

    public bool Interrupts(Exception error)
    {
        for (var current = error; current is not null; current = current.InnerException)
        {
            if (current is SiloUnavailableException) { return true; }
        }
        return appLifetime?.ApplicationStopping.IsCancellationRequested == true;
    }

    public void Detach(Func<CancellationToken, Task> work) => detached.Run(work);

    internal void DeactivateOnIdle() => ticks.Deactivate();

    internal string[] ValidateAliases(NeuronId from, string[] aliases)
        => SynapseSubscription.Create(id, from, aliases, registration.Policy == HostPolicy.Stateless, registration.Class.FullName).Aliases;
}
