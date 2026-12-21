using DigitalBrain.Plasticity;
using DigitalBrain.Topology;

namespace DigitalBrain.Propagation;

public readonly record struct ActiveStimulus(SignalEnvelope Envelope, float SourceActivation);

public sealed record ActivatedNeuron(
    NeuronId NeuronId,
    float ActivationScore,
    IReadOnlyList<SignalEnvelope> TriggeringStimuli);

public sealed record PropagationStepResult(
    IReadOnlyList<ActivatedNeuron> ActivatedFrontier,
    IReadOnlyList<SynapseVetoed> Vetoes);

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

        if (hopStimuli.Count == 0) { return new PropagationStepResult([], []); }

        var accumulators = new Dictionary<NeuronId, TargetAccumulator>();
        var vetoedTargets = new HashSet<NeuronId>();
        var vetoes = new List<SynapseVetoed>();

        foreach (var active in hopStimuli)
        {
            EvaluateStimulusRoutes(synapseGraph, plasticity, active, hopDepth, accumulators, vetoedTargets, vetoes);
        }

        var frontier = SelectActivatedFrontier(accumulators, vetoedTargets, maxFrontierWidth);
        return new PropagationStepResult(frontier, vetoes);
    }

    private static void EvaluateStimulusRoutes(
        ISynapseGraph synapseGraph,
        ISynapsePlasticity plasticity,
        ActiveStimulus active,
        int hopDepth,
        Dictionary<NeuronId, TargetAccumulator> accumulators,
        HashSet<NeuronId> vetoedTargets,
        List<SynapseVetoed> vetoes)
    {
        var routes = synapseGraph.ResolveOutgoingRoutes(active.Envelope.Publisher);
        foreach (var route in routes)
        {
            var conduction = route.Synapse.Conduct(active.Envelope, active.SourceActivation);
            if (conduction.Outcome == ConductionOutcome.Vetoed)
            {
                _ = vetoedTargets.Add(route.Target.Id);
                vetoes.Add(new SynapseVetoed(
                    route.Synapse.Id, route.Target.Id, active.Envelope.TraceId, conduction.VetoReason ?? "Vetoed"));
                continue;
            }

            if (conduction.Outcome != ConductionOutcome.Conducted) { continue; }
            if (!accumulators.TryGetValue(route.Target.Id, out var acc))
            {
                acc = new TargetAccumulator(route.Target);
                accumulators.Add(route.Target.Id, acc);
            }

            acc.Add(conduction.Current, active.Envelope);
            plasticity.RecordCausalTraversal(active.Envelope.TraceId, route.Synapse.Id, active.SourceActivation, hopDepth);
        }
    }

    private static List<ActivatedNeuron> SelectActivatedFrontier(
        Dictionary<NeuronId, TargetAccumulator> accumulators,
        HashSet<NeuronId> vetoedTargets,
        int maxFrontierWidth)
    {
        var activated = new List<ActivatedNeuron>();
        foreach (var (targetId, acc) in accumulators)
        {
            if (vetoedTargets.Contains(targetId)) { continue; }
            var score = MathF.Tanh(acc.TotalCurrent);
            if (acc.Target.EffectiveThreshold.IsReachedBy(score))
            {
                activated.Add(new ActivatedNeuron(targetId, score, acc.Stimuli));
            }
        }

        return [.. activated
            .OrderByDescending(static item => item.ActivationScore)
            .Take(Math.Max(1, maxFrontierWidth))];
    }

    private sealed class TargetAccumulator(NeuronDescriptor target)
    {
        private readonly List<SignalEnvelope> _stimuli = [];

        public NeuronDescriptor Target { get; } = target;

        public float TotalCurrent { get; private set; }

        public IReadOnlyList<SignalEnvelope> Stimuli => _stimuli;

        public void Add(float current, SignalEnvelope stimulus)
        {
            TotalCurrent += current;
            if (_stimuli.Count == 0 || _stimuli[^1].Id != stimulus.Id)
            {
                _stimuli.Add(stimulus);
            }
        }
    }
}
