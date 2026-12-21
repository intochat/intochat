using DigitalBrain.Plasticity;
using DigitalBrain.Topology;

namespace DigitalBrain.Propagation;

public readonly record struct ActiveStimulus(SignalEnvelope Envelope, float SourceActivation);

public readonly record struct SynapsePropagationContext(
    SignalEnvelope Stimulus,
    float SourceActivation,
    NeuronDescriptor Target,
    int HopDepth,
    float? LiveEffectiveWeight = null);

public interface ISynapseTargetAccumulator
{
    void AddCurrent(float current);

    void ScaleGain(float multiplier);

    void ShiftThreshold(float delta);

    void ForceActivate(float activationScore = 1.0f);

    void Veto();

    void EmitDiagnostic(Signal diagnostic);

    void RecordPlasticTraversal(SynapseId synapseId);
}

public sealed record ActivatedNeuron(
    NeuronId NeuronId,
    float ActivationScore,
    SignalEnvelope PrimaryStimulus,
    IReadOnlyList<SignalEnvelope> TriggeringStimuli);

public sealed record HopDiagnostic(
    Signal Signal,
    CausalTraceId TraceId,
    SignalId TriggeringSignalId,
    NeuronId? TriggeringPublisher);

public sealed record PropagationStepResult(
    IReadOnlyList<ActivatedNeuron> ActivatedFrontier,
    IReadOnlyList<HopDiagnostic> Diagnostics);

public interface ISignalPropagator
{
    PropagationStepResult StepHop(
        ISynapseGraph synapseGraph,
        ISynapsePlasticity plasticity,
        IReadOnlyList<ActiveStimulus> hopStimuli,
        int hopDepth,
        int maxFrontierWidth);
}

public sealed class SignalPropagator : ISignalPropagator
{
    public PropagationStepResult StepHop(
        ISynapseGraph synapseGraph,
        ISynapsePlasticity plasticity,
        IReadOnlyList<ActiveStimulus> hopStimuli,
        int hopDepth,
        int maxFrontierWidth)
    {
        ArgumentNullException.ThrowIfNull(synapseGraph);
        ArgumentNullException.ThrowIfNull(plasticity);
        ArgumentNullException.ThrowIfNull(hopStimuli);
        ArgumentOutOfRangeException.ThrowIfNegative(hopDepth);
        ArgumentOutOfRangeException.ThrowIfLessThan(maxFrontierWidth, 1);
        if (hopStimuli.Count == 0) { return new PropagationStepResult([], []); }

        var accumulators = new Dictionary<NeuronId, TargetNeuronState>();
        var diagnostics = new List<HopDiagnostic>();
        foreach (var active in hopStimuli)
        {
            EvaluateStimulusRoutes(synapseGraph, plasticity, active, hopDepth, accumulators, diagnostics);
        }

        return new PropagationStepResult(SelectActivatedFrontier(accumulators, maxFrontierWidth), diagnostics);
    }

    private static void EvaluateStimulusRoutes(
        ISynapseGraph synapseGraph,
        ISynapsePlasticity plasticity,
        ActiveStimulus active,
        int hopDepth,
        Dictionary<NeuronId, TargetNeuronState> accumulators,
        List<HopDiagnostic> diagnostics)
    {
        var routes = synapseGraph.ResolveOutgoingRoutes(active.Envelope.Publisher);
        foreach (var route in routes)
        {
            if (!accumulators.TryGetValue(route.Target.Id, out var state))
            {
                state = new TargetNeuronState(route.Target, plasticity, diagnostics);
                accumulators.Add(route.Target.Id, state);
            }

            var context = new SynapsePropagationContext(
                active.Envelope, active.SourceActivation, route.Target, hopDepth, route.LiveEffectiveWeight);
            state.BeginRoute(in context, route.Synapse.Ring);
            route.Synapse.Propagate(in context, state);
        }
    }

    private static List<ActivatedNeuron> SelectActivatedFrontier(
        Dictionary<NeuronId, TargetNeuronState> accumulators,
        int maxFrontierWidth)
    {
        var activated = new List<ActivatedNeuron>();
        foreach (var (_, state) in accumulators)
        {
            if (state.TryResolveActivation(out var neuron)) { activated.Add(neuron); }
        }

        return [.. activated.OrderByDescending(static item => item.ActivationScore).Take(maxFrontierWidth)];
    }

