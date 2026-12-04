using System.Diagnostics;
using DigitalBrain.Components;
using DigitalBrain.Confirmation;
using DigitalBrain.Invocation;
using DigitalBrain.Kernel;
using DigitalBrain.Log;
using DigitalBrain.Neurons;
using DigitalBrain.Runtime.Orleans.Storage;
using DigitalBrain.Runtime.Orleans.Synapses;
using Microsoft.Extensions.DependencyInjection;
using Orleans;
using Orleans.Runtime;

namespace DigitalBrain.Runtime.Orleans.Hosting;

internal interface IHostNeuronContext
{
    string Caller { get; }
    string Silo { get; }
}

internal sealed class HostNeuronContext : INeuronContext, INeuronSeat, IHostNeuronContext
{
    internal const string CallerKey = "db.caller";

    private readonly IServiceProvider _services;
    private readonly IGrainFactory _grains;
    private readonly NeuronTypeRegistry _types;
    private readonly NeuronRegistration _registration;
    private readonly Action<Func<Task>> _defer;
    private readonly HostTimers _timers;
    private readonly IHostTicks _ticks;
    private readonly KernelState _state;
    private readonly IBrainActivityTap? _activityTap;
    private ISignalHistory? _signalHistory;

    public HostNeuronContext(
        NeuronId id,
        GrainId grainId,
        NeuronRegistration registration,
        IServiceProvider services,
        IGrainFactory grains,
        NeuronTypeRegistry types,
        string silo,
        IHostTicks ticks,
        Action<Func<Task>> defer,
        Delivery delivery,
        IBrainJournal journal,
        ISignalNudge nudge)
    {
        Id = id;
        Silo = silo;
        _services = services;
        _grains = grains;
        _types = types;
        _registration = registration;
        _ticks = ticks;
        _defer = defer;
        Delivery = delivery;
        _activityTap = services.GetService<IBrainActivityTap>();

        Admission = new GrainAdmission(grains, types);
        var time = (TimeProvider?)services.GetService(typeof(TimeProvider)) ?? TimeProvider.System;
        Wires = new Subscribing(id, registration.Policy == HostPolicy.Stateless, delivery, Admission, time);

        _state = new KernelState(
            id,
            registration.StateName,
            registration.Policy == HostPolicy.Stateless,
            journal,
            nudge,
            () => new Stamp(CurrentCause.Stamp().TraceId, CurrentCause.Stamp().CausationId),
            () => DeactivateOnIdle());

        _timers = new HostTimers(ticks, registration);
    }

    public NeuronId Id { get; }

    public IServiceProvider Services => _services;

    public TimeProvider Time => (TimeProvider?)_services.GetService(typeof(TimeProvider)) ?? TimeProvider.System;

    public ITimers Timers => _timers;

    public IReminders Reminders => _timers;

    public IWires Wires { get; }

    public Delivery Delivery { get; }

    internal IAdmission Admission { get; }

    public string? TraceId => CurrentCause.Stamp().TraceId;

    public string Caller => (RequestContext.Get(CallerKey) as string) ?? string.Empty;

    DigitalBrain.Access.Caller? INeuronContext.Caller => _services.GetService<DigitalBrain.Access.ICallerAmbient>()?.Current ?? Access.OrleansCallerAmbient.Instance.Current;

    public string Silo { get; }

    public async Task Publish(Signal signal)
    {
        if (_activityTap is not { IsEnabled: true } tap)
        {
            await _state.Publish(signal).ConfigureAwait(true);
            return;
        }

        var start = Stopwatch.GetTimestamp();
        await _state.Publish(signal).ConfigureAwait(true);
        tap.Record(new BrainActivityEvent(
            BrainActivityKind.SignalPublished,
            Id.Brain,
            Id,
            Id,
            SignalAliases.Of(signal),
            Method: null,
            TraceId,
            (long)Stopwatch.GetElapsedTime(start).TotalMicroseconds,
            IsError: false,
            Time.GetUtcNow()));
    }

    public Task PublishEphemeral(Signal signal) => _state.PublishEphemeral(signal);

    public Type? ClassOf(string neuronType) => _types.TryGet(neuronType, out var neuronClass) ? neuronClass : null;

    ISignalHistory? INeuronContext.SignalHistory => _signalHistory ??= _services.GetService<BrainSignalHistories>()?.For(Id.Brain);

    public T Get<T>(NeuronId target) where T : class
    {
        if (target.Brain != Id.Brain) { throw new ArgumentException($"Neuron {target} belongs to another brain than {Id}.", nameof(target)); }
        return NeuronProxy.Create<T>(
            target,
            new OrleansInvocationSink(
                _grains,
                _types,
                Id,
                Access.OrleansCallerAmbient.Instance,
                callerClass: _registration.Class,
                activityTap: _activityTap,
                time: Time));
    }

