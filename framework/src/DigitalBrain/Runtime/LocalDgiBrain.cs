using System.Runtime.CompilerServices;
using DigitalBrain.Dgi;
using DigitalBrain.Engine;
using DigitalBrain.Geometry;
using DigitalBrain.Information;

namespace DigitalBrain.Runtime;

public sealed partial class LocalDgiBrain : IDgiBrain
{
    private readonly CsrSynapseField _field = new();
    private readonly WavePropagator _propagator = new();
    private readonly ThreeFactorPlasticity _plasticity;
    private readonly ISignalStreamFabric _streams;
    private readonly IBrainPersistenceProvider? _persistence;
    private readonly TimeProvider _time;
    private readonly NeuronId _entryNeuronId;
    private readonly List<WaveStepSnapshot> _lastWaveTrace = [];
    private long _hlcCounter;

    public LocalDgiBrain(
        BrainId id,
        IInformationStore? information = null,
        ISignalStreamFabric? streams = null,
        IBrainPersistenceProvider? persistence = null,
        TimeProvider? time = null,
        float plasticityLearningRate = 0.18f)
    {
        Id = id;
        Information = information ?? new FastCdcInformationStore();
        _streams = streams ?? new InMemorySignalStreamFabric();
        _persistence = persistence;
        _time = time ?? TimeProvider.System;
        _plasticity = new ThreeFactorPlasticity(learningRate: plasticityLearningRate);
        _entryNeuronId = new NeuronId(id, "brain.sensory", "root");
        _field.UpsertNeuron(new SensoryRootNeuron(_entryNeuronId));
    }

    public BrainId Id { get; }

    public IInformationStore Information { get; }

    public IReadOnlyList<WaveStepSnapshot> LastWaveTrace => _lastWaveTrace;

    public T Get<T>() where T : class
        => FindContractNeuron<T>(static n => n is T)
           ?? throw new KeyNotFoundException($"No mounted neuron implements contract '{typeof(T).Name}'.");

    public T Get<T>(string key) where T : class
        => FindContractNeuron<T>(n => n is T && string.Equals(n.Id.Key, key, StringComparison.Ordinal))
           ?? throw new KeyNotFoundException($"No mounted neuron with key '{key}' implements '{typeof(T).Name}'.");

    public T Get<T>(NeuronId id) where T : class
        => FindContractNeuron<T>(n => n.Id == id && n is T)
           ?? throw new KeyNotFoundException($"Neuron '{id}' is not mounted or does not implement '{typeof(T).Name}'.");

    public async ValueTask Publish<TSignal>(TSignal signal, CancellationToken ct = default) where TSignal : Signal
    {
        await foreach (var _ in StimulateAsync(signal, ct: ct)) { }
    }

    public IAsyncEnumerable<BrainEvent<TSignal>> On<TSignal>(string? from = null, CancellationToken ct = default)
        where TSignal : Signal
        => SubscribeAsync<TSignal>(new ReactiveSubscriptionOptions(SourceSelector: ParseSourceSelector(from)), ct);

    public async IAsyncEnumerable<BrainEvent<Signal>> On(
        Type[] signalTypes,
        string? from = null,
        [EnumeratorCancellation] CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(signalTypes);
        var allowed = new HashSet<Type>(signalTypes);
        var topic = new StreamTopicKey(Id, "*");
        var subId = $"sub:{Id.Value}:multi:{Guid.NewGuid():N}";
        var selector = ParseSourceSelector(from);
        await foreach (var item in _streams.ReadFromCursorAsync(topic, subId, ct: ct))
        {
            if (!allowed.Contains(item.Envelope.Payload.GetType())) { continue; }
            if (selector is not null && !MatchesPublisher(selector, item.Envelope.Publisher)) { continue; }
            yield return ToBrainEvent<Signal>(item.Sequence, item.Envelope, item.Envelope.Payload);
        }
    }