    private readonly record struct BufferedPlasticTraversal(
        CausalTraceId TraceId, SynapseId SynapseId, float PreActivation, int HopDepth);

    private sealed class TargetNeuronState(
        NeuronDescriptor target,
        ISynapsePlasticity plasticity,
        List<HopDiagnostic> diagnostics) : ISynapseTargetAccumulator
    {
        private readonly List<SignalEnvelope> _stimuli = [];
        private readonly HashSet<SignalId> _seenStimulusIds = [];
        private readonly List<BufferedPlasticTraversal> _bufferedPlastic = [];
        private SynapsePropagationContext _currentContext;
        private AuthorityRing _currentSynapseRing;
        private SignalEnvelope? _primaryStimulus;
        private float _primaryContribution = float.NegativeInfinity;
        private float _totalCurrent;
        private float _gainMultiplier = 1.0f;
        private float _thresholdShift;
        private float? _forcedScore;
        private bool _isVetoed;

        private bool IsRingBlocked => _currentSynapseRing > target.Ring;

        public void BeginRoute(in SynapsePropagationContext context, AuthorityRing synapseRing)
        {
            _currentContext = context;
            _currentSynapseRing = synapseRing;
        }

        public void AddCurrent(float current)
        {
            if (!float.IsFinite(current) || MathF.Abs(current) <= 1e-6f) { return; }
            _totalCurrent += current;
            RecordContributingStimulus(current);
        }

        public void ScaleGain(float multiplier)
        {
            if (IsRingBlocked || !float.IsFinite(multiplier) || multiplier < 0f) { return; }
            _gainMultiplier *= multiplier;
        }

        public void ShiftThreshold(float delta)
        {
            if (IsRingBlocked || !float.IsFinite(delta)) { return; }
            _thresholdShift += delta;
        }

        public void ForceActivate(float activationScore = 1.0f)
        {
            if (IsRingBlocked || !float.IsFinite(activationScore) || activationScore <= 0f) { return; }
            var clamped = Math.Clamp(activationScore, 1e-4f, 1.0f);
            _forcedScore = _forcedScore is { } existing ? MathF.Max(existing, clamped) : clamped;
            RecordContributingStimulus(clamped);
        }

        public void Veto()
        {
            if (IsRingBlocked) { return; }
            _isVetoed = true;
        }

        public void EmitDiagnostic(Signal diagnostic)
        {
            ArgumentNullException.ThrowIfNull(diagnostic);
            diagnostics.Add(new HopDiagnostic(
                diagnostic, _currentContext.Stimulus.TraceId, _currentContext.Stimulus.Id, _currentContext.Stimulus.Publisher));
        }

        public void RecordPlasticTraversal(SynapseId synapseId)
            => _bufferedPlastic.Add(new BufferedPlasticTraversal(
                _currentContext.Stimulus.TraceId, synapseId, _currentContext.SourceActivation, _currentContext.HopDepth));

        public bool TryResolveActivation(out ActivatedNeuron activated)
        {
            activated = null!;
            if (_isVetoed || _stimuli.Count == 0 || _primaryStimulus is null) { return false; }

            var squashed = MathF.Tanh(_totalCurrent * _gainMultiplier);
            var effectiveThreshold = Math.Clamp(target.EffectiveThreshold.Value + _thresholdShift, 1e-4f, 0.9999f);
            if (_forcedScore is null && squashed < effectiveThreshold) { return false; }

            var finalScore = _forcedScore is { } forced ? MathF.Max(forced, squashed) : squashed;
            if (finalScore <= 0f) { return false; }

            foreach (var entry in _bufferedPlastic)
            {
                plasticity.RecordCausalTraversal(entry.TraceId, entry.SynapseId, entry.PreActivation, finalScore, entry.HopDepth);
            }

            activated = new ActivatedNeuron(target.Id, finalScore, _primaryStimulus, _stimuli);
            return true;
        }

        private void RecordContributingStimulus(float contribution)
        {
            var stimulus = _currentContext.Stimulus;
            if (_seenStimulusIds.Add(stimulus.Id)) { _stimuli.Add(stimulus); }
            if (contribution > _primaryContribution || _primaryStimulus is null)
            {
                _primaryContribution = contribution;
                _primaryStimulus = stimulus;
            }
        }
    }
}
