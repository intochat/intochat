using DigitalBrain.Information;
using DigitalBrain.Plasticity;
using DigitalBrain.Topology;

namespace DigitalBrain.Propagation;

public sealed record ActivatedNeuronDispatch(
    INeuron Neuron,
    float ActivationScore,
    Signal DeliveredSignal,
    ContentSlice? AttachedEvidence);

public sealed record WavePropagationStepResult(
    IReadOnlyList<ActivatedNeuronDispatch> ActivatedFrontier,
    IReadOnlyList<SynapseVetoTriggered> TriggeredVetoEvents);

public sealed class ResonanceWavePropagator
{
    private readonly DecayingMembranePotentialTracker _membranePotentials;

    public ResonanceWavePropagator(DecayingMembranePotentialTracker? membranePotentials = null)
    {
        _membranePotentials = membranePotentials ?? new DecayingMembranePotentialTracker();
    }

    public async ValueTask<WavePropagationStepResult> ExecuteSingleHopAsync(
        MemoizedCsrSynapseTopology topology,
        ISynapsePlasticityEngine plasticity,
        SignalEnvelope stimulus,
        int hopDepth,
        int maxFrontierWidth,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(topology);
        ArgumentNullException.ThrowIfNull(plasticity);
        ArgumentNullException.ThrowIfNull(stimulus);

        var neurons = topology.Neurons;
        if (neurons.Count == 0)
        {
            return new WavePropagationStepResult([], []);
        }

        var potentials = _membranePotentials.PullExponentiallyDecayedPotentials(neurons);
        var vetoedTargets = new HashSet<int>();
        var vetoEvents = new List<SynapseVetoTriggered>();
        var deliveryOverrides = new Dictionary<int, (Signal? AdaptedSignal, ContentSlice? Evidence)>();

        await ConductOutgoingEdgesAsync(
            topology, plasticity, stimulus, hopDepth, potentials, vetoedTargets, vetoEvents, deliveryOverrides, ct);

        var frontier = SelectActivatedFrontier(neurons, stimulus, potentials, vetoedTargets, deliveryOverrides, maxFrontierWidth);
        _membranePotentials.CommitPostStepPotentials(neurons, potentials, vetoedTargets);
        return new WavePropagationStepResult(frontier, vetoEvents);
    }

    private static async ValueTask ConductOutgoingEdgesAsync(
        MemoizedCsrSynapseTopology topology,
        ISynapsePlasticityEngine plasticity,
        SignalEnvelope stimulus,
        int hopDepth,
        float[] potentials,
        HashSet<int> vetoedTargets,
        List<SynapseVetoTriggered> vetoEvents,
        Dictionary<int, (Signal? AdaptedSignal, ContentSlice? Evidence)> deliveryOverrides,
        CancellationToken ct)
    {
        var outgoingEdges = topology.GetOrCompileMemoizedOutgoingEdges(stimulus.Publisher).ToArray();
        foreach (var edge in outgoingEdges)
        {
            var conduction = await edge.Synapse.ConductAsync(stimulus, preSynapticActivation: 1.0f, ct);
            if (conduction.IsHardVeto && edge.Synapse.Ring.CanVetoStimulusFrom(stimulus.Ring))
            {
                _ = vetoedTargets.Add(edge.TargetNeuronIndex);
                vetoEvents.Add(new SynapseVetoTriggered(
                    edge.Synapse.Id,
                    edge.Synapse.Ring,
                    topology.Neurons[edge.TargetNeuronIndex].Id,
                    stimulus.TraceId,
                    conduction.VetoReason ?? "HardVeto"));
                continue;
            }

            if (!conduction.DidConduct) { continue; }
            var targetNeuron = topology.Neurons[edge.TargetNeuronIndex];
            if (!edge.Synapse.IsExcitatory && !edge.Synapse.Ring.CanInhibitNeuronIn(targetNeuron.Id.Brain))
            {
                continue;
            }

            potentials[edge.TargetNeuronIndex] += conduction.PostSynapticCurrent * edge.ExcitatoryRowNormalizationScale;
            if (conduction.AdaptedPayload is not null || conduction.AttachedEvidence is not null)
            {
                deliveryOverrides[edge.TargetNeuronIndex] = (conduction.AdaptedPayload, conduction.AttachedEvidence);
            }

            plasticity.RecordCausalTraversal(stimulus.TraceId, edge.Synapse.Id, 1.0f, hopDepth);
        }
    }

    private static List<ActivatedNeuronDispatch> SelectActivatedFrontier(
        IReadOnlyList<INeuron> neurons,
        SignalEnvelope stimulus,
        float[] potentials,
        HashSet<int> vetoedTargets,
        Dictionary<int, (Signal? AdaptedSignal, ContentSlice? Evidence)> deliveryOverrides,
        int maxFrontierWidth)
    {
        var activated = new List<ActivatedNeuronDispatch>();
        for (var i = 0; i < neurons.Count; i++)
        {
            if (vetoedTargets.Contains(i)) { continue; }
            var neuron = neurons[i];
            var activation = MathF.Tanh(potentials[i]);
            if (!neuron.Threshold.IsReachedBy(activation)) { continue; }

            _ = deliveryOverrides.TryGetValue(i, out var custom);
            activated.Add(new ActivatedNeuronDispatch(
                neuron,
                activation,
                custom.AdaptedSignal ?? stimulus.Payload,
                custom.Evidence ?? stimulus.AttachedContent));
        }

        return [.. activated
            .OrderByDescending(static item => item.ActivationScore)
            .Take(Math.Max(1, maxFrontierWidth))];
    }
}
