using System.Runtime.CompilerServices;
using DigitalBrain.Information;
using DigitalBrain.Plasticity;
using DigitalBrain.Propagation;
using DigitalBrain.Specifications;
using DigitalBrain.Streams;
using DigitalBrain.Synapses;
using DigitalBrain.Topology;

namespace DigitalBrain;

public sealed partial class Brain : IBrain
{
    private readonly MemoizedCsrSynapseTopology _topology = new();
    private readonly ResonanceWavePropagator _propagator;
    private readonly ISynapsePlasticityEngine _plasticity;
    private readonly ISignalStreamFabric _streamFabric;
    private readonly IBrainPersistenceStore? _persistenceStore;
    private readonly HybridLogicalClock _clock;
    private readonly TimeProvider _timeProvider;
    private readonly NeuronId _sensoryEntryNeuronId;
    private readonly List<WaveStepDiagnostics> _lastWaveDiagnostics = [];
    private long _signalCounter;

    internal Brain(
        BrainId id,
        IContentAddressedStore contentStore,
        ISignalStreamFabric streamFabric,
        ISynapsePlasticityEngine plasticity,
        ResonanceWavePropagator propagator,
        TimeProvider timeProvider,
        IBrainPersistenceStore? persistenceStore)
    {
        Id = id;
        ContentStore = contentStore;
        _streamFabric = streamFabric;
        _plasticity = plasticity;
        _propagator = propagator;
        _timeProvider = timeProvider;
        _persistenceStore = persistenceStore;
        _clock = new HybridLogicalClock(timeProvider);
        _sensoryEntryNeuronId = new NeuronId(id, "brain.sensory", "entry");
        _topology.RegisterOrReplaceNeuron(new SensoryEntryNeuron(_sensoryEntryNeuronId));
    }

    public BrainId Id { get; }

    public IContentAddressedStore ContentStore { get; }

    public NeuronId SensoryEntryNeuronId => _sensoryEntryNeuronId;

    public IReadOnlyList<WaveStepDiagnostics> LastWaveDiagnostics => _lastWaveDiagnostics;

    public TContract Get<TContract>() where TContract : class
        => FindNeuronContract<TContract>(static neuron => neuron is TContract)
           ?? throw new KeyNotFoundException($"No mounted neuron implements contract '{typeof(TContract).Name}'.");

    public TContract Get<TContract>(string key) where TContract : class
        => FindNeuronContract<TContract>(neuron => neuron is TContract && string.Equals(neuron.Id.Key, key, StringComparison.Ordinal))
           ?? throw new KeyNotFoundException($"No mounted neuron with key '{key}' implements contract '{typeof(TContract).Name}'.");

    public TContract Get<TContract>(NeuronId id) where TContract : class
        => FindNeuronContract<TContract>(neuron => neuron.Id == id && neuron is TContract)
           ?? throw new KeyNotFoundException($"Neuron '{id}' is not mounted or does not implement '{typeof(TContract).Name}'.");

    public async IAsyncEnumerable<BrainEvent<TSignal>> On<TSignal>(
        INeuronSpecification? sourceFilter = null,
        string? durableSubscriptionId = null,
        long? resumeAfterSequence = null,
        [EnumeratorCancellation] CancellationToken ct = default) where TSignal : Signal
    {
        var subscriptionId = durableSubscriptionId ?? $"reactive.subscription:{typeof(TSignal).Name}:{Guid.NewGuid():N}";
        var subscriberNeuronId = new NeuronId(Id, "reactive.cursor", subscriptionId);
        _topology.UpsertSynapse(new ReactiveSubscriptionSynapse(
            subscriptionId: subscriptionId,
            source: sourceFilter ?? NeuronSpecifications.Any(),
            cursorNeuronId: subscriberNeuronId,
            signalFilter: SignalSpecifications.OfType<TSignal>()));

        var topic = new SignalStreamTopic(Id, typeof(TSignal).Name);
        await foreach (var item in _streamFabric.SubscribeFromCursorAsync(topic, subscriptionId, resumeAfterSequence, ct))
        {
            if (item.Envelope.Payload is not TSignal typed) { continue; }
            if (sourceFilter is not null && !MatchesSourcePublisher(sourceFilter, item.Envelope.Publisher)) { continue; }
            yield return new BrainEvent<TSignal>(
                item.Sequence,
                item.Envelope.Publisher,
                item.Envelope.CorrelationTraceId,
                item.Envelope.Timestamp,
                typed);
        }
    }

