using System.Runtime.CompilerServices;
using DigitalBrain.Configuration;
using DigitalBrain.Neurons;
using DigitalBrain.Plasticity;
using DigitalBrain.Propagation;
using DigitalBrain.Specifications;
using DigitalBrain.Streams;
using DigitalBrain.Synapses;
using DigitalBrain.Topology;

namespace DigitalBrain;

public sealed class Brain : IBrain
{
    private readonly INeuronRuntime _neuronRuntime;
    private readonly ISynapseGraph _synapseGraph;
    private readonly ISignalPropagator _propagator;
    private readonly ISynapsePlasticity _plasticity;
    private readonly ISignalStream _signalStream;
    private readonly TimeProvider _timeProvider;
    private readonly ValidatedBrainSettings _settings;

    internal Brain(
        BrainId id,
        ValidatedBrainSettings settings,
        INeuronRuntime neuronRuntime,
        ISynapseGraph synapseGraph,
        ISignalPropagator propagator,
        ISynapsePlasticity plasticity,
        ISignalStream signalStream,
        TimeProvider timeProvider)
    {
        Id = id;
        _settings = settings;
        _neuronRuntime = neuronRuntime;
        _synapseGraph = synapseGraph;
        _propagator = propagator;
        _plasticity = plasticity;
        _signalStream = signalStream;
        _timeProvider = timeProvider;
    }

    public BrainId Id { get; }

    public IReadOnlyList<NeuronDescriptor> GetNeurons() => _neuronRuntime.GetNeurons();

    public IReadOnlyList<SynapseSnapshot> GetSynapses() => _synapseGraph.ExportSnapshots();

    public ValueTask MountAsync(INeuron neuron, CancellationToken ct = default)
        => _neuronRuntime.MountAsync(neuron, ct);

    public async ValueTask UnmountAsync(NeuronId id, CancellationToken ct = default)
    {
        _ = await _neuronRuntime.UnmountAsync(id, ct);
    }

    public ValueTask ConnectAsync(ISynapse synapse, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        _synapseGraph.Connect(synapse);
        return ValueTask.CompletedTask;
    }

    public ValueTask DisconnectAsync(SynapseId synapseId, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        _ = _synapseGraph.Disconnect(synapseId);
        return ValueTask.CompletedTask;
    }

    public async ValueTask PublishAsync<TSignal>(TSignal signal, CancellationToken ct = default) where TSignal : Signal
    {
        await foreach (var _ in StimulateAsync(signal, ct: ct)) { }
    }

    public async ValueTask<TReply> AskAsync<TReply>(
        Signal request,
        StimulusOptions? options = null,
        CancellationToken ct = default) where TReply : Signal
    {
        await foreach (var envelope in StimulateAsync(request, options, ct))
        {
            if (envelope.Payload is TReply reply)
            {
                return reply;
            }
        }

        throw new InvalidOperationException(
            $"Stimulus '{request.GetType().Name}' completed without producing a '{typeof(TReply).Name}' reply.");
    }

    public async IAsyncEnumerable<SignalEnvelope> StimulateAsync(
        Signal stimulus,
        StimulusOptions? options = null,
        [EnumeratorCancellation] CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(stimulus);
        var maxHops = options?.MaxPropagationHops ?? _settings.DefaultMaxPropagationHops;
        var maxFrontier = options?.MaxFrontierWidth ?? _settings.DefaultMaxFrontierWidth;
        var traceId = options?.TraceId ?? CausalTraceId.NewUnique();
        var rootEnvelope = CreateEnvelope(stimulus, traceId, options?.ParentId, options?.Publisher);

        var waveQueue = new Queue<(SignalEnvelope Envelope, int HopDepth, float PreSynapticActivation)>();
        waveQueue.Enqueue((rootEnvelope, 0, 1.0f));

        while (waveQueue.Count > 0)
        {
            var (current, hopDepth, preActivation) = waveQueue.Dequeue();
            _ = await _signalStream.AppendAsync(new SignalStreamTopic(Id, current.SignalType), current, ct);
            yield return current;

            if (hopDepth >= maxHops) { continue; }

            var step = await _propagator.StepAsync(
                _neuronRuntime, _synapseGraph, _plasticity, current, preActivation, hopDepth, maxFrontier, ct);

            foreach (var veto in step.Vetoes)
            {
                var vetoEnvelope = CreateEnvelope(veto, current.TraceId, current.Id, publisher: null);
                _ = await _signalStream.AppendAsync(new SignalStreamTopic(Id, vetoEnvelope.SignalType), vetoEnvelope, ct);
                yield return vetoEnvelope;
            }

            await DispatchFrontierAsync(step.ActivatedFrontier, current, hopDepth, waveQueue, ct);
        }
    }