    public async IAsyncEnumerable<BrainEvent<TSignal>> SubscribeAsync<TSignal>(
        ReactiveSubscriptionOptions? options = null,
        [EnumeratorCancellation] CancellationToken ct = default) where TSignal : Signal
    {
        var subId = options?.SubscriptionId ?? $"synapse.reactive:{typeof(TSignal).Name}:{Guid.NewGuid():N}";
        var selector = options?.SourceSelector;
        var reactiveNeuronId = new NeuronId(Id, "reactive.cursor", subId);
        _field.UpsertSynapse(new WeightedSynapse(
            id: subId,
            from: selector ?? NeuronSelector.BySignal<TSignal>(),
            to: NeuronSelector.ByNeuron(reactiveNeuronId),
            baseWeight: 1.0f,
            ring: AuthorityRing.OwnerTrusted,
            plasticity: PlasticityMode.Frozen));

        var topic = new StreamTopicKey(Id, typeof(TSignal).Name);
        await foreach (var record in _streams.ReadFromCursorAsync(topic, subId, options?.ResumeAfterSequence, ct))
        {
            if (record.Envelope.Payload is not TSignal typed) { continue; }
            if (selector is not null && !MatchesPublisher(selector, record.Envelope.Publisher)) { continue; }
            yield return ToBrainEvent(record.Sequence, record.Envelope, typed);
        }
    }

    public async ValueTask MountNeuronAsync(IDgiNeuron neuron, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(neuron);
        _field.UpsertNeuron(neuron);
        await neuron.OnActivateAsync(new NeuronTurnContext(this, neuron.Id), ct);
    }

    public async ValueTask UnmountNeuronAsync(NeuronId id, CancellationToken ct = default)
    {
        if (_field.TryGetNeuronIndex(id, out var idx))
        {
            await _field.Neurons[idx].OnDeactivateAsync(ct);
        }

        _ = _field.RemoveNeuron(id);
    }

    public ValueTask MountSynapseAsync(IDgiSynapse synapse, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        _field.UpsertSynapse(synapse);
        return ValueTask.CompletedTask;
    }

    public ValueTask MountSynapsesAsync(
        PortableSynapseGraph graph,
        AuthorityRing ring = AuthorityRing.ImportedPack,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(graph);
        ct.ThrowIfCancellationRequested();
        foreach (var item in graph.Synapses)
        {
            var syn = new WeightedSynapse(
                item.Id, item.From, item.To, item.BaseWeight, item.Polarity, ring,
                item.Plasticity, graph.PackId, item.Evidence, vetoReason: item.VetoReason)
            {
                DeltaWeight = item.DeltaWeight,
            };
            _field.UpsertSynapse(syn);
        }

        return ValueTask.CompletedTask;
    }

    public ValueTask UnmountSynapsesAsync(string packId, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        _ = _field.RemovePack(packId);
        return ValueTask.CompletedTask;
    }

    public ValueTask<PortableSynapseGraph> ExportSynapsesAsync(
        SynapseExportQuery? query = null,
        CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        var q = query ?? new SynapseExportQuery();
        var records = _field.Synapses
            .Where(s => q.PackId is null || string.Equals(s.PackId, q.PackId, StringComparison.Ordinal))
            .Where(s => !q.IncludeOnlyModifiedDeltas || MathF.Abs(s.DeltaWeight) > 1e-5f)
            .Where(s => MathF.Abs(s.EffectiveWeight) >= q.MinAbsWeight || s.Polarity == SynapsePolarity.HardVeto)
            .Select(static s => new PortableSynapseRecord(
                s.Id, s.From, s.To, s.Polarity, s.Plasticity, s.BaseWeight, s.DeltaWeight, s.Evidence))
            .ToArray();
        var cids = records.Where(r => r.Evidence is not null).Select(r => r.Evidence!.Value.Cid).Distinct().ToArray();
        var graph = new PortableSynapseGraph(
            q.PackId ?? $"{Id.Value}.distilled", "4.0.0", ProcrustesGauge384.UniversalGaugeId, records, cids);
        return ValueTask.FromResult(graph);
    }

    public ValueTask<SynapseDeltaPatch> ExportDeltaPatchAsync(string packId, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(packId);
        ct.ThrowIfCancellationRequested();
        var deltas = _field.Synapses
            .Where(s => string.Equals(s.PackId, packId, StringComparison.Ordinal) && MathF.Abs(s.DeltaWeight) > 1e-5f)
            .ToDictionary(s => s.Id, s => s.DeltaWeight, StringComparer.Ordinal);
        return ValueTask.FromResult(new SynapseDeltaPatch(packId, deltas, []));
    }

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;
}
