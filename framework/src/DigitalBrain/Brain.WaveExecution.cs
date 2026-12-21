using System.Runtime.CompilerServices;
using DigitalBrain.Information;
using DigitalBrain.Propagation;
using DigitalBrain.Specifications;
using DigitalBrain.Streams;
using DigitalBrain.Vectors;

namespace DigitalBrain;

public sealed partial class Brain
{
    public async IAsyncEnumerable<SignalEnvelope> StimulateAsync(
        Signal stimulus,
        StimulusContext? context = null,
        [EnumeratorCancellation] CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(stimulus);
        var ctx = context ?? new StimulusContext();
        var traceId = ctx.CorrelationTraceId ?? $"trace:{Guid.NewGuid():N}";
        var rootEnvelope = CreateEnvelope(
            stimulus,
            traceId,
            ctx.ParentSignalId,
            ctx.Publisher ?? _sensoryEntryNeuronId,
            ctx.Ring,
            ctx.AttachedContent,
            ctx.MeaningVector,
            ctx.Valence);

        _lastWaveDiagnostics.Clear();
        var queue = new Queue<(SignalEnvelope Envelope, int HopDepth)>();
        queue.Enqueue((rootEnvelope, 0));

        while (queue.Count > 0)
        {
            var (current, hopDepth) = queue.Dequeue();
            await AppendToStreamAndWalAsync(current, ct);
            if (current.Valence.HasVerificationFeedback)
            {
                _ = _plasticity.ApplyVerificationOutcome(current.CorrelationTraceId, current.Valence, _topology);
            }

            yield return current;
            if (hopDepth >= ctx.MaxPropagationHops) { continue; }

            var stepResult = await _propagator.ExecuteSingleHopAsync(
                _topology, _plasticity, current, hopDepth, ctx.MaxActiveFrontierWidth, ct);
            _lastWaveDiagnostics.Add(stepResult.Diagnostics);
            await DispatchActivatedFrontierAsync(stepResult.ActivatedFrontier, current, hopDepth, queue, ct);
        }
    }

    public ValueTask RecordVerificationOutcomeAsync(
        string correlationTraceId,
        OutcomeValence outcome,
        CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        _ = _plasticity.ApplyVerificationOutcome(correlationTraceId, outcome, _topology);
        return ValueTask.CompletedTask;
    }

    private async ValueTask DispatchActivatedFrontierAsync(
        IReadOnlyList<ActivatedNeuronDispatch> activatedFrontier,
        SignalEnvelope cause,
        int hopDepth,
        Queue<(SignalEnvelope Envelope, int HopDepth)> queue,
        CancellationToken ct)
    {
        foreach (var dispatch in activatedFrontier)
        {
            var deliveredEnvelope = cause with
            {
                Payload = dispatch.DeliveredSignal,
                AttachedContent = dispatch.AttachedEvidence ?? cause.AttachedContent,
            };
            var turnCtx = new TurnExecutionContext(this, dispatch.Neuron.Id);
            await foreach (var emitted in dispatch.Neuron.ReactAsync(deliveredEnvelope, turnCtx, ct))
            {
                var next = CreateEnvelope(
                    emitted, cause.CorrelationTraceId, cause.SignalId, dispatch.Neuron.Id,
                    AuthorityRing.Owner, dispatch.AttachedEvidence, null, OutcomeValence.Neutral);
                queue.Enqueue((next, hopDepth + 1));
            }

            foreach (var side in turnCtx.SideEmissions)
            {
                var next = CreateEnvelope(
                    side.Signal, cause.CorrelationTraceId, cause.SignalId, dispatch.Neuron.Id,
                    AuthorityRing.Owner, side.Content, side.Meaning, side.Valence);
                queue.Enqueue((next, hopDepth + 1));
            }
        }
    }

    private async ValueTask AppendToStreamAndWalAsync(SignalEnvelope envelope, CancellationToken ct)
    {
        var topic = new SignalStreamTopic(Id, envelope.Payload.GetType().Name);
        var sequence = await _streamFabric.AppendToTopicAsync(topic, envelope, ct);
        if (!envelope.IsEphemeral && _persistenceStore is not null)
        {
            await _persistenceStore.AppendSignalWalAsync(Id, sequence, envelope, ct);
        }
    }

    private SignalEnvelope CreateEnvelope(
        Signal payload,
        string correlationTraceId,
        string? parentSignalId,
        NeuronId publisher,
        AuthorityRing ring,
        ContentSlice? attachedContent,
        SemanticVector? meaningVector,
        OutcomeValence valence)
        => new(
            SignalId: $"sig:{Interlocked.Increment(ref _signalCounter):D8}",
            CorrelationTraceId: correlationTraceId,
            ParentSignalId: parentSignalId,
            Timestamp: _clock.AdvanceLocal(),
            Publisher: publisher,
            Ring: ring,
            Payload: payload,
            AttachedContent: attachedContent,
            MeaningVector: meaningVector,
            Valence: valence);

    private TContract? FindNeuronContract<TContract>(Func<INeuron, bool> predicate) where TContract : class
        => _topology.Neurons.FirstOrDefault(predicate) as TContract;

    private bool MatchesSourcePublisher(INeuronSpecification sourceFilter, NeuronId publisherId)
    {
        if (_topology.TryGetNeuronIndex(publisherId, out var index))
        {
            return sourceFilter.IsSatisfiedBy(_topology.Neurons[index]);
        }

        return sourceFilter.IsSatisfiedBy(new SensoryEntryNeuron(publisherId));
    }

    private sealed class SensoryEntryNeuron(NeuronId id) : NeuronBase(id, activationThreshold: 2.0f)
    {
        public override async IAsyncEnumerable<Signal> ReactAsync(
            SignalEnvelope stimulus,
            INeuronTurnContext context,
            [EnumeratorCancellation] CancellationToken ct = default)
        {
            await Task.CompletedTask;
            yield break;
        }
    }

    private sealed class TurnExecutionContext(Brain brain, NeuronId self) : INeuronTurnContext
    {
        public List<(Signal Signal, ContentSlice? Content, SemanticVector? Meaning, OutcomeValence Valence)> SideEmissions { get; } = [];
        public BrainId BrainId => brain.Id;
        public NeuronId Self => self;
        public IContentAddressedStore ContentStore => brain.ContentStore;
        public TimeProvider Time => brain._timeProvider;

        public ValueTask EmitAsync(
            Signal signal,
            ContentSlice? attachedContent = null,
            SemanticVector? meaningVector = null,
            OutcomeValence valence = default,
            CancellationToken ct = default)
        {
            ct.ThrowIfCancellationRequested();
            SideEmissions.Add((signal, attachedContent, meaningVector, valence));
            return ValueTask.CompletedTask;
        }

        public TContract Get<TContract>() where TContract : class => brain.Get<TContract>();
        public TContract Get<TContract>(string key) where TContract : class => brain.Get<TContract>(key);
        public TContract Get<TContract>(NeuronId id) where TContract : class => brain.Get<TContract>(id);
    }
}
