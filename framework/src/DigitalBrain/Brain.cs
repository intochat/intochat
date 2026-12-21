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
        _sensoryEntryNeuronId = new NeuronId(id, new NeuronType("brain.sensory"), new NeuronKey("entry"));
        _topology.RegisterOrReplaceNeuron(new SensoryEntryNeuron(_sensoryEntryNeuronId));
    }

    public BrainId Id { get; }

    public IContentAddressedStore ContentStore { get; }

    public NeuronId SensoryEntryNeuronId => _sensoryEntryNeuronId;

    public TContract Get<TContract>() where TContract : class
        => FindNeuronContract<TContract>(static neuron => neuron is TContract)
           ?? throw new KeyNotFoundException($"No mounted neuron implements contract '{typeof(TContract).Name}'.");

    public TContract Get<TContract>(NeuronKey key) where TContract : class
        => FindNeuronContract<TContract>(neuron => neuron is TContract && neuron.Id.Key == key)
           ?? throw new KeyNotFoundException($"No mounted neuron with key '{key}' implements contract '{typeof(TContract).Name}'.");

    public TContract Get<TContract>(NeuronId id) where TContract : class
        => FindNeuronContract<TContract>(neuron => neuron.Id == id && neuron is TContract)
           ?? throw new KeyNotFoundException($"Neuron '{id}' is not mounted or does not implement '{typeof(TContract).Name}'.");

    public async IAsyncEnumerable<BrainEvent<TSignal>> On<TSignal>(
        INeuronSpecification? sourceFilter = null,
        SubscriptionId? subscriptionId = null,
        StreamCursor? resumeAfterCursor = null,
        [EnumeratorCancellation] CancellationToken ct = default) where TSignal : Signal
    {
        var signalType = SignalTypeId.FromSignalType<TSignal>();
        var resolvedSubscriptionId = subscriptionId ?? SubscriptionId.NewEphemeral(signalType);
        var subscriberNeuronId = new NeuronId(Id, new NeuronType("reactive.cursor"), new NeuronKey(resolvedSubscriptionId.Value));
        _topology.UpsertSynapse(new ReactiveSubscriptionSynapse(
            subscriptionId: resolvedSubscriptionId,
            source: sourceFilter ?? NeuronSpecifications.Any(),
            cursorNeuronId: subscriberNeuronId,
            signalFilter: SignalSpecifications.OfContract(signalType)));

        var topic = new SignalStreamTopic(Id, signalType);
        await foreach (var item in _streamFabric.SubscribeFromCursorAsync(topic, resolvedSubscriptionId, resumeAfterCursor, ct))
        {
            if (item.Envelope.Payload is not TSignal typed) { continue; }
            if (sourceFilter is not null && !MatchesSourcePublisher(sourceFilter, item.Envelope.Publisher)) { continue; }
            yield return new BrainEvent<TSignal>(
                item.Cursor,
                item.Envelope.Publisher,
                item.Envelope.TraceId,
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
        await EmitKernelDomainEventAsync(new NeuronMounted(neuron.Id, neuron.Capabilities), CausalTraceId.NewUnique(), ct);
    }

    public async ValueTask UnmountNeuronAsync(NeuronId id, CancellationToken ct = default)
    {
        if (_topology.TryGetNeuronIndex(id, out var index))
        {
            await _topology.Neurons[index].OnDeactivatedAsync(ct);
        }

        if (_topology.UnregisterNeuron(id))
        {
            await EmitKernelDomainEventAsync(new NeuronUnmounted(id), CausalTraceId.NewUnique(), ct);
        }
    }

    public ValueTask MountSynapseAsync(ISynapse synapse, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        _topology.UpsertSynapse(synapse);
        return ValueTask.CompletedTask;
    }

    public async ValueTask MountKnowledgePackAsync(
        KnowledgePack pack,
        AuthorityRing ring = AuthorityRing.Imported,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(pack);
        ct.ThrowIfCancellationRequested();
        foreach (var descriptor in pack.Synapses)
        {
            _topology.UpsertSynapse(descriptor.Materialize(pack.PackId, ring));
        }

        await EmitKernelDomainEventAsync(
            new KnowledgePackMounted(pack.PackId, ring, pack.Synapses.Count),
            CausalTraceId.NewUnique(),
            ct);
    }

    public async ValueTask UnmountKnowledgePackAsync(KnowledgePackId packId, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        var removed = _topology.RemoveKnowledgePack(packId);
        if (removed > 0)
        {
            await EmitKernelDomainEventAsync(new KnowledgePackUnmounted(packId, removed), CausalTraceId.NewUnique(), ct);
        }
    }

    public ValueTask<KnowledgePack> ExportKnowledgePackAsync(
        KnowledgeExportQuery? query = null,
        CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        var q = query ?? new KnowledgeExportQuery();
        var descriptors = _topology.Synapses
            .Where(static s => s.IsExportable)
            .Where(s => q.PackId is null || s.PackId == q.PackId)
            .Where(s => !q.OnlyModifiedLearnedDeltas || s.Weight.HasLearnedModification)
            .Where(s => MathF.Abs(s.Weight.EffectiveWeight) >= q.MinimumAbsoluteWeight || s is VetoGuardSynapse)
            .Select(static s => s.ToDescriptor())
            .ToArray();

        var referencedAddresses = descriptors
            .Where(static d => d.SupportingEvidence is not null)
            .Select(static d => d.SupportingEvidence!.Value.Address)
            .Distinct()
            .ToArray();

        var resolvedPackId = q.PackId ?? new KnowledgePackId($"{Id.Value}.knowledge");
        return ValueTask.FromResult(new KnowledgePack(resolvedPackId, "1.0.0", descriptors, referencedAddresses));
    }

    public ValueTask<KnowledgePackDelta> ExportLearnedDeltaPatchAsync(
        KnowledgePackId packId,
        CancellationToken ct = default)
    {
        if (string.IsNullOrEmpty(packId.Value)) { throw new ArgumentException("ExportLearnedDeltaPatchAsync requires a valid KnowledgePackId.", nameof(packId)); }
        ct.ThrowIfCancellationRequested();
        var deltas = _topology.Synapses
            .Where(static s => s.IsExportable)
            .Where(s => s.PackId == packId && s.Weight.HasLearnedModification)
            .ToDictionary(static s => s.Id, static s => s.Weight.LearnedDelta);
        return ValueTask.FromResult(new KnowledgePackDelta(packId, deltas, []));
    }

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;
}