    public async IAsyncEnumerable<BrainEvent<TSignal>> On<TSignal>(
        INeuronSpecification? sourceFilter = null,
        SubscriptionId? subscriptionId = null,
        StreamCursor? resumeAfterCursor = null,
        [EnumeratorCancellation] CancellationToken ct = default) where TSignal : Signal
    {
        var signalType = SignalTypeId.Of<TSignal>();
        var topic = new SignalStreamTopic(Id, signalType);
        var subscriberDesc = BuildSubscriberDescriptor(subscriptionId, signalType);

        await foreach (var item in _signalStream.ReadAsync(topic, subscriptionId, resumeAfterCursor, ct))
        {
            if (item.Envelope.Payload is not TSignal typed) { continue; }
            if (sourceFilter is not null && !MatchesPublisher(sourceFilter, item.Envelope.Publisher)) { continue; }

            var veto = await _propagator.CheckSubscriberVetoAsync(_neuronRuntime, _synapseGraph, item.Envelope, subscriberDesc, ct);
            if (veto is not null)
            {
                var vetoEnv = CreateEnvelope(veto, item.Envelope.TraceId, item.Envelope.Id, publisher: null);
                _ = await _signalStream.AppendAsync(new SignalStreamTopic(Id, vetoEnv.SignalType), vetoEnv, ct);
                continue;
            }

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
        _ = _plasticity.ApplyOutcomeFeedback(traceId, outcome, _synapseGraph);
        return ValueTask.CompletedTask;
    }

    public async ValueTask DisposeAsync()
    {
        await _neuronRuntime.DisposeAsync();
        if (_signalStream is IAsyncDisposable asyncDisposable)
        {
            await asyncDisposable.DisposeAsync();
        }
        else if (_signalStream is IDisposable disposable)
        {
            disposable.Dispose();
        }
    }

    private async ValueTask DispatchFrontierAsync(
        IReadOnlyList<ActivatedNeuron> frontier,
        SignalEnvelope cause,
        int hopDepth,
        Queue<(SignalEnvelope Envelope, int HopDepth, float PreSynapticActivation)> waveQueue,
        CancellationToken ct)
    {
        foreach (var activated in frontier)
        {
            await foreach (var emitted in _neuronRuntime.DispatchTurnAsync(activated.NeuronId, cause, ct))
            {
                var child = CreateEnvelope(emitted, cause.TraceId, cause.Id, activated.NeuronId);
                waveQueue.Enqueue((child, hopDepth + 1, activated.ActivationScore));
            }
        }
    }

    private SignalEnvelope CreateEnvelope(
        Signal payload,
        CausalTraceId traceId,
        SignalId? parentId,
        NeuronId? publisher)
        => new(
            Id: SignalId.NewUnique(),
            TraceId: traceId,
            ParentId: parentId,
            OccurredAt: _timeProvider.GetUtcNow(),
            Publisher: publisher,
            Payload: payload);

    private bool MatchesPublisher(INeuronSpecification sourceFilter, NeuronId? publisherId)
    {
        if (publisherId is null) { return sourceFilter.MatchesExternalStimulus; }
        var descriptor = _neuronRuntime.TryGetDescriptor(publisherId.Value, out var mounted)
            ? mounted
            : NeuronDescriptor.Unmounted(publisherId.Value, _settings.DefaultActivationThreshold);
        return sourceFilter.IsSatisfiedBy(descriptor);
    }

    private NeuronDescriptor BuildSubscriberDescriptor(SubscriptionId? subscriptionId, SignalTypeId signalType)
    {
        var keyText = subscriptionId?.Value ?? $"ephemeral-{signalType.Value}";
        var safeKey = keyText.Replace('/', '_');
        var id = new NeuronId(Id, new NeuronType("reactive.subscriber"), new NeuronKey(safeKey));
        return NeuronDescriptor.Unmounted(id, _settings.DefaultActivationThreshold);
    }
}
