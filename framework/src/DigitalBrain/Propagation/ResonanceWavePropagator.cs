using DigitalBrain.Information;
using DigitalBrain.Plasticity;
using DigitalBrain.Topology;

namespace DigitalBrain.Propagation;

public sealed record VetoDiagnosticRecord(
    string GuardSynapseId,
    AuthorityRing GuardRing,
    NeuronId BlockedNeuronId,
    string Reason);

public sealed record WaveStepDiagnostics(
    int HopDepth,
    IReadOnlyDictionary<NeuronId, float> PostSynapticActivations,
    IReadOnlyList<NeuronId> ActivatedFrontier,
    IReadOnlyList<VetoDiagnosticRecord> TriggeredVetoes);

public sealed record ActivatedNeuronDispatch(
    INeuron Neuron,
    float ActivationScore,
    Signal DeliveredSignal,
    ContentSlice? AttachedEvidence);

public sealed record WavePropagationStepResult(
    IReadOnlyList<ActivatedNeuronDispatch> ActivatedFrontier,
    WaveStepDiagnostics Diagnostics);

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
            var emptyDiag = new WaveStepDiagnostics(hopDepth, new Dictionary<NeuronId, float>(), [], []);
            return new WavePropagationStepResult([], emptyDiag);
        }

        var potentials = _membranePotentials.PullExponentiallyDecayedPotentials(neurons);
        var vetoedTargets = new HashSet<int>();
        var vetoRecords = new List<VetoDiagnosticRecord>();
        var deliveryOverrides = new Dictionary<int, (Signal? AdaptedSignal, ContentSlice? Evidence)>();

        await ConductOutgoingEdgesAsync(
            topology, plasticity, stimulus, hopDepth, potentials, vetoedTargets, vetoRecords, deliveryOverrides, ct);

        var frontier = SelectActivatedFrontier(neurons, stimulus, potentials, vetoedTargets, deliveryOverrides, maxFrontierWidth);
        _membranePotentials.CommitPostStepPotentials(neurons, potentials, vetoedTargets);

        var diagnostics = new WaveStepDiagnostics(
            hopDepth,
            BuildActivationSnapshot(neurons, potentials, vetoedTargets),
            [.. frontier.Select(static f => f.Neuron.Id)],
            vetoRecords);

        return new WavePropagationStepResult(frontier, diagnostics);
    }

    private static async ValueTask ConductOutgoingEdgesAsync(
        MemoizedCsrSynapseTopology topology,
        ISynapsePlasticityEngine plasticity,
        SignalEnvelope stimulus,
        int hopDepth,
        float[] potentials,
        HashSet<int> vetoedTargets,
        List<VetoDiagnosticRecord> vetoRecords,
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
                vetoRecords.Add(new VetoDiagnosticRecord(
                    edge.Synapse.Id,
                    edge.Synapse.Ring,
                    topology.Neurons[edge.TargetNeuronIndex].Id,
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

            plasticity.RecordCausalTraversal(stimulus.CorrelationTraceId, edge.Synapse.Id, 1.0f, hopDepth);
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
            if (activation < neuron.ActivationThreshold) { continue; }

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

    private static Dictionary<NeuronId, float> BuildActivationSnapshot(
        IReadOnlyList<INeuron> neurons,
        float[] potentials,
        HashSet<int> vetoedTargets)
    {
        var map = new Dictionary<NeuronId, float>(neurons.Count);
        for (var i = 0; i < neurons.Count; i++)
        {
            map[neurons[i].Id] = vetoedTargets.Contains(i) ? -1f : MathF.Tanh(potentials[i]);
        }

        return map;
    }
}
