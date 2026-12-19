using System.Diagnostics;
using DigitalBrain.Access;
using DigitalBrain.Components;
using DigitalBrain.Confirmation;
using DigitalBrain.Kernel;
using DigitalBrain.Neurons;
using DigitalBrain.Operations;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace DigitalBrain.Testing;

internal sealed partial class TestNeuronContext : INeuronContext, INeuronSeat
{
    private readonly TestNeuronHost _host;
    private readonly KernelState _state;

    public TestNeuronContext(TestNeuronHost host)
    {
        _host = host;
        _state = new KernelState(
            host.Id,
            "state",
            host.Stateless,
            host.OS.Journal(host.Id.Brain),
            host.OS.Delivery.NudgeFor(host.Id.Brain),
            () => { var (t, c) = TestCause.Stamp(); return new Stamp(t, c); },
            () => host.Drop());
        Timers = new HostTimers(host);
        Reminders = new HostReminders(host);
        Wires = new Subscribing(host.Id, host.Stateless, host.OS.Delivery.For(host.Id), host.OS.Delivery.Admission, host.OS.Clock);
        Services = new NeuronServices(host.OS.Services, host.Id, CreateBindings(host));
    }

    public NeuronId Id => _host.Id;

    public IServiceProvider Services { get; }

    public TimeProvider Time => _host.OS.Clock;

    public ITimers Timers { get; }

    public IReminders Reminders { get; }

    public IWires Wires { get; }

    public string? TraceId => TestCause.Stamp().TraceId;

    public Caller? Caller => TestCallerAmbient.Instance.Current;

    ISignalHistory? INeuronContext.SignalHistory => _host.OS.Journal(Id.Brain);

    public async Task Publish(Signal signal)
    {
        ArgumentNullException.ThrowIfNull(signal);
        if (signal.GetType().IsDefined(typeof(EphemeralSignalAttribute), inherit: false))
        {
            await PublishEphemeral(signal).ConfigureAwait(false);
            return;
        }
        if (_host.OS.ActivityTap is not { IsEnabled: true } tap)
        {
            await _state.Publish(signal).ConfigureAwait(false);
            return;
        }
        var start = Stopwatch.GetTimestamp();
        await _state.Publish(signal).ConfigureAwait(false);
        RecordTap(tap, BrainActivityKind.SignalPublished, SignalAliases.Of(signal), method: null, TraceId, start, Time.GetUtcNow());
    }

    public Task PublishEphemeral(Signal signal)
    {
        ArgumentNullException.ThrowIfNull(signal);
        _host.OS.Listeners.Offered(Id, [signal]);
        return Task.CompletedTask;
    }

    public Type? ClassOf(string neuronType) => _host.OS.ClassOf(neuronType);

    public async Task<StoredState?> ReadStoredStateAsync(NeuronId owner, string stateName, CancellationToken ct = default)
    {
        if (owner.Brain != Id.Brain) { throw new ArgumentException($"Neuron {owner} belongs to another brain than {Id}.", nameof(owner)); }
        var record = await _host.ReadStoredAsync(owner, stateName, ct).ConfigureAwait(true);
        return record is null ? null : new StoredState(record.Bytes, record.Version);
    }

    public T Get<T>(NeuronId id) where T : class
    {
        if (id.Brain != Id.Brain) { throw new ArgumentException($"Neuron {id} belongs to another brain than {Id}.", nameof(id)); }
        return _host.OS.Proxy<T>(Id, id);
    }

    public T Get<T>(BindingTarget target) where T : class => target switch
    {
        BindingTarget.Local local => Get<T>(local.Neuron),
        BindingTarget.Offered offered => _host.OS.Proxy<T>(Id, offered.Neuron),
        _ => throw new NotSupportedException($"Binding target {target.GetType().Name} is not supported by this context."),
    };

    public void Defer(Func<Task> work)
    {
        ArgumentNullException.ThrowIfNull(work);
        _host.Defer(work);
    }