    public T Get<T>(BindingTarget target) where T : class => target switch
    {
        BindingTarget.Local local => Get<T>(local.Neuron),
        BindingTarget.Offered offered => NeuronProxy.Create<T>(
            offered.Neuron,
            new OrleansInvocationSink(
                _grains,
                _types,
                Id,
                Access.OrleansCallerAmbient.Instance,
                callerClass: _registration.Class,
                transport: _services.GetService<IBrainTransport>(),
                activityTap: _activityTap,
                time: Time)),
        _ => throw new NotSupportedException($"Binding target {target.GetType().Name} is not supported by this context."),
    };

    public void Defer(Func<Task> work)
    {
        ArgumentNullException.ThrowIfNull(work);
        _defer(work);
    }

    public bool Interrupts(Exception error)
    {
        for (var current = error; current is not null; current = current.InnerException)
        {
            if (current is SiloUnavailableException) { return true; }
        }
        var stopping = _services.GetService<Microsoft.Extensions.Hosting.IHostApplicationLifetime>()?.ApplicationStopping;
        return stopping?.IsCancellationRequested == true;
    }

    public void Detach(Func<CancellationToken, Task> work)
    {
        ArgumentNullException.ThrowIfNull(work);
        _ticks.StartTimer("detached-" + Guid.NewGuid().ToString("N"), TimeSpan.FromSeconds(30), null, keepAlive: true);
        _ = Task.Run(async () =>
        {
            try
            {
                await work(CancellationToken.None).ConfigureAwait(false);
            }
            catch (Exception error) when (error is not OutOfMemoryException)
            {
                var logger = (_services?.GetService(typeof(Microsoft.Extensions.Logging.ILoggerFactory)) as Microsoft.Extensions.Logging.ILoggerFactory)
                    ?.CreateLogger(typeof(HostNeuronContext).FullName!)
                    ?? Microsoft.Extensions.Logging.Abstractions.NullLogger.Instance;
                logger.LogSwallowed(error, "Detached neuron work failed.");
            }
        });
    }

    public async Task<TState?> Load<TState>() where TState : class
    {
        if (_activityTap is not { IsEnabled: true } tap)
        {
            return await _state.Load<TState>().ConfigureAwait(true);
        }

        var start = Stopwatch.GetTimestamp();
        var loaded = await _state.Load<TState>().ConfigureAwait(true);
        tap.Record(new BrainActivityEvent(
            BrainActivityKind.MemoryRead,
            Id.Brain,
            Id,
            Id,
            typeof(TState).Name,
            Method: "Load",
            TraceId,
            (long)Stopwatch.GetElapsedTime(start).TotalMicroseconds,
            IsError: false,
            Time.GetUtcNow()));
        return loaded;
    }

    public async Task Save<TState>(TState next, IReadOnlyList<Signal> signals) where TState : class
    {
        if (_activityTap is not { IsEnabled: true } tap)
        {
            await _state.Save(next, signals).ConfigureAwait(true);
            return;
        }

        var start = Stopwatch.GetTimestamp();
        await _state.Save(next, signals).ConfigureAwait(true);
        var durationUs = (long)Stopwatch.GetElapsedTime(start).TotalMicroseconds;
        var now = Time.GetUtcNow();
        var traceId = TraceId;
        tap.Record(new BrainActivityEvent(
            BrainActivityKind.MemoryWrite,
            Id.Brain,
            Id,
            Id,
            typeof(TState).Name,
            Method: "Save",
            traceId,
            durationUs,
            IsError: false,
            now));
        for (var i = 0; i < signals.Count; i++)
        {
            tap.Record(new BrainActivityEvent(
                BrainActivityKind.SignalPublished,
                Id.Brain,
                Id,
                Id,
                SignalAliases.Of(signals[i]),
                Method: null,
                traceId,
                DurationUs: 0,
                IsError: false,
                now));
        }
    }

    public Task Clear() => _state.Clear();

    internal void DeactivateOnIdle() => _ticks.Deactivate();

    internal string[] ValidateAliases(NeuronId from, string[] aliases)
    {
        ArgumentNullException.ThrowIfNull(aliases);
        if (_registration.Policy == HostPolicy.Stateless)
        {
            throw new InvalidOperationException($"{_registration.Class.FullName} is a [StatelessNeuron] class: stateless activations own no durable synapse.");
        }
        if (from == Id) { throw new ArgumentException("A neuron does not subscribe to itself.", nameof(from)); }
        if (aliases.Length == 0) { throw new ArgumentException("A synapse names at least one signal alias.", nameof(aliases)); }
        if (aliases.Any(string.IsNullOrWhiteSpace)) { throw new ArgumentException("A signal alias is empty.", nameof(aliases)); }
        if (from.Brain != Id.Brain) { throw new UnauthorizedAccessException($"Neuron {Id} may not subscribe to {from} of another brain."); }
        return [.. aliases.Distinct(StringComparer.Ordinal)];
    }
}
