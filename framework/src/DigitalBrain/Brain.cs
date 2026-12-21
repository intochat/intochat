using System.Runtime.CompilerServices;
using DigitalBrain.Plasticity;
using DigitalBrain.Propagation;
using DigitalBrain.Specifications;
using DigitalBrain.Streams;
using DigitalBrain.Topology;

namespace DigitalBrain;

public sealed class Brain : IBrain
{
    private readonly MemoizedCsrSynapseTopology _topology = new();
    private readonly ResonanceWavePropagator _propagator;
    private readonly ISynapsePlasticityEngine _plasticity;
    private readonly ISignalStreamFabric _streamFabric;
    private readonly TimeProvider _timeProvider;
    private long _signalSequence;

    internal Brain(
        BrainId id,
        ISignalStreamFabric streamFabric,
        ISynapsePlasticityEngine plasticity,
        ResonanceWavePropagator propagator,
        TimeProvider timeProvider)
    {
        Id = id;
        _streamFabric = streamFabric;
        _plasticity = plasticity;
        _propagator = propagator;
        _timeProvider = timeProvider;
    }

    public BrainId Id { get; }

    public IReadOnlyList<INeuron> Neurons => _topology.Neurons;

    public IReadOnlyCollection<ISynapse> Synapses => _topology.Synapses;

    public TContract Get<TContract>() where TContract : class
        => FindNeuronContract<TContract>(static neuron => neuron is TContract)
           ?? throw new KeyNotFoundException($"No mounted neuron implements contract '{typeof(TContract).Name}'.");

    public TContract Get<TContract>(NeuronKey key) where TContract : class
        => FindNeuronContract<TContract>(neuron => neuron is TContract && neuron.Id.Key == key)
           ?? throw new KeyNotFoundException($"No mounted neuron with key '{key}' implements contract '{typeof(TContract).Name}'.");

    public TContract Get<TContract>(NeuronId id) where TContract : class
        => FindNeuronContract<TContract>(neuron => neuron.Id == id && neuron is TContract)
           ?? throw new KeyNotFoundException($"Neuron '{id}' is not mounted or does not implement '{typeof(TContract).Name}'.");

    public async ValueTask MountAsync(INeuron neuron, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(neuron);
        _topology.RegisterOrReplaceNeuron(neuron);
        await neuron.OnActivatedAsync(new NeuronTurnContext(this, neuron.Id), ct);
    }

    public async ValueTask UnmountAsync(NeuronId id, CancellationToken ct = default)
    {
        if (_topology.TryGetNeuronIndex(id, out var index))
        {
            await _topology.Neurons[index].OnDeactivatedAsync(ct);
        }

        _ = _topology.UnregisterNeuron(id);
    }

    public ValueTask ConnectAsync(ISynapse synapse, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        _topology.AddSynapse(synapse);
        return ValueTask.CompletedTask;
    }

    public ValueTask DisconnectAsync(SynapseId synapseId, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        _ = _topology.RemoveSynapse(synapseId);
        return ValueTask.CompletedTask;
    }

    public async ValueTask PublishAsync<TSignal>(TSignal signal, CancellationToken ct = default) where TSignal : Signal
    {
        await foreach (var _ in StimulateAsync(signal, ct: ct)) { }
    }

    public async IAsyncEnumerable<SignalEnvelope> StimulateAsync(
        Signal stimulus,
        StimulusOptions? options = null,
        [EnumeratorCancellation] CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(stimulus);
        var opts = options ?? new StimulusOptions();
        var traceId = opts.TraceId ?? CausalTraceId.NewUnique();
        var rootEnvelope = CreateEnvelope(stimulus, traceId, opts.ParentId, opts.Publisher);

        var queue = new Queue<(SignalEnvelope Envelope, int HopDepth)>();
        queue.Enqueue((rootEnvelope, 0));

        while (queue.Count > 0)
        {
            var (current, hopDepth) = queue.Dequeue();
            _ = await _streamFabric.AppendAsync(new SignalStreamTopic(Id, current.SignalType), current, ct);
            yield return current;

            if (hopDepth >= opts.MaxPropagationHops) { continue; }

            var stepResult = await _propagator.ExecuteSingleHopAsync(
                _topology, _plasticity, current, hopDepth, opts.MaxFrontierWidth, ct);

            foreach (var veto in stepResult.Vetoes)
            {
                var vetoEnvelope = CreateEnvelope(veto, current.TraceId, current.Id, publisher: null);
                _ = await _streamFabric.AppendAsync(new SignalStreamTopic(Id, vetoEnvelope.SignalType), vetoEnvelope, ct);
                yield return vetoEnvelope;
            }

            await DispatchActivatedFrontierAsync(stepResult.ActivatedFrontier, current, hopDepth, queue, ct);
        }
    }

