using System.Globalization;
using System.Runtime.CompilerServices;
using Microsoft.Extensions.DependencyInjection;
using Orleans;
using Orleans.Runtime;
using Orleans.Streams;

namespace DigitalBrain;

public abstract class Neuron : Grain, INeuron
{
    private readonly IPersistentState<SynapseTable>? _synapses;
    private NeuronId? _testId;
    private IServiceProvider? _testServices;
    private NeuronId? _parsedId;

    protected Neuron(
        [PersistentState("synapses", BrainStorage.Store)]
        IPersistentState<SynapseTable>? synapses = null)
    {
        _synapses = synapses;
    }

    public NeuronId Id
    {
        get
        {
            if (_testId is { } testId) { return testId; }
            if (_parsedId is { } parsed) { return parsed; }
            if (GrainContext is null)
            {
                return new NeuronId(new BrainId("preview"), GetType().Name, "default");
            }

            _parsedId = ParsePrimaryKey(this.GetPrimaryKeyString(), GetType().Name);
            return _parsedId.Value;
        }
    }

    protected bool IsAttached => _testServices is not null || GrainContext is not null;

    protected IServiceProvider Services => _testServices ?? base.ServiceProvider;

    protected TimeProvider Clock => Services.GetService<TimeProvider>() ?? TimeProvider.System;

    public void AttachTestContext(NeuronId id, IServiceProvider? services = null)
    {
        _testId = id;
        _testServices = services;
    }

    protected T Get<T>(string key = "default") where T : class, INeuron
        => Get<T>(NeuronId.For<T>(Id.Brain, key));

    protected T Get<T>(NeuronId id) where T : class, INeuron
    {
        if (GrainContext is not null)
        {
            return GrainFactory.GetGrain<T>(id.ToString());
        }

        if (_testServices?.GetService<IGrainFactory>() is { } testFactory)
        {
            return testFactory.GetGrain<T>(id.ToString());
        }

        throw new InvalidOperationException($"Cannot resolve peer '{typeof(T).Name}' ({id}) outside an Orleans silo or test IGrainFactory.");
    }

    protected virtual async IAsyncEnumerable<Signal> OnSignal(
        Impulse<Signal> impulse,
        [EnumeratorCancellation] CancellationToken ct = default)
    {
        await Task.CompletedTask;
        yield break;
    }

    public async Task Fire(Impulse<Signal> impulse)
    {
        await foreach (var _ in Propagate(impulse))
        {
        }
    }

    public async IAsyncEnumerable<Impulse<Signal>> Propagate(
        Impulse<Signal> impulse,
        [EnumeratorCancellation] CancellationToken ct = default)
    {
        using var _ = RequestContext.AllowCallChainReentrancy();

        await foreach (var emitted in OnSignal(impulse, ct))
        {
            var next = new Impulse<Signal>(impulse.Cause, Id, emitted, impulse.Weight);
            await EmitToSynapsesAndStream(next, ct);
            yield return next;
        }
    }

    protected Task Emit(Signal signal, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(signal);
        return EmitToSynapsesAndStream(new Impulse<Signal>(CauseId.New(), Id, signal), ct);
    }

    protected Task EmitEphemeral(Signal signal, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(signal);
        return PublishToStreamOnly(new Impulse<Signal>(CauseId.New(), Id, signal), ct);
    }

    private async Task EmitToSynapsesAndStream(Impulse<Signal> impulse, CancellationToken ct)
    {
        if (GrainContext is not null && _synapses is { State.Edges.Count: > 0 })
        {
            var matched = _synapses.State.Match(impulse.Signal);
            if (matched.Count > 0)
            {
                _synapses.State.RecordTrace(impulse.Cause, matched);
                var tasks = new List<Task>(matched.Count);
                for (var i = 0; i < matched.Count; i++)
                {
                    var edge = matched[i];
                    if (edge.Target.Type is { Length: > 0 } tType && edge.Target.Key is { Length: > 0 } tKey)
                    {
                        var targetId = new NeuronId(Id.Brain, tType, tKey);
                        var weighted = impulse with { Weight = impulse.Weight * edge.EffectiveWeight };
                        tasks.Add(GrainFactory.GetGrain<INeuron>(GrainId.Create(tType, targetId.ToString())).Fire(weighted));
                    }
                }

                if (tasks.Count == 1)
                {
                    await tasks[0];
                }
                else if (tasks.Count > 1)
                {
                    await Task.WhenAll(tasks);
                }
            }
        }

        await PublishToStreamOnly(impulse, ct);
    }

