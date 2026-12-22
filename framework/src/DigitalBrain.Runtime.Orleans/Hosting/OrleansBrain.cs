using System.Globalization;
using System.Runtime.CompilerServices;
using DigitalBrain.Neurons;
using DigitalBrain.Propagation;
using DigitalBrain.Runtime.Orleans.Serialization;
using DigitalBrain.Runtime.Orleans.Topology;
using DigitalBrain.Streams;

namespace DigitalBrain.Runtime.Orleans.Hosting;

internal sealed class OrleansBrain : IBrain
{
    private readonly IBrainGraphGrain _graphGrain;
    private readonly INeuronRuntime _neuronRuntime;
    private readonly ISignalStream _signalStream;
    private readonly OrleansJsonCodec _codec;
    private readonly TimeProvider _timeProvider;
    private readonly float _defaultThreshold;
    private readonly int _defaultMaxHops;
    private readonly int _defaultMaxFrontier;
    private readonly LearningOptions _learningOptions;

    public OrleansBrain(
        BrainId id,
        BrainOptions options,
        IGrainFactory grainFactory,
        INeuronRuntime neuronRuntime,
        ISignalStream signalStream,
        OrleansJsonCodec codec,
        TimeProvider timeProvider)
    {
        if (id.IsEmpty) { throw new ArgumentException("Brain requires a valid BrainId.", nameof(id)); }
        var validated = (options ?? BrainOptions.Default).Validate();
        Id = id;
        _graphGrain = grainFactory.GetGrain<IBrainGraphGrain>(id.Value);
        _neuronRuntime = neuronRuntime;
        _signalStream = signalStream;
        _codec = codec;
        _timeProvider = timeProvider;
        _defaultThreshold = validated.DefaultThreshold;
        _defaultMaxHops = validated.DefaultMaxHops;
        _defaultMaxFrontier = validated.DefaultMaxFrontier;
        _learningOptions = validated.Learning;
    }

    public BrainId Id { get; }

    public async ValueTask<IReadOnlyList<ISynapse>> GetSynapsesAsync(CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        var payload = await _graphGrain.GetSynapsesAsync().WaitAsync(ct);
        return _codec.Decode<ISynapse[]>(payload);
    }

    public async ValueTask MountAsync(INeuron neuron, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(neuron);
        if (neuron.Id.Brain != Id)
        {
            throw new ArgumentException($"Neuron '{neuron.Id}' belongs to brain '{neuron.Id.Brain}', not '{Id}'.", nameof(neuron));
        }

        await _neuronRuntime.MountAsync(neuron, ct);
        var threshold = neuron.Threshold ?? _defaultThreshold;
        await _graphGrain.RegisterNeuronAsync(neuron.Id.ToString(), threshold).WaitAsync(ct);
    }

    public async ValueTask UnmountAsync(NeuronId id, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        _ = await _graphGrain.UnregisterNeuronAsync(id.ToString()).WaitAsync(ct);
        _ = await _neuronRuntime.UnmountAsync(id, ct);
    }

    public ValueTask ConnectAsync(ISynapse synapse, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(synapse);
        ct.ThrowIfCancellationRequested();
        return new ValueTask(_graphGrain.ConnectAsync(_codec.Encode(synapse)).WaitAsync(ct));
    }

    public async ValueTask DisconnectAsync(string synapseId, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        _ = await _graphGrain.DisconnectAsync(synapseId).WaitAsync(ct);
    }

    public async ValueTask<TReply> AskAsync<TReply>(
        Signal request,
        StimulusOptions? options = null,
        CancellationToken ct = default) where TReply : Signal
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

