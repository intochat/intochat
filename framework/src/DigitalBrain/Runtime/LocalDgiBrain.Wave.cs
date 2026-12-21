using System.Runtime.CompilerServices;
using DigitalBrain.Capabilities;
using DigitalBrain.Dgi;
using DigitalBrain.Engine;
using DigitalBrain.Information;

namespace DigitalBrain.Runtime;

public sealed partial class LocalDgiBrain
{
    public async IAsyncEnumerable<SignalEnvelope> StimulateAsync(
        Signal stimulus,
        StimulusOptions? options = null,
        [EnumeratorCancellation] CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(stimulus);
        var opts = options ?? new StimulusOptions();
        var traceId = opts.TraceId ?? $"trace:{Guid.NewGuid():N}";
        var root = CreateEnvelope(
            stimulus,
            traceId,
            opts.ParentSignalId,
            opts.Publisher ?? _entryNeuronId,
            opts.Ring,
            opts.Information,
            opts.SemanticGauge384,
            opts.Valence);

        _lastWaveTrace.Clear();
        var frontier = new Queue<(SignalEnvelope Envelope, int Depth)>();
        frontier.Enqueue((root, 0));

        while (frontier.Count > 0)
        {
            var (current, depth) = frontier.Dequeue();
            await RecordToFabricAndPersistenceAsync(current, ct);
            if (current.IsVerificationFeedback)
            {
                _ = _plasticity.ApplyOutcomeValence(current.TraceId, current.Valence, _field);
            }

            yield return current;
            if (depth >= opts.MaxWaveDepth) { continue; }

            var step = await _propagator.PropagateStepAsync(_field, _plasticity, current, depth, opts.TopKFrontier, ct);
            _lastWaveTrace.Add(step.Snapshot);
            await DispatchWokenFrontierAsync(step.WokenNeurons, current, depth, frontier, ct);
        }
    }

    public ValueTask RecordOutcomeValenceAsync(string traceId, float valence, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        _ = _plasticity.ApplyOutcomeValence(traceId, valence, _field);
        return ValueTask.CompletedTask;
    }

    private async ValueTask DispatchWokenFrontierAsync(
        IReadOnlyList<WokenNeuronStimulus> woken,
        SignalEnvelope cause,
        int depth,
        Queue<(SignalEnvelope Envelope, int Depth)> frontier,
        CancellationToken ct)
    {
        foreach (var item in woken)
        {
            var delivered = cause with
            {
                Payload = item.DeliveredPayload,
                Information = item.AttachedEvidence ?? cause.Information,
            };
            var turnCtx = new NeuronTurnContext(this, item.Neuron.Id);
            await foreach (var emitted in item.Neuron.ReactAsync(delivered, turnCtx, ct))
            {
                var child = CreateEnvelope(emitted, cause.TraceId, cause.SignalId, item.Neuron.Id, AuthorityRing.OwnerTrusted, item.AttachedEvidence, default, 0f);
                frontier.Enqueue((child, depth + 1));
            }

            foreach (var side in turnCtx.SideEmissions)
            {
                var child = CreateEnvelope(side.Signal, cause.TraceId, cause.SignalId, item.Neuron.Id, AuthorityRing.OwnerTrusted, side.Info, side.Gauge, side.Valence);
                frontier.Enqueue((child, depth + 1));
            }
        }
    }

    private async ValueTask RecordToFabricAndPersistenceAsync(SignalEnvelope env, CancellationToken ct)
    {
        var typedTopic = new StreamTopicKey(Id, env.Payload.GetType().Name);
        var seq = await _streams.AppendAsync(typedTopic, env, ct);
        _ = await _streams.AppendAsync(new StreamTopicKey(Id, "*"), env, ct);
        if (!env.IsEphemeral && _persistence is not null)
        {
            await _persistence.AppendSignalWalAsync(Id, seq, env, ct);
        }
    }

    private SignalEnvelope CreateEnvelope(
        Signal payload,
        string traceId,
        string? parentId,
        NeuronId publisher,
        AuthorityRing ring,
        InformationSpan? info,
        ReadOnlyMemory<float> gauge,
        float valence)
        => new(
            SignalId: $"sig:{Interlocked.Increment(ref _hlcCounter):D8}",
            TraceId: traceId,
            ParentSignalId: parentId,
            HlcTick: _time.GetUtcNow().UtcTicks,
            Publisher: publisher,
            Ring: ring,
            Payload: payload,
            Information: info,
            SemanticGauge384: gauge,
            Valence: valence);

    private static BrainEvent<TSignal> ToBrainEvent<TSignal>(long seq, SignalEnvelope env, TSignal typed) where TSignal : Signal
        => new(seq, env.Publisher, env.TraceId, new DateTimeOffset(env.HlcTick, TimeSpan.Zero), typed);

    private T? FindContractNeuron<T>(Func<IDgiNeuron, bool> predicate) where T : class
        => _field.Neurons.FirstOrDefault(predicate) as T;

    private static NeuronSelector? ParseSourceSelector(string? from)
    {
        if (string.IsNullOrWhiteSpace(from)) { return null; }
        if (NeuronId.TryParse(from, out var id)) { return NeuronSelector.ByNeuron(id); }
        var slash = from.IndexOf('/');
        return slash > 0
            ? new NeuronSelector(NeuronType: from[..slash], Key: from[(slash + 1)..])
            : new NeuronSelector(NeuronType: from);
    }

    private static bool MatchesPublisher(NeuronSelector selector, NeuronId publisher)
        => (selector.NeuronType is null || string.Equals(selector.NeuronType, publisher.Type, StringComparison.Ordinal))
           && (selector.Key is null || string.Equals(selector.Key, publisher.Key, StringComparison.Ordinal));

    private sealed class SensoryRootNeuron(NeuronId id) : IDgiNeuron
    {
        public NeuronId Id { get; } = id;
        public IReadOnlyList<CapabilityId> Capabilities => [];
        public float ActivationThreshold => 2.0f;

        public async IAsyncEnumerable<Signal> ReactAsync(
            SignalEnvelope stimulus,
            IDgiNeuronContext context,
            [EnumeratorCancellation] CancellationToken ct = default)
        {
            await Task.CompletedTask;
            yield break;
        }
    }

    private sealed class NeuronTurnContext(LocalDgiBrain brain, NeuronId self) : IDgiNeuronContext
    {
        public List<(Signal Signal, InformationSpan? Info, ReadOnlyMemory<float> Gauge, float Valence)> SideEmissions { get; } = [];
        public BrainId BrainId => brain.Id;
        public NeuronId Self => self;
        public IInformationStore Information => brain.Information;
        public TimeProvider Time => brain._time;

        public ValueTask EmitAsync(
            Signal signal,
            InformationSpan? information = null,
            ReadOnlyMemory<float> semanticGauge384 = default,
            float valence = 0f,
            CancellationToken ct = default)
        {
            ct.ThrowIfCancellationRequested();
            SideEmissions.Add((signal, information, semanticGauge384, valence));
            return ValueTask.CompletedTask;
        }

        public T Get<T>() where T : class => brain.Get<T>();
        public T Get<T>(string key) where T : class => brain.Get<T>(key);
        public T Get<T>(NeuronId id) where T : class => brain.Get<T>(id);
    }
}