    public void Detach(Func<CancellationToken, Task> work)
    {
        ArgumentNullException.ThrowIfNull(work);
        _ = _host.OS.Track(Task.Run(async () =>
        {
            try { await work(CancellationToken.None).ConfigureAwait(false); }
            catch (Exception error) when (error is not OutOfMemoryException)
            {
                var logger = (_host.OS.Services?.GetService(typeof(ILoggerFactory)) as ILoggerFactory)
                    ?.CreateLogger(typeof(TestNeuronContext).FullName!)
                    ?? NullLogger.Instance;
                Warn_Detached_neuron_work_failed(logger, error);
            }
        }));
    }

    public async Task<T?> Load<T>() where T : class
    {
        if (_host.OS.ActivityTap is not { IsEnabled: true } tap)
        {
            return await _state.Load<T>().ConfigureAwait(false);
        }
        var start = Stopwatch.GetTimestamp();
        var loaded = await _state.Load<T>().ConfigureAwait(false);
        RecordTap(tap, BrainActivityKind.MemoryRead, typeof(T).Name, "Load", TraceId, start, Time.GetUtcNow());
        return loaded;
    }

    public async Task Save<T>(T next, IReadOnlyList<Signal> signals) where T : class
    {
        if (_host.OS.ActivityTap is not { IsEnabled: true } tap)
        {
            await _state.Save(next, signals).ConfigureAwait(false);
            return;
        }
        var start = Stopwatch.GetTimestamp();
        await _state.Save(next, signals).ConfigureAwait(false);
        RecordSaveActivity(tap, typeof(T).Name, signals, start);
    }

    public Task Clear() => _state.Clear();

    private NeuronBinding[] CreateBindings(TestNeuronHost host)
    {
        var runner = TestOSOperations.Runner(host.OS.Services, host.Id.Brain);
        var confirmations = host.OS.Services.GetService(typeof(IConfirmations)) as IConfirmations
            ?? host.OS.Confirmations.ForNeuron(host.Id);
        var operations = new FakeOperations(runner, Publish, confirmations);
        return
        [
            new(typeof(IOperations), (_, _) => operations),
            new(typeof(IOperationsQuery), (_, _) => operations),
            new(typeof(FakeOperations), (_, _) => operations),
            new(typeof(IConfirmations), (_, _) => confirmations),
            new(typeof(ISignalHistory), (_, id) => host.OS.Journal(id.Brain)),
        ];
    }

    private void RecordSaveActivity(IBrainActivityTap tap, string typeName, IReadOnlyList<Signal> signals, long start)
    {
        var durationUs = (long)Stopwatch.GetElapsedTime(start).TotalMicroseconds;
        var now = Time.GetUtcNow();
        var traceId = TraceId;
        tap.Record(new BrainActivityEvent(BrainActivityKind.MemoryWrite, Id.Brain, Id, Id, typeName, "Save", traceId, durationUs, IsError: false, now));
        for (var i = 0; i < signals.Count; i++)
        {
            tap.Record(new BrainActivityEvent(BrainActivityKind.SignalPublished, Id.Brain, Id, Id, SignalAliases.Of(signals[i]), null, traceId, 0, IsError: false, now));
        }
    }

    private void RecordTap(IBrainActivityTap tap, BrainActivityKind kind, string subject, string? method, string? traceId, long start, DateTimeOffset now)
        => tap.Record(new BrainActivityEvent(kind, Id.Brain, Id, Id, subject, method, traceId, (long)Stopwatch.GetElapsedTime(start).TotalMicroseconds, IsError: false, now));

    private sealed partial class HostTimers(TestNeuronHost host) : ITimers
    {
        public void Start(string name, TimeSpan due, TimeSpan? period) => host.StartTimer(name, due, period, keepAlive: false);

        public void Start(string name, TimeSpan due, TimeSpan? period, bool keepAlive) => host.StartTimer(name, due, period, keepAlive);

        public void Stop(string name) => host.StopTimer(name);
    }

    private sealed partial class HostReminders(TestNeuronHost host) : IReminders
    {
        public Task Start(string name, TimeSpan due, TimeSpan period)
        {
            host.StartReminder(name, due, period);
            return Task.CompletedTask;
        }

        public Task Stop(string name)
        {
            host.StopReminder(name);
            return Task.CompletedTask;
        }

        public Task<IReadOnlyList<string>> Names() => Task.FromResult(host.ReminderNames());
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Detached neuron work failed.")]
    private static partial void Warn_Detached_neuron_work_failed(ILogger logger, Exception exception);
}
