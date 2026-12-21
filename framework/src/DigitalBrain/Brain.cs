using System.Runtime.CompilerServices;
using DigitalBrain.Configuration;
using DigitalBrain.Neurons;
using DigitalBrain.Plasticity;
using DigitalBrain.Propagation;
using DigitalBrain.Streams;
using DigitalBrain.Topology;

namespace DigitalBrain;

public sealed class Brain : IBrain
{
    private readonly INeuronRuntime _neuronRuntime;
    private readonly ISynapseGraph _synapseGraph;
    private readonly PlasticityTracker _plasticity;
    private readonly ISignalStream _signalStream;
    private readonly TimeProvider _timeProvider;
    private readonly float _defaultThreshold;
    private readonly int _defaultMaxHops;
    private readonly int _defaultMaxFrontier;

    public Brain(
        BrainId id,
        BrainConfig? config = null,
        INeuronRuntime? neuronRuntime = null,
        ISynapseGraph? synapseGraph = null,
        ISignalStream? signalStream = null,
        TimeProvider? timeProvider = null)
    {
        if (string.IsNullOrEmpty(id.Value)) { throw new ArgumentException("Brain requires a valid BrainId.", nameof(id)); }
        var cfg = config ?? BrainConfig.Default;
        cfg.EnsureValid();
        Id = id;
        _defaultThreshold = cfg.DefaultThreshold;
        _defaultMaxHops = cfg.DefaultMaxHops;
        _defaultMaxFrontier = cfg.DefaultMaxFrontier;
        _neuronRuntime = neuronRuntime ?? new InMemoryNeuronRuntime();
        _synapseGraph = synapseGraph ?? new InMemorySynapseGraph();
        _plasticity = new PlasticityTracker(cfg);
        _signalStream = signalStream ?? new InMemorySignalStream(cfg);
        _timeProvider = timeProvider ?? TimeProvider.System;
    }

    public BrainId Id { get; }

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
        => _synapseGraph.ConnectAsync(synapse, ct);

    public ValueTask SetSynapseAsync(ISynapse synapse, CancellationToken ct = default)
        => _synapseGraph.SetAsync(synapse, ct);

    public async ValueTask DisconnectAsync(SynapseId synapseId, CancellationToken ct = default)
        => _ = await _synapseGraph.DisconnectAsync(synapseId, ct);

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

            var frontier = SignalPropagator.StepHop(_synapseGraph, _plasticity, currentHop, hopDepth, maxFrontier);
            currentHop = await CollectNextHopAsync(frontier, ct);
            hopDepth++;
        }
    }

    public async IAsyncEnumerable<BrainEvent<TSignal>> On<TSignal>(
        NeuronSelector? sourceFilter = null,
        string? subscriptionId = null,
        long? resumeAfterCursor = null,
        [EnumeratorCancellation] CancellationToken ct = default) where TSignal : Signal
    {
        var topic = new SignalStreamTopic(Id, SignalTypes.Of<TSignal>());
        await foreach (var item in _signalStream.ReadAsync(topic, subscriptionId, resumeAfterCursor, ct))
        {
            if (item.Envelope.Payload is not TSignal typed) { continue; }
            if (sourceFilter is not null && !MatchesPublisher(sourceFilter, item.Envelope.Publisher)) { continue; }
            yield return new BrainEvent<TSignal>(item.Cursor, item.Envelope.Publisher, item.Envelope.TraceId, item.Envelope.OccurredAt, typed);
        }
    }

    public async ValueTask FeedbackAsync(string traceId, float outcome, CancellationToken ct = default)
        => _ = await _plasticity.ApplyFeedbackAsync(traceId, outcome, _synapseGraph, ct);

    public async ValueTask DisposeAsync()
    {
        await _neuronRuntime.DisposeAsync();
        await _signalStream.DisposeAsync();
        if (_synapseGraph is IAsyncDisposable asyncGraph) { await asyncGraph.DisposeAsync(); }
        else if (_synapseGraph is IDisposable syncGraph) { syncGraph.Dispose(); }
    }

    private (int MaxHops, int MaxFrontier, string TraceId) ResolveStimulusParameters(StimulusOptions? options)
    {
        var maxHops = options?.MaxHops ?? _defaultMaxHops;
        var maxFrontier = options?.MaxFrontier ?? _defaultMaxFrontier;
        ArgumentOutOfRangeException.ThrowIfNegative(maxHops, nameof(options));
        ArgumentOutOfRangeException.ThrowIfLessThan(maxFrontier, 1, nameof(options));
        var traceId = string.IsNullOrWhiteSpace(options?.TraceId) ? Guid.CreateVersion7().ToString("N") : options.TraceId;
        return (maxHops, maxFrontier, traceId);
    }

    private List<ActiveStimulus> BuildInitialHop(IReadOnlyList<Signal> stimuli, string traceId, StimulusOptions? options)
    {
        var hop = new List<ActiveStimulus>(stimuli.Count);
        foreach (var stimulus in stimuli)
        {
            ArgumentNullException.ThrowIfNull(stimulus);
            var env = CreateEnvelope(stimulus, traceId, options?.ParentId, options?.Publisher);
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

    private SignalEnvelope CreateEnvelope(Signal payload, string traceId, string? parentId, NeuronId? publisher)
        => new(Guid.CreateVersion7().ToString("N"), traceId, parentId, _timeProvider.GetUtcNow(), publisher, payload);

    private bool MatchesPublisher(NeuronSelector sourceFilter, NeuronId? publisherId)
    {
        if (publisherId is null) { return sourceFilter.MatchesExternal; }
        var meaning = _synapseGraph.TryGetNeuron(publisherId.Value, out var mounted) ? mounted.Meaning : null;
        return sourceFilter.Matches(publisherId.Value, meaning);
    }
}