            var frontier = await StepHopAsync(currentHop, hopDepth, maxFrontier, ct);
            currentHop = await CollectNextHopAsync(frontier, ct);
            hopDepth++;
        }
    }

    public async IAsyncEnumerable<BrainEvent<TSignal>> On<TSignal>(
        NeuronTarget? sourceFilter = null,
        string? subscriptionId = null,
        long? resumeAfterCursor = null,
        [EnumeratorCancellation] CancellationToken ct = default) where TSignal : Signal
    {
        var topic = new SignalStreamTopic(Id, SignalTypes.Of<TSignal>());
        await foreach (var item in _signalStream.ReadAsync(topic, subscriptionId, resumeAfterCursor, ct))
        {
            if (item.Envelope.Payload is not TSignal typed) { continue; }
            if (sourceFilter is { } filter && !MatchesPublisher(filter, item.Envelope.Publisher)) { continue; }
            yield return new BrainEvent<TSignal>(item.Cursor, item.Envelope.Publisher, item.Envelope.TraceId, item.Envelope.OccurredAt, typed);
        }
    }

    public ValueTask LearnAsync(string traceId, float reward, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        return new ValueTask(_graphGrain.LearnAsync(traceId, reward, LearningParams).WaitAsync(ct));
    }

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;

    private OrleansLearningParams LearningParams
        => new(_learningOptions.Rate, _learningOptions.HopDecay, _learningOptions.MaxRetainedTraces);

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

    private async Task<OrleansActivatedNeuron[]> StepHopAsync(
        List<ActiveStimulus> currentHop,
        int hopDepth,
        int maxFrontier,
        CancellationToken ct)
    {
        var stimuli = new OrleansActiveStimulus[currentHop.Count];
        for (var i = 0; i < currentHop.Count; i++)
        {
            stimuli[i] = new OrleansActiveStimulus(_codec.Encode(currentHop[i].Envelope), currentHop[i].SourceActivation);
        }

        return await _graphGrain.StepHopAsync(stimuli, hopDepth, maxFrontier, LearningParams).WaitAsync(ct);
    }

    private async ValueTask<List<ActiveStimulus>> CollectNextHopAsync(OrleansActivatedNeuron[] frontier, CancellationToken ct)
    {
        if (frontier.Length == 0) { return []; }
        if (frontier.Length == 1) { return await DispatchSingleNeuronAsync(frontier[0], ct); }

        var tasks = new Task<List<ActiveStimulus>>[frontier.Length];
        for (var i = 0; i < frontier.Length; i++) { tasks[i] = DispatchSingleNeuronAsync(frontier[i], ct); }
        var results = await Task.WhenAll(tasks);

        var nextHop = new List<ActiveStimulus>();
        for (var i = 0; i < results.Length; i++) { nextHop.AddRange(results[i]); }
        return nextHop;
    }

    private async Task<List<ActiveStimulus>> DispatchSingleNeuronAsync(OrleansActivatedNeuron activated, CancellationToken ct)
    {
        var neuronId = NeuronId.Parse(activated.NeuronId, CultureInfo.InvariantCulture);
        var primary = _codec.Decode<SignalEnvelope>(activated.PrimaryStimulus);
        var triggers = new SignalEnvelope[activated.TriggeringStimuli.Length];
        for (var i = 0; i < activated.TriggeringStimuli.Length; i++)
        {
            triggers[i] = _codec.Decode<SignalEnvelope>(activated.TriggeringStimuli[i]);
        }

        var emittedList = new List<ActiveStimulus>();
        await foreach (var emitted in _neuronRuntime.DispatchAsync(neuronId, triggers, ct))
        {
            emittedList.Add(new ActiveStimulus(CreateEnvelope(emitted, primary.TraceId, primary.Id, neuronId), activated.ActivationScore));
        }

        return emittedList;
    }

    private SignalEnvelope CreateEnvelope(Signal payload, string traceId, string? parentId, NeuronId? publisher)
        => new(Guid.CreateVersion7().ToString("N"), traceId, parentId, _timeProvider.GetUtcNow(), publisher, payload);

    private static bool MatchesPublisher(NeuronTarget sourceFilter, NeuronId? publisherId)
        => publisherId is null ? sourceFilter == NeuronTarget.All : sourceFilter.Matches(publisherId.Value);
}
