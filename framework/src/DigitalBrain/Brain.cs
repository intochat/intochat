using System.Runtime.CompilerServices;
using DigitalBrain.Configuration;
using DigitalBrain.Information;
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
        BrainId id, BrainConfig config, INeuronRuntime neuronRuntime, ISynapseGraph synapseGraph,
        ISignalPropagator propagator, ISynapsePlasticity plasticity, ISignalStream signalStream,
        IInformationStore informationStore, TimeProvider timeProvider)
    {
        Id = id;
        Information = informationStore;
        _defaultThreshold = new ActivationThreshold(config.Propagation.DefaultActivationThreshold);
        _defaultMaxHops = config.Propagation.DefaultMaxPropagationHops;
        _defaultMaxFrontier = config.Propagation.DefaultMaxFrontierWidth;
        _neuronRuntime = neuronRuntime;
        _synapseGraph = synapseGraph;
        _propagator = propagator;
        _plasticity = plasticity;
        _signalStream = signalStream;
        _timeProvider = timeProvider;
    }

    public BrainId Id { get; }
    public IInformationStore Information { get; }

    public IReadOnlyList<NeuronDescriptor> GetNeurons() => _synapseGraph.GetNeurons();
    public IReadOnlyList<ISynapse> GetSynapses() => _synapseGraph.GetSynapses();

    public async ValueTask MountAsync(INeuron neuron, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(neuron);
        if (neuron.Id.Brain != Id)
        {
            throw new ArgumentException($"Neuron '{neuron.Id}' belongs to brain '{neuron.Id.Brain}', not '{Id}'.", nameof(neuron));
        }

        await _neuronRuntime.MountAsync(neuron, ct);
        _synapseGraph.RegisterNeuron(NeuronDescriptor.FromNeuron(neuron, _defaultThreshold));
    }

    public async ValueTask UnmountAsync(NeuronId id, CancellationToken ct = default)
    {
        _ = _synapseGraph.UnregisterNeuron(id);
        _ = await _neuronRuntime.UnmountAsync(id, ct);
    }

    public ValueTask ConnectAsync(ISynapse synapse, CancellationToken ct = default)
    { ct.ThrowIfCancellationRequested(); _synapseGraph.Connect(synapse); return ValueTask.CompletedTask; }

    public ValueTask SetSynapseAsync(ISynapse synapse, CancellationToken ct = default)
    { ct.ThrowIfCancellationRequested(); _synapseGraph.Set(synapse); return ValueTask.CompletedTask; }

    public ValueTask DisconnectAsync(SynapseId synapseId, CancellationToken ct = default)
    { ct.ThrowIfCancellationRequested(); _ = _synapseGraph.Disconnect(synapseId); return ValueTask.CompletedTask; }

    public ValueTask MountPackAsync(PackId packId, IEnumerable<ISynapse> synapses, AuthorityRing maxRing = AuthorityRing.Imported, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(synapses);
        foreach (var synapse in synapses)
        {
            ct.ThrowIfCancellationRequested();
            ArgumentNullException.ThrowIfNull(synapse);
            var clampedRing = synapse.Ring < maxRing ? maxRing : synapse.Ring;
            _synapseGraph.Set(synapse.WithProvenance(clampedRing, packId));
        }
        return ValueTask.CompletedTask;
    }

    public ValueTask UnmountPackAsync(PackId packId, CancellationToken ct = default)
    { ct.ThrowIfCancellationRequested(); _ = _synapseGraph.DisconnectPack(packId); return ValueTask.CompletedTask; }

    public IReadOnlyDictionary<SynapseId, float> GetLearnedDeltas(PackId? packId = null)
        => _synapseGraph.GetLearnedDeltas(packId);

    public async ValueTask PublishAsync<TSignal>(TSignal signal, CancellationToken ct = default) where TSignal : Signal
    {
        await foreach (var _ in StimulateAsync([signal], ct: ct)) { }
    }

    public async ValueTask<TReply> AskAsync<TReply>(Signal request, StimulusOptions? options = null, CancellationToken ct = default)
        where TReply : Signal
    {
        await foreach (var envelope in StimulateAsync([request], options, ct))
        {
            if (envelope.Payload is TReply reply) { return reply; }
        }

        throw new InvalidOperationException($"Stimulus '{request.GetType().Name}' completed without producing a '{typeof(TReply).Name}' reply.");
    }

    public async IAsyncEnumerable<SignalEnvelope> StimulateAsync(
        IReadOnlyList<Signal> stimuli,
        StimulusOptions? options = null,
        [EnumeratorCancellation] CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(stimuli);
        if (stimuli.Count == 0) { yield break; }

        var (maxHops, maxFrontier, traceId) = ResolveStimulusParameters(options);
        var currentHop = BuildInitialHop(stimuli, traceId, options);
        var hopDepth = 0;

        while (currentHop.Count > 0)
        {
            foreach (var active in currentHop) { yield return await AppendToStreamAsync(active.Envelope, ct); }
            if (hopDepth >= maxHops) { break; }

            var step = _propagator.StepHop(_synapseGraph, _plasticity, currentHop, hopDepth, maxFrontier);
            foreach (var diagnostic in step.Diagnostics)
            {
                var env = CreateEnvelope(diagnostic.Signal, diagnostic.TraceId, diagnostic.TriggeringSignalId, diagnostic.TriggeringPublisher);
                yield return await AppendToStreamAsync(env, ct);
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
            yield return new BrainEvent<TSignal>(item.Cursor, item.Envelope.Publisher, item.Envelope.TraceId, item.Envelope.OccurredAt, typed);
        }
    }

    public ValueTask FeedbackAsync(CausalTraceId traceId, OutcomeValence outcome, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        _ = _plasticity.ApplyOutcomeFeedback(traceId, outcome, _synapseGraph);
        return ValueTask.CompletedTask;
    }

    public async ValueTask DisposeAsync()
    {
        await _neuronRuntime.DisposeAsync();
        await _signalStream.DisposeAsync();
    }

    private (int MaxHops, int MaxFrontier, CausalTraceId TraceId) ResolveStimulusParameters(StimulusOptions? options)
    {
        var maxHops = options?.MaxPropagationHops ?? _defaultMaxHops;
        var maxFrontier = options?.MaxFrontierWidth ?? _defaultMaxFrontier;
        ArgumentOutOfRangeException.ThrowIfNegative(maxHops, nameof(options));
        ArgumentOutOfRangeException.ThrowIfLessThan(maxFrontier, 1, nameof(options));
        return (maxHops, maxFrontier, options?.TraceId ?? CausalTraceId.NewUnique());
    }

    private List<ActiveStimulus> BuildInitialHop(IReadOnlyList<Signal> stimuli, CausalTraceId traceId, StimulusOptions? options)
    {
        var hop = new List<ActiveStimulus>(stimuli.Count);
        foreach (var stimulus in stimuli)
        {
            ArgumentNullException.ThrowIfNull(stimulus);
            var env = CreateEnvelope(stimulus, traceId, options?.ParentId, options?.Publisher, options?.Information, options?.Meaning);
            hop.Add(new ActiveStimulus(env, 1.0f));
        }

        return hop;
    }

    private async ValueTask<SignalEnvelope> AppendToStreamAsync(SignalEnvelope envelope, CancellationToken ct)
    {
        _ = await _signalStream.AppendAsync(new SignalStreamTopic(Id, envelope.SignalType), envelope, ct);
        return envelope;
    }

    private async ValueTask<List<ActiveStimulus>> CollectNextHopAsync(IReadOnlyList<ActivatedNeuron> frontier, CancellationToken ct)
    {
        if (frontier.Count == 0) { return []; }
        if (frontier.Count == 1) { return await DispatchSingleNeuronAsync(frontier[0], ct); }

        var tasks = new Task<List<ActiveStimulus>>[frontier.Count];
        for (var i = 0; i < frontier.Count; i++) { tasks[i] = DispatchSingleNeuronAsync(frontier[i], ct); }
        var results = await Task.WhenAll(tasks);

        var nextHop = new List<ActiveStimulus>();
        for (var i = 0; i < results.Length; i++) { nextHop.AddRange(results[i]); }
        return nextHop;
    }

    private async Task<List<ActiveStimulus>> DispatchSingleNeuronAsync(ActivatedNeuron activated, CancellationToken ct)
    {
        var emittedList = new List<ActiveStimulus>();
        var parent = activated.PrimaryStimulus;
        await foreach (var emitted in _neuronRuntime.DispatchAsync(activated.NeuronId, activated.TriggeringStimuli, ct))
        {
            emittedList.Add(new ActiveStimulus(CreateEnvelope(emitted, parent.TraceId, parent.Id, activated.NeuronId), activated.ActivationScore));
        }

        return emittedList;
    }

    private SignalEnvelope CreateEnvelope(
        Signal payload, CausalTraceId traceId, SignalId? parentId, NeuronId? publisher,
        InformationSpan? information = null, Vectors.EmbeddingVector? meaning = null)
        => new(SignalId.NewUnique(), traceId, parentId, _timeProvider.GetUtcNow(), publisher, payload, information, meaning);

    private bool MatchesPublisher(INeuronSpecification sourceFilter, NeuronId? publisherId)
    {
        if (publisherId is null) { return sourceFilter.MatchesExternalStimulus; }
        var meaning = _synapseGraph.TryGetNeuron(publisherId.Value, out var mounted) ? mounted.Meaning : null;
        return sourceFilter.IsSatisfiedBy(publisherId.Value, meaning);
    }
}
