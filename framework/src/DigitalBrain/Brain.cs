using System.Runtime.CompilerServices;
using DigitalBrain.Configuration;
using DigitalBrain.Neurons;
using DigitalBrain.Plasticity;
using DigitalBrain.Propagation;
using DigitalBrain.Specifications;
using DigitalBrain.Streams;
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
    private readonly ActivationThreshold _defaultThreshold;
    private readonly int _defaultMaxHops;
    private readonly int _defaultMaxFrontier;

    internal Brain(
        BrainId id,
        BrainOptions options,
        INeuronRuntime neuronRuntime,
        ISynapseGraph synapseGraph,
        ISignalPropagator propagator,
        ISynapsePlasticity plasticity,
        ISignalStream signalStream,
        TimeProvider timeProvider)
    {
        Id = id;
        _defaultThreshold = new ActivationThreshold(options.Propagation.DefaultActivationThreshold);
        _defaultMaxHops = options.Propagation.DefaultMaxPropagationHops;
        _defaultMaxFrontier = options.Propagation.DefaultMaxFrontierWidth;
        _neuronRuntime = neuronRuntime;
        _synapseGraph = synapseGraph;
        _propagator = propagator;
        _plasticity = plasticity;
        _signalStream = signalStream;
        _timeProvider = timeProvider;
    }

    public BrainId Id { get; }

    public IReadOnlyList<NeuronDescriptor> GetNeurons() => _synapseGraph.GetNeurons();

    public IReadOnlyList<ISynapse> GetSynapses() => _synapseGraph.GetSynapses();

    public async ValueTask MountAsync(INeuron neuron, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(neuron);
        await _neuronRuntime.MountAsync(neuron, ct);
        _synapseGraph.RegisterNeuron(NeuronDescriptor.FromNeuron(neuron, _defaultThreshold));
    }

    public async ValueTask UnmountAsync(NeuronId id, CancellationToken ct = default)
    {
        _ = _synapseGraph.UnregisterNeuron(id);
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
        await foreach (var _ in StimulateAsync([signal], ct: ct)) { }
    }

    public async ValueTask<TReply> AskAsync<TReply>(
        Signal request,
        StimulusOptions? options = null,
        CancellationToken ct = default) where TReply : Signal
    {
        await foreach (var envelope in StimulateAsync([request], options, ct))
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
        IReadOnlyList<Signal> stimuli,
        StimulusOptions? options = null,
        [EnumeratorCancellation] CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(stimuli);
        if (stimuli.Count == 0) { yield break; }

        var maxHops = options?.MaxPropagationHops ?? _defaultMaxHops;
        var maxFrontier = options?.MaxFrontierWidth ?? _defaultMaxFrontier;
        var traceId = options?.TraceId ?? CausalTraceId.NewUnique();

        var currentHop = new List<ActiveStimulus>(stimuli.Count);
        foreach (var stimulus in stimuli)
        {
            ArgumentNullException.ThrowIfNull(stimulus);
            currentHop.Add(new ActiveStimulus(CreateEnvelope(stimulus, traceId, options?.ParentId, options?.Publisher), 1.0f));
        }

        var hopDepth = 0;
        while (currentHop.Count > 0)
        {
            foreach (var active in currentHop)
            {
                _ = await _signalStream.AppendAsync(new SignalStreamTopic(Id, active.Envelope.SignalType), active.Envelope, ct);
                yield return active.Envelope;
            }

            if (hopDepth >= maxHops) { break; }

            var step = _propagator.StepHop(_synapseGraph, _plasticity, currentHop, hopDepth, maxFrontier);
            foreach (var veto in step.Vetoes)
            {
                var vetoEnvelope = CreateEnvelope(veto, traceId, parentId: null, publisher: null);
                _ = await _signalStream.AppendAsync(new SignalStreamTopic(Id, vetoEnvelope.SignalType), vetoEnvelope, ct);
                yield return vetoEnvelope;
            }

            currentHop = await CollectNextHopAsync(step.ActivatedFrontier, ct);
            hopDepth++;
        }
    }

    public async IAsyncEnumerable<BrainEvent<TSignal>> On<TSignal>(
        INeuronSpecification? sourceFilter = null,
        SubscriptionId? subscriptionId = null,
        StreamCursor? resumeAfterCursor = null,
        [EnumeratorCancellation] CancellationToken ct = default) where TSignal : Signal
    {
        var topic = new SignalStreamTopic(Id, SignalTypeId.Of<TSignal>());
        await foreach (var item in _signalStream.ReadAsync(topic, subscriptionId, resumeAfterCursor, ct))
        {
            if (item.Envelope.Payload is not TSignal typed) { continue; }
            if (sourceFilter is not null && !MatchesPublisher(sourceFilter, item.Envelope.Publisher)) { continue; }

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
        if (_signalStream is IAsyncDisposable asyncDisposable) { await asyncDisposable.DisposeAsync(); }
        else if (_signalStream is IDisposable disposable) { disposable.Dispose(); }
    }

    private async ValueTask<List<ActiveStimulus>> CollectNextHopAsync(
        IReadOnlyList<ActivatedNeuron> frontier,
        CancellationToken ct)
    {
        var nextHop = new List<ActiveStimulus>();
        foreach (var activated in frontier)
        {
            var parentStimulus = activated.TriggeringStimuli[^1];
            await foreach (var emitted in _neuronRuntime.DispatchAsync(activated.NeuronId, activated.TriggeringStimuli, ct))
            {
                var child = CreateEnvelope(emitted, parentStimulus.TraceId, parentStimulus.Id, activated.NeuronId);
                nextHop.Add(new ActiveStimulus(child, activated.ActivationScore));
            }
        }

        return nextHop;
    }

    private SignalEnvelope CreateEnvelope(
        Signal payload,
        CausalTraceId traceId,
        SignalId? parentId,
        NeuronId? publisher)
        => new(
            id: SignalId.NewUnique(),
            traceId: traceId,
            parentId: parentId,
            occurredAt: _timeProvider.GetUtcNow(),
            publisher: publisher,
            payload: payload);

    private bool MatchesPublisher(INeuronSpecification sourceFilter, NeuronId? publisherId)
    {
        if (publisherId is null) { return sourceFilter.MatchesExternalStimulus; }
        var meaning = _synapseGraph.TryGetNeuron(publisherId.Value, out var mounted) ? mounted.Meaning : null;
        return sourceFilter.IsSatisfiedBy(publisherId.Value, meaning);
    }
}
