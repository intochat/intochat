using DigitalBrain.Access;
using DigitalBrain.Components;
using DigitalBrain.Confirmation;
using DigitalBrain.Kernel;
using DigitalBrain.Neurons;

namespace DigitalBrain.Testing;

public sealed class InMemoryNeuronState
{
    private readonly Action<IReadOnlyList<Signal>>? _saved;
    private readonly List<Signal> _signals = [];
    private object? _value;

    public InMemoryNeuronState() { }

    internal InMemoryNeuronState(Action<IReadOnlyList<Signal>> saved) => _saved = saved;

    public IReadOnlyList<Signal> Signals => _signals;

    public bool Exists => _value is not null;

    public int Saves { get; private set; }

    public Task<T?> Load<T>() => Task.FromResult(_value is T value ? value : default);

    public Task Save<T>(T next, IReadOnlyList<Signal> signals)
    {
        ArgumentNullException.ThrowIfNull(signals);
        _value = next;
        Saves++;
        _signals.AddRange(signals);
        _saved?.Invoke(signals);
        return Task.CompletedTask;
    }

    public Task Clear()
    {
        _value = null;
        return Task.CompletedTask;
    }
}

public sealed class FakeNeuronContext : INeuronContext, INeuronSeat
{
    private readonly List<Signal> _published = [];
    private readonly List<Func<Task>> _deferred = [];
    private readonly Dictionary<string, Type> _classes = new(StringComparer.Ordinal);
    private Func<Caller?>? _hopCaller;
    private ConfirmationsNeuron? _confirmations;

    public FakeNeuronContext(NeuronId id, IServiceProvider? services = null)
    {
        Id = id;
        MemoryState = new InMemoryNeuronState(_published.AddRange);
        Synapses = new RecordingSynapses(id);
        Services = services ?? EmptyServices.Instance;
        Timers = new ManualTimers(Clock);
    }

    public NeuronId Id { get; }

    public IServiceProvider Services { get; }

    public ManualTime Clock { get; } = new();

    public TimeProvider Time => Clock;

    public InMemoryNeuronState MemoryState { get; }

    public ManualTimers Timers { get; }

    ITimers INeuronContext.Timers => Timers;

    public ManualReminders Reminders { get; } = new();

    IReminders INeuronContext.Reminders => Reminders;

    public FakeOperations Operations { get; } = new();

    public RecordingSynapses Synapses { get; }

    IWires INeuronContext.Wires => Synapses;

    public InMemorySignalHistory History { get; } = new();

    public string? TraceId { get; set; }

    public Caller? Caller { get; set; }

    Caller? INeuronContext.Caller => Caller ?? _hopCaller?.Invoke() ?? TestCallerAmbient.Instance.Current;

    public FakeNeuronProxies Proxies { get; } = new();

    ISignalHistory? INeuronContext.SignalHistory => History;

    public IReadOnlyList<Signal> Published => _published;

    public FakeNeuronContext RegisterClass(string neuronType, Type neuronClass)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(neuronType);
        ArgumentNullException.ThrowIfNull(neuronClass);
        _classes[neuronType] = neuronClass;
        return this;
    }

    public Type? ClassOf(string neuronType) => _classes.TryGetValue(neuronType, out var neuronClass) ? neuronClass : null;

    Task<TState?> INeuronSeat.Load<TState>() where TState : class => MemoryState.Load<TState>();

    Task INeuronSeat.Save<TState>(TState next, IReadOnlyList<Signal> signals) where TState : class => MemoryState.Save(next, signals);

    Task INeuronSeat.Clear() => MemoryState.Clear();

    IServiceProvider INeuronSeat.Services => Services;

    public Task Publish(Signal signal)
    {
        ArgumentNullException.ThrowIfNull(signal);
        _published.Add(signal);
        return Task.CompletedTask;
    }

    public T Get<T>(NeuronId id) where T : class
    {
        if (id == IConfirmationRequests.Of(Id.Brain) && !Proxies.Has<T>(id))
        {
            if (typeof(T) == typeof(IConfirmationRequests)) { return (T)(object)ConfirmationsTarget(); }
            if (typeof(T) == typeof(IConfirmationInbox)) { return (T)(object)ConfirmationsTarget(); }
        }
        return Proxies.Get<T>(id);
    }

    public T Get<T>(BindingTarget target) where T : class => target switch
    {
        BindingTarget.Local local => Get<T>(local.Neuron),
        BindingTarget.Offered offered => Get<T>(offered.Neuron),
        _ => throw new NotSupportedException($"Binding target {target.GetType().Name} is not supported by this context."),
    };

    private ConfirmationsNeuron ConfirmationsTarget()
    {
        if (_confirmations is not null) { return _confirmations; }
        var neuron = new ConfirmationsNeuron();
        NeuronAttachment.Attach(neuron, new FakeNeuronContext(IConfirmationRequests.Of(Id.Brain), Services)
        {
            _hopCaller = () => ((INeuronContext)this).Caller,
        });
        return _confirmations = neuron;
    }

    public void Defer(Func<Task> work)
    {
        ArgumentNullException.ThrowIfNull(work);
        _deferred.Add(work);
    }

    public async Task RunDeferred()
    {
        var work = _deferred.ToList();
        _deferred.Clear();
        foreach (var item in work) { await item().ConfigureAwait(false); }
    }
}