    public async ValueTask PublishAsync<TSignal>(TSignal signal, CancellationToken ct = default) where TSignal : Signal
    {
        await foreach (var _ in StimulateAsync(signal, ct: ct)) { }
    }

    public async ValueTask MountNeuronAsync(INeuron neuron, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(neuron);
        _topology.RegisterOrReplaceNeuron(neuron);
        await neuron.OnActivatedAsync(new TurnExecutionContext(this, neuron.Id), ct);
    }

    public async ValueTask UnmountNeuronAsync(NeuronId id, CancellationToken ct = default)
    {
        if (_topology.TryGetNeuronIndex(id, out var index))
        {
            await _topology.Neurons[index].OnDeactivatedAsync(ct);
        }

        _ = _topology.UnregisterNeuron(id);
    }

    public ValueTask MountSynapseAsync(ISynapse synapse, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        _topology.UpsertSynapse(synapse);
        return ValueTask.CompletedTask;
    }

    public ValueTask MountKnowledgeGraphAsync(
        KnowledgeGraphPackage package,
        AuthorityRing ring = AuthorityRing.Imported,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(package);
        ct.ThrowIfCancellationRequested();
        foreach (var descriptor in package.Synapses)
        {
            _topology.UpsertSynapse(descriptor.Materialize(package.KnowledgePackId, ring));
        }

        return ValueTask.CompletedTask;
    }

    public ValueTask UnmountKnowledgeGraphAsync(string knowledgePackId, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        _ = _topology.RemoveKnowledgePack(knowledgePackId);
        return ValueTask.CompletedTask;
    }

    public ValueTask<KnowledgeGraphPackage> ExportKnowledgeGraphAsync(
        KnowledgeExportQuery? query = null,
        CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        var q = query ?? new KnowledgeExportQuery();
        var descriptors = _topology.Synapses
            .Where(static s => s.IsExportable)
            .Where(s => q.KnowledgePackId is null || string.Equals(s.KnowledgePackId, q.KnowledgePackId, StringComparison.Ordinal))
            .Where(s => !q.OnlyModifiedLearnedDeltas || s.Weight.HasLearnedModification)
            .Where(s => MathF.Abs(s.Weight.EffectiveWeight) >= q.MinimumAbsoluteWeight || s is VetoGuardSynapse)
            .Select(static s => s.ToDescriptor())
            .ToArray();

        var referencedAddresses = descriptors
            .Where(static d => d.SupportingEvidence is not null)
            .Select(static d => d.SupportingEvidence!.Value.Address)
            .Distinct()
            .ToArray();

        var pkg = new KnowledgeGraphPackage(
            q.KnowledgePackId ?? $"{Id.Value}.knowledge",
            "1.0.0",
            descriptors,
            referencedAddresses);
        return ValueTask.FromResult(pkg);
    }

    public ValueTask<KnowledgeGraphDeltaPatch> ExportLearnedDeltaPatchAsync(
        string knowledgePackId,
        CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(knowledgePackId);
        ct.ThrowIfCancellationRequested();
        var deltas = _topology.Synapses
            .Where(static s => s.IsExportable)
            .Where(s => string.Equals(s.KnowledgePackId, knowledgePackId, StringComparison.Ordinal) && s.Weight.HasLearnedModification)
            .ToDictionary(static s => s.Id, static s => s.Weight.LearnedDelta, StringComparer.Ordinal);
        return ValueTask.FromResult(new KnowledgeGraphDeltaPatch(knowledgePackId, deltas, []));
    }

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;
}
