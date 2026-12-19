using DigitalBrain.Capabilities;
using DigitalBrain.Kernel;
using DigitalBrain.Neurons;

namespace DigitalBrain.Testing;

public sealed class RecordingSynapses(NeuronId subscriber) : IWires
{
    private readonly List<Wire> _synapses = [];
    private readonly HashSet<Type> _brainWide = [];
    private readonly HashSet<string> _brainWideAliases = new(StringComparer.Ordinal);

    public NeuronId Subscriber { get; } = subscriber;

    public IReadOnlyList<Wire> Current => _synapses;

    public IReadOnlyCollection<Type> BrainWide => _brainWide;

    public IReadOnlyCollection<string> BrainWideAliases => _brainWideAliases;

    public Task Ensure<TSignal>(NeuronId from) where TSignal : Signal => Ensure(from, typeof(TSignal));

    public Task Ensure(NeuronId from, params Type[] signals)
    {
        ArgumentNullException.ThrowIfNull(signals);
        if (from == Subscriber) { throw new ArgumentException("A neuron does not subscribe to itself.", nameof(from)); }
        foreach (var signal in signals)
        {
            if (signal is null || !typeof(Signal).IsAssignableFrom(signal)) { throw new ArgumentException($"{signal} is not a signal type.", nameof(signals)); }
            var synapse = new Wire(from, signal, Subscriber);
            if (!_synapses.Contains(synapse)) { _synapses.Add(synapse); }
        }
        return Task.CompletedTask;
    }

    public Task Remove(NeuronId from)
    {
        _synapses.RemoveAll(synapse => synapse.From == from);
        return Task.CompletedTask;
    }

    public Task EnsureBrainWide(params Type[] signals)
    {
        ArgumentNullException.ThrowIfNull(signals);
        if (signals.Length == 0) { throw new ArgumentException("A synapse names at least one signal type.", nameof(signals)); }
        foreach (var signal in signals)
        {
            if (signal is null || !typeof(Signal).IsAssignableFrom(signal)) { throw new ArgumentException($"{signal} is not a signal type.", nameof(signals)); }
            _brainWide.Add(signal);
        }
        return Task.CompletedTask;
    }

    public Task EnsureBrainWide(IReadOnlyList<string> signalAliases)
    {
        ArgumentNullException.ThrowIfNull(signalAliases);
        if (signalAliases.Count == 0) { throw new ArgumentException("A synapse names at least one signal alias.", nameof(signalAliases)); }
        foreach (var alias in signalAliases)
        {
            if (string.IsNullOrEmpty(alias)) { throw new ArgumentException("A signal alias must not be empty.", nameof(signalAliases)); }
            _brainWideAliases.Add(alias);
        }
        return Task.CompletedTask;
    }

    public Task RemoveBrainWide()
    {
        _brainWide.Clear();
        _brainWideAliases.Clear();
        return Task.CompletedTask;
    }
}

public sealed class InMemorySignalHistory : ISignalHistory
{
    private readonly List<JournaledSignal> _entries = [];
    private long _floor = 1;

    public long Last => _entries.Count == 0 ? _floor - 1 : _entries[^1].Sequence;

    public long Append(NeuronId publisher, Signal signal, DateTimeOffset at)
    {
        ArgumentNullException.ThrowIfNull(signal);
        var sequence = Last + 1;
        _entries.Add(new JournaledSignal(publisher, sequence, signal, at));
        return sequence;
    }

    public void Trim(long floor)
    {
        _floor = Math.Max(_floor, floor);
        _entries.RemoveAll(entry => entry.Sequence < _floor);
    }

    public Task<SignalPage> Read(NeuronId publisher, long since, int limit, CancellationToken ct)
        => Task.FromResult(Page(entry => entry.Publisher == publisher, since, limit));

    public Task<SignalPage> Read(long since, int limit, CancellationToken ct)
        => Task.FromResult(Page(_ => true, since, limit));

    public Task<SignalPage> ReadTrace(string traceId, long since, int limit, CancellationToken ct)
    {
        ArgumentException.ThrowIfNullOrEmpty(traceId);
        ct.ThrowIfCancellationRequested();
        return Task.FromResult(Page(entry => entry.TraceId == traceId, since, limit));
    }

    private SignalPage Page(Func<JournaledSignal, bool> filter, long since, int limit)
    {
        SignalPage.CheckLimit(limit);
        return new SignalPage(_floor, Last, [.. _entries.Where(entry => entry.Sequence > since && filter(entry)).Take(limit)]);
    }
}

public sealed class FakeNeuronProxies : INeuronProxies
{
    private readonly Dictionary<(NeuronId, Type), object> _proxies = [];

    public FakeNeuronProxies Register<T>(NeuronId id, T instance) where T : class
    {
        ArgumentNullException.ThrowIfNull(instance);
        _proxies[(id, typeof(T))] = instance;
        return this;
    }

    internal bool Has<T>(NeuronId id) where T : class => _proxies.ContainsKey((id, typeof(T)));

    public T Get<T>(NeuronId id) where T : class
        => _proxies.TryGetValue((id, typeof(T)), out var proxy) ? (T)proxy
            : throw new KeyNotFoundException($"No {typeof(T).Name} is registered for neuron {id}.");
}

public sealed class FakeCapabilityBroker : ICapabilityBroker
{
    private readonly Dictionary<Type, List<object>> _connections = [];

    public FakeCapabilityBroker Register<TCapability>(TCapability instance, string? connectionKey = null, string? label = null) where TCapability : class
    {
        ArgumentNullException.ThrowIfNull(instance);
        if (!_connections.TryGetValue(typeof(TCapability), out var list)) { _connections[typeof(TCapability)] = list = []; }
        var key = connectionKey ?? $"{typeof(TCapability).Name}-{list.Count + 1}";
        list.Add(new CapabilityConnection<TCapability>(key, label ?? key, instance));
        return this;
    }

    public Task<TCapability> Resolve<TCapability>(BrainId brain, CancellationToken ct) where TCapability : class
    {
        var all = Connections<TCapability>();
        return all.Count == 1
            ? Task.FromResult(all[0].Capability)
            : throw new InvalidOperationException($"{typeof(TCapability).Name} has {all.Count} connections; Resolve needs exactly one, use ResolveAll.");
    }

    public Task<IReadOnlyList<CapabilityConnection<TCapability>>> ResolveAll<TCapability>(BrainId brain, CancellationToken ct) where TCapability : class
        => Task.FromResult(Connections<TCapability>());

    private IReadOnlyList<CapabilityConnection<TCapability>> Connections<TCapability>() where TCapability : class
        => _connections.TryGetValue(typeof(TCapability), out var list) ? [.. list.Cast<CapabilityConnection<TCapability>>()] : [];
}