    private async Task PublishToStreamOnly(Impulse<Signal> impulse, CancellationToken ct)
    {
        if (GrainContext is null) { return; }
        var streamProvider = this.GetStreamProvider(BrainStorage.StreamProvider);
        var streamId = StreamId.Create(Id.Brain.Value, impulse.Signal.GetType().FullName ?? impulse.Signal.GetType().Name);
        await streamProvider.GetStream<Impulse<Signal>>(streamId).OnNextAsync(impulse);
        var allStreamId = StreamId.Create(Id.Brain.Value, "*");
        await streamProvider.GetStream<Impulse<Signal>>(allStreamId).OnNextAsync(impulse);
    }

    public async Task Connect(SynapseEdge synapse, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(synapse);
        if (_synapses is null) { return; }
        _synapses.State.Upsert(synapse);
        await _synapses.WriteStateAsync(ct);
    }

    public async Task Disconnect(SynapseId id, CancellationToken ct = default)
    {
        if (_synapses is null || !_synapses.State.Remove(id)) { return; }
        await _synapses.WriteStateAsync(ct);
    }

    public ValueTask<SynapseEdge[]> Synapses()
        => new(_synapses?.State.ToArray() ?? []);

    public async Task Reinforce(CauseId cause, Outcome outcome, CancellationToken ct = default)
    {
        if (_synapses is null || !_synapses.State.ApplyStdp(cause, outcome)) { return; }
        await _synapses.WriteStateAsync(ct);
    }

    protected static NeuronId ParsePrimaryKey(string rawKey, string fallbackType)
    {
        if (NeuronId.TryParse(rawKey, CultureInfo.InvariantCulture, out var parsed))
        {
            return parsed;
        }

        var slash = rawKey.IndexOf('/');
        if (slash > 0 && slash < rawKey.Length - 1)
        {
            return new NeuronId(new BrainId(rawKey[..slash]), fallbackType, rawKey[(slash + 1)..]);
        }

        var colon = rawKey.IndexOf(':');
        if (colon > 0 && colon < rawKey.Length - 1)
        {
            return new NeuronId(new BrainId(rawKey[..colon]), fallbackType, rawKey[(colon + 1)..]);
        }

        return new NeuronId(
            new BrainId("owner"),
            fallbackType,
            string.IsNullOrWhiteSpace(rawKey) ? "default" : rawKey);
    }
}

public abstract class Neuron<TState> : Neuron where TState : class, new()
{
    protected IPersistentState<TState> PersistentState { get; }

    protected Neuron(
        [PersistentState("state", BrainStorage.Store)] IPersistentState<TState> state,
        [PersistentState("synapses", BrainStorage.Store)] IPersistentState<SynapseTable>? synapses = null)
        : base(synapses)
    {
        PersistentState = state ?? throw new ArgumentNullException(nameof(state));
        PersistentState.State ??= new TState();
    }

    protected Neuron()
        : this(new InMemoryNeuronState<TState>())
    {
    }

    protected TState State => PersistentState.State;

    protected virtual async Task Store(TState next)
    {
        ArgumentNullException.ThrowIfNull(next);
        PersistentState.State = next;
        await PersistentState.WriteStateAsync();
        OnCommitted();
    }

    protected Task Save(TState next, Signal changed, Signal? acted = null)
    {
        ArgumentNullException.ThrowIfNull(changed);
        return Save(next, acted is null ? [changed] : [changed, acted]);
    }

    protected virtual async Task Save(TState next, IReadOnlyList<Signal> signals)
    {
        ArgumentNullException.ThrowIfNull(next);
        ArgumentNullException.ThrowIfNull(signals);
        var previous = PersistentState.State;
        PersistentState.State = next;
        try
        {
            await PersistentState.WriteStateAsync();
        }
        catch
        {
            PersistentState.State = previous;
            throw;
        }

        for (var i = 0; i < signals.Count; i++)
        {
            await Emit(signals[i]);
        }

        OnCommitted();
    }

    protected virtual void OnCommitted() { }
}

public sealed class InMemoryNeuronState<TState> : IPersistentState<TState> where TState : class, new()
{
    public TState State { get; set; } = new();
    public string Etag { get; private set; } = string.Empty;
    public bool RecordExists { get; private set; }

    public Task ClearStateAsync()
    {
        State = new TState();
        RecordExists = false;
        Etag = string.Empty;
        return Task.CompletedTask;
    }

    public Task ReadStateAsync() => Task.CompletedTask;

    public Task WriteStateAsync()
    {
        RecordExists = true;
        Etag = Guid.NewGuid().ToString("N");
        return Task.CompletedTask;
    }
}