    public async IAsyncEnumerable<BrainEvent<TSignal>> On<TSignal>(
        INeuronSpecification? sourceFilter = null,
        SubscriptionId? subscriptionId = null,
        StreamCursor? resumeAfterCursor = null,
        [EnumeratorCancellation] CancellationToken ct = default) where TSignal : Signal
    {
        var signalType = SignalTypeId.Of<TSignal>();
        var resolvedId = subscriptionId ?? SubscriptionId.NewEphemeral(signalType);
        var topic = new SignalStreamTopic(Id, signalType);

        await foreach (var item in _streamFabric.ReadFromCursorAsync(topic, resolvedId, resumeAfterCursor, ct))
        {
            if (item.Envelope.Payload is not TSignal typed) { continue; }
            if (sourceFilter is not null && !MatchesSourcePublisher(sourceFilter, item.Envelope.Publisher)) { continue; }
            yield return new BrainEvent<TSignal>(
                item.Cursor,
                item.Envelope.Publisher,
                item.Envelope.TraceId,
                item.Envelope.OccurredAt,
                typed);
        }
    }

    public ValueTask FeedbackAsync(
        CausalTraceId traceId,
        OutcomeValence outcome,
        CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        _ = _plasticity.ApplyOutcomeFeedback(traceId, outcome, _topology);
        return ValueTask.CompletedTask;
    }

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;

    private async ValueTask DispatchActivatedFrontierAsync(
        IReadOnlyList<ActivatedNeuron> activatedFrontier,
        SignalEnvelope cause,
        int hopDepth,
        Queue<(SignalEnvelope Envelope, int HopDepth)> queue,
        CancellationToken ct)
    {
        foreach (var activated in activatedFrontier)
        {
            var turnContext = new NeuronTurnContext(this, activated.Neuron.Id);
            await foreach (var emitted in activated.Neuron.ReactAsync(cause, turnContext, ct))
            {
                queue.Enqueue((CreateEnvelope(emitted, cause.TraceId, cause.Id, activated.Neuron.Id), hopDepth + 1));
            }
        }
    }

    private SignalEnvelope CreateEnvelope(
        Signal payload,
        CausalTraceId traceId,
        SignalId? parentId,
        NeuronId? publisher)
        => new(
            Id: SignalId.Sequential(Interlocked.Increment(ref _signalSequence)),
            TraceId: traceId,
            ParentId: parentId,
            OccurredAt: _timeProvider.GetUtcNow(),
            Publisher: publisher,
            Payload: payload);

    private TContract? FindNeuronContract<TContract>(Func<INeuron, bool> predicate) where TContract : class
        => _topology.Neurons.FirstOrDefault(predicate) as TContract;

    private bool MatchesSourcePublisher(INeuronSpecification sourceFilter, NeuronId? publisherId)
    {
        if (publisherId is null) { return sourceFilter.MatchesExternalStimulus; }
        return _topology.TryGetNeuronIndex(publisherId.Value, out var index)
            ? sourceFilter.IsSatisfiedBy(_topology.Neurons[index])
            : sourceFilter.IsSatisfiedBy(new ExternalPublisherLookupStub(publisherId.Value));
    }

    private sealed class ExternalPublisherLookupStub(NeuronId id) : INeuron
    {
        public NeuronId Id { get; } = id;

        public async IAsyncEnumerable<Signal> ReactAsync(
            SignalEnvelope stimulus,
            INeuronContext context,
            [EnumeratorCancellation] CancellationToken ct = default)
        {
            await Task.CompletedTask;
            yield break;
        }
    }

    private sealed class NeuronTurnContext(Brain brain, NeuronId self) : INeuronContext
    {
        public BrainId BrainId => brain.Id;
        public NeuronId Self => self;
        public TimeProvider Time => brain._timeProvider;
        public TContract Get<TContract>() where TContract : class => brain.Get<TContract>();
        public TContract Get<TContract>(NeuronKey key) where TContract : class => brain.Get<TContract>(key);
        public TContract Get<TContract>(NeuronId id) where TContract : class => brain.Get<TContract>(id);
    }
}
