using DigitalBrain.Learning;
using DigitalBrain.Topology;

namespace DigitalBrain.Propagation;

internal readonly record struct ActiveStimulus(SignalEnvelope Envelope, float SourceActivation);

internal sealed record ActivatedNeuron(
    NeuronId NeuronId,
    float ActivationScore,
    SignalEnvelope PrimaryStimulus,
    IReadOnlyList<SignalEnvelope> TriggeringStimuli);

internal static class SignalPropagator
{
    public static IReadOnlyList<ActivatedNeuron> StepHop(
        ISynapseGraph synapseGraph,
        SynapseLearning learning,
        IReadOnlyList<ActiveStimulus> hopStimuli,
        int hopDepth,
        int maxFrontierWidth)
    {
        if (hopStimuli.Count == 0) { return []; }

        var accumulators = new Dictionary<NeuronId, TargetAccumulator>();
        foreach (var active in hopStimuli)
        {
            EvaluateStimulusRoutes(synapseGraph, learning, active, hopDepth, accumulators);
        }

        return SelectFrontier(accumulators, maxFrontierWidth);
    }

    private static void EvaluateStimulusRoutes(
        ISynapseGraph synapseGraph,
        SynapseLearning learning,
        ActiveStimulus active,
        int hopDepth,
        Dictionary<NeuronId, TargetAccumulator> accumulators)
    {
        foreach (var route in synapseGraph.ResolveOutgoingRoutes(active.Envelope.Publisher))
        {
            if (!accumulators.TryGetValue(route.Target.Id, out var acc))
            {
                acc = new TargetAccumulator(route.Target, learning);
                accumulators.Add(route.Target.Id, acc);
            }

            var context = new SynapseContext(active.Envelope, active.SourceActivation, route.Target, hopDepth);
            var effect = route.Synapse.Evaluate(in context);
            acc.Apply(route.Synapse.Id, in context, in effect);
        }
    }

    private static List<ActivatedNeuron> SelectFrontier(
        Dictionary<NeuronId, TargetAccumulator> accumulators,
        int maxFrontierWidth)
    {
        var activated = new List<ActivatedNeuron>();
        foreach (var (_, acc) in accumulators)
        {
            if (acc.TryActivate(out var neuron)) { activated.Add(neuron); }
        }

        activated.Sort(static (a, b) => b.ActivationScore.CompareTo(a.ActivationScore));
        if (activated.Count > maxFrontierWidth)
        {
            activated.RemoveRange(maxFrontierWidth, activated.Count - maxFrontierWidth);
        }

        return activated;
    }

    private sealed class TargetAccumulator(NeuronDescriptor target, SynapseLearning learning)
    {
        private readonly List<SignalEnvelope> _stimuli = [];
        private readonly HashSet<string> _seenIds = new(StringComparer.Ordinal);
        private readonly List<(string TraceId, string Id, float PreActivation, int HopDepth)> _tracked = [];
        private SignalEnvelope? _primary;
        private float _primaryWeight;
        private float _totalCurrent;
        private bool _vetoed;

        public void Apply(string synapseId, in SynapseContext context, in SynapseEffect effect)
        {
            if (effect.Veto) { _vetoed = true; return; }
            if (!float.IsFinite(effect.Current) || MathF.Abs(effect.Current) <= 1e-6f) { return; }

            _totalCurrent += effect.Current;
            if (_seenIds.Add(context.Stimulus.Id)) { _stimuli.Add(context.Stimulus); }
            if (effect.Current > 0f && (_primary is null || effect.Current > _primaryWeight))
            {
                _primary = context.Stimulus;
                _primaryWeight = effect.Current;
            }

            if (effect.TrackLearning)
            {
                _tracked.Add((context.Stimulus.TraceId, synapseId, context.SourceActivation, context.HopDepth));
            }
        }

        public bool TryActivate(out ActivatedNeuron activated)
        {
            activated = null!;
            if (_vetoed || _primary is null) { return false; }

            var squashed = MathF.Tanh(_totalCurrent);
            if (squashed < target.EffectiveThreshold || squashed <= 0f) { return false; }

            foreach (var (traceId, id, preActivation, hopDepth) in _tracked)
            {
                learning.Record(traceId, id, preActivation, squashed, hopDepth);
            }

            activated = new ActivatedNeuron(target.Id, squashed, _primary, _stimuli);
            return true;
        }
    }
}
