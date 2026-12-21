using DigitalBrain.Neurons;
using DigitalBrain.Plasticity;
using DigitalBrain.Topology;

namespace DigitalBrain.Propagation;

public readonly record struct ActiveStimulus(SignalEnvelope Envelope, float SourceActivation);

public readonly record struct ActivatedNeuron(
    NeuronId NeuronId,
    float ActivationScore,
    SignalEnvelope TriggeringStimulus);

public sealed record PropagationStepResult(
    IReadOnlyList<ActivatedNeuron> ActivatedFrontier,
    IReadOnlyList<SynapseVetoed> Vetoes);

public interface ISignalPropagator
{
    ValueTask<PropagationStepResult> StepHopAsync(
        INeuronRuntime neuronRuntime,
        ISynapseGraph synapseGraph,
        ISynapsePlasticity plasticity,
        IReadOnlyList<ActiveStimulus> hopStimuli,
        int hopDepth,
        int maxFrontierWidth,
        CancellationToken ct = default);

    ValueTask<SynapseVetoed?> CheckSubscriberVetoAsync(
        INeuronRuntime neuronRuntime,
        ISynapseGraph synapseGraph,
        SignalEnvelope stimulus,
        NeuronDescriptor subscriber,
        CancellationToken ct = default);
}

public sealed class SignalPropagator : ISignalPropagator
{
    public async ValueTask<PropagationStepResult> StepHopAsync(
        INeuronRuntime neuronRuntime,
        ISynapseGraph synapseGraph,
        ISynapsePlasticity plasticity,
        IReadOnlyList<ActiveStimulus> hopStimuli,
        int hopDepth,
        int maxFrontierWidth,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(neuronRuntime);
        ArgumentNullException.ThrowIfNull(synapseGraph);
        ArgumentNullException.ThrowIfNull(plasticity);
        ArgumentNullException.ThrowIfNull(hopStimuli);

        if (hopStimuli.Count == 0) { return new PropagationStepResult([], []); }

        var summedCurrents = new Dictionary<NeuronId, (NeuronDescriptor Target, float Current, SignalEnvelope LastStimulus)>();
        var vetoedTargets = new HashSet<NeuronId>();
        var vetoes = new List<SynapseVetoed>();

        foreach (var active in hopStimuli)
        {
            await AccumulateStimulusRoutesAsync(
                neuronRuntime, synapseGraph, plasticity, active, hopDepth, summedCurrents, vetoedTargets, vetoes, ct);
        }

        var frontier = SelectActivatedFrontier(summedCurrents, vetoedTargets, maxFrontierWidth);
        return new PropagationStepResult(frontier, vetoes);
    }

    public async ValueTask<SynapseVetoed?> CheckSubscriberVetoAsync(
        INeuronRuntime neuronRuntime,
        ISynapseGraph synapseGraph,
        SignalEnvelope stimulus,
        NeuronDescriptor subscriber,
        CancellationToken ct = default)
    {
        var candidateVetoes = synapseGraph.ResolveVetoSynapses(neuronRuntime, stimulus.Publisher, subscriber);
        foreach (var vetoSynapse in candidateVetoes)
        {
            var result = await vetoSynapse.ConductAsync(stimulus, preSynapticActivation: 1.0f, ct);
            if (result.IsVeto)
            {
                return new SynapseVetoed(vetoSynapse.Id, subscriber.Id, stimulus.TraceId, result.VetoReason ?? "Vetoed");
            }
        }

        return null;
    }

    private static async ValueTask AccumulateStimulusRoutesAsync(
        INeuronRuntime neuronRuntime,
        ISynapseGraph synapseGraph,
        ISynapsePlasticity plasticity,
        ActiveStimulus active,
        int hopDepth,
        Dictionary<NeuronId, (NeuronDescriptor Target, float Current, SignalEnvelope LastStimulus)> summedCurrents,
        HashSet<NeuronId> vetoedTargets,
        List<SynapseVetoed> vetoes,
        CancellationToken ct)
    {
        var routes = synapseGraph.ResolveOutgoingRoutes(neuronRuntime, active.Envelope.Publisher);
        foreach (var route in routes)
        {
            var conduction = await route.Synapse.ConductAsync(active.Envelope, active.SourceActivation, ct);
            if (conduction.IsVeto)
            {
                _ = vetoedTargets.Add(route.Target.Id);
                vetoes.Add(new SynapseVetoed(
                    route.Synapse.Id, route.Target.Id, active.Envelope.TraceId, conduction.VetoReason ?? "Vetoed"));
                continue;
            }

            if (!conduction.DidConduct) { continue; }
            var nextCurrent = summedCurrents.TryGetValue(route.Target.Id, out var prev)
                ? prev.Current + conduction.PostSynapticCurrent
                : conduction.PostSynapticCurrent;
            summedCurrents[route.Target.Id] = (route.Target, nextCurrent, active.Envelope);
            plasticity.RecordCausalTraversal(active.Envelope.TraceId, route.Synapse.Id, active.SourceActivation, hopDepth);
        }
    }

    private static List<ActivatedNeuron> SelectActivatedFrontier(
        Dictionary<NeuronId, (NeuronDescriptor Target, float Current, SignalEnvelope LastStimulus)> summedCurrents,
        HashSet<NeuronId> vetoedTargets,
        int maxFrontierWidth)
    {
        var activated = new List<ActivatedNeuron>();
        foreach (var (targetId, entry) in summedCurrents)
        {
            if (vetoedTargets.Contains(targetId)) { continue; }
            var score = MathF.Tanh(entry.Current);
            if (entry.Target.EffectiveThreshold.IsReachedBy(score))
            {
                activated.Add(new ActivatedNeuron(targetId, score, entry.LastStimulus));
            }
        }

        return [.. activated
            .OrderByDescending(static item => item.ActivationScore)
            .Take(Math.Max(1, maxFrontierWidth))];
    }
}
