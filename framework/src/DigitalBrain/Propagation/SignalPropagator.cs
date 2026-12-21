using DigitalBrain.Plasticity;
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
        EligibilityTracePlasticity plasticity,
        IReadOnlyList<ActiveStimulus> hopStimuli,
        int hopDepth,
        int maxFrontierWidth)
    {
        if (hopStimuli.Count == 0) { return []; }

        var accumulators = new Dictionary<NeuronId, TargetNeuronState>();
        foreach (var active in hopStimuli)
        {
            EvaluateStimulusRoutes(synapseGraph, plasticity, active, hopDepth, accumulators);
        }

        return SelectActivatedFrontier(accumulators, maxFrontierWidth);
    }

    private static void EvaluateStimulusRoutes(
        ISynapseGraph synapseGraph,
        EligibilityTracePlasticity plasticity,
        ActiveStimulus active,
        int hopDepth,
        Dictionary<NeuronId, TargetNeuronState> accumulators)
    {
        var routes = synapseGraph.ResolveOutgoingRoutes(active.Envelope.Publisher);
        foreach (var route in routes)
        {
            if (!accumulators.TryGetValue(route.Target.Id, out var state))
            {
                state = new TargetNeuronState(route.Target, plasticity);
                accumulators.Add(route.Target.Id, state);
            }

            var context = new SynapseContext(active.Envelope, active.SourceActivation, route.Target, hopDepth);
            var effect = route.Synapse.Evaluate(in context);
            state.Apply(route.Synapse.Id, in context, in effect);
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
        string TraceId, SynapseId SynapseId, float PreActivation, int HopDepth);

    private sealed class TargetNeuronState(NeuronDescriptor target, EligibilityTracePlasticity plasticity)
    {
        private readonly List<SignalEnvelope> _stimuli = [];
        private readonly HashSet<string> _seenStimulusIds = new(StringComparer.Ordinal);
        private readonly List<BufferedPlasticTraversal> _bufferedPlastic = [];
        private SignalEnvelope? _primaryStimulus;
        private float _primaryContribution = float.NegativeInfinity;
        private float _totalCurrent;
        private bool _isVetoed;

        public void Apply(SynapseId synapseId, in SynapseContext context, in SynapseEffect effect)
        {
            if (effect.Veto) { _isVetoed = true; return; }
            if (!float.IsFinite(effect.Current) || MathF.Abs(effect.Current) <= 1e-6f) { return; }

            _totalCurrent += effect.Current;
            RecordContributingStimulus(context.Stimulus, effect.Current);
            if (effect.RecordPlasticity)
            {
                _bufferedPlastic.Add(new BufferedPlasticTraversal(
                    context.Stimulus.TraceId, synapseId, context.SourceActivation, context.HopDepth));
            }
        }

        public bool TryResolveActivation(out ActivatedNeuron activated)
        {
            activated = null!;
            if (_isVetoed || _stimuli.Count == 0 || _primaryStimulus is null) { return false; }

            var squashed = MathF.Tanh(_totalCurrent);
            if (squashed < target.EffectiveThreshold || squashed <= 0f) { return false; }

            foreach (var entry in _bufferedPlastic)
            {
                plasticity.RecordCausalTraversal(entry.TraceId, entry.SynapseId, entry.PreActivation, squashed, entry.HopDepth);
            }

            activated = new ActivatedNeuron(target.Id, squashed, _primaryStimulus, _stimuli);
            return true;
        }

        private void RecordContributingStimulus(SignalEnvelope stimulus, float contribution)
        {
            if (_seenStimulusIds.Add(stimulus.Id)) { _stimuli.Add(stimulus); }
            if (contribution > _primaryContribution || _primaryStimulus is null)
            {
                _primaryContribution = contribution;
                _primaryStimulus = stimulus;
            }
        }
    }
}
