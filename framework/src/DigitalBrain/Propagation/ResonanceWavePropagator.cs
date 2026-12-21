using DigitalBrain.Plasticity;
using DigitalBrain.Topology;

namespace DigitalBrain.Propagation;

public sealed class DecayingMembranePotentialTracker(DecayFactor? exponentialDecayFactor = null)
{
    private readonly Lock _gate = new();
    private readonly Dictionary<NeuronId, float> _subthresholdPotentials = [];
    private readonly DecayFactor _exponentialDecayFactor = exponentialDecayFactor ?? DecayFactor.DefaultMembrane;

    public float[] PullExponentiallyDecayedPotentials(IReadOnlyList<INeuron> neurons)
    {
        ArgumentNullException.ThrowIfNull(neurons);
        var potentials = new float[neurons.Count];
        lock (_gate)
        {
            for (var i = 0; i < neurons.Count; i++)
            {
                if (_subthresholdPotentials.TryGetValue(neurons[i].Id, out var residual))
                {
                    potentials[i] = _exponentialDecayFactor.ApplyTo(residual);
                }
            }
        }

        return potentials;
    }

    public void CommitPostStepPotentials(
        IReadOnlyList<INeuron> neurons,
        ReadOnlySpan<float> integratedPotentials,
        IReadOnlySet<int> vetoedNeuronIndices)
    {
        ArgumentNullException.ThrowIfNull(neurons);
        ArgumentNullException.ThrowIfNull(vetoedNeuronIndices);
        lock (_gate)
        {
            for (var i = 0; i < neurons.Count; i++)
            {
                var isVetoed = vetoedNeuronIndices.Contains(i);
                var crossedThreshold = !isVetoed && neurons[i].Threshold.IsReachedBy(MathF.Tanh(integratedPotentials[i]));
                _subthresholdPotentials[neurons[i].Id] = isVetoed || crossedThreshold
                    ? 0f
                    : MathF.Max(0f, integratedPotentials[i]);
            }
        }
    }
}

public sealed record ActivatedNeuron(INeuron Neuron, float ActivationScore);

public sealed record WavePropagationStepResult(
    IReadOnlyList<ActivatedNeuron> ActivatedFrontier,
    IReadOnlyList<SynapseVetoed> Vetoes);

public sealed class ResonanceWavePropagator(DecayingMembranePotentialTracker? membranePotentials = null)
{
    private readonly DecayingMembranePotentialTracker _membranePotentials = membranePotentials ?? new DecayingMembranePotentialTracker();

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
        if (neurons.Count == 0) { return new WavePropagationStepResult([], []); }

        var potentials = _membranePotentials.PullExponentiallyDecayedPotentials(neurons);
        var vetoedTargets = new HashSet<int>();
        var vetoes = new List<SynapseVetoed>();

        await ConductOutgoingEdgesAsync(topology, plasticity, stimulus, hopDepth, potentials, vetoedTargets, vetoes, ct);

        var frontier = SelectActivatedFrontier(neurons, potentials, vetoedTargets, maxFrontierWidth);
        _membranePotentials.CommitPostStepPotentials(neurons, potentials, vetoedTargets);
        return new WavePropagationStepResult(frontier, vetoes);
    }

    private static async ValueTask ConductOutgoingEdgesAsync(
        MemoizedCsrSynapseTopology topology,
        ISynapsePlasticityEngine plasticity,
        SignalEnvelope stimulus,
        int hopDepth,
        float[] potentials,
        HashSet<int> vetoedTargets,
        List<SynapseVetoed> vetoes,
        CancellationToken ct)
    {
        var outgoingEdges = topology.GetOrCompileMemoizedOutgoingEdges(stimulus.Publisher).ToArray();
        foreach (var edge in outgoingEdges)
        {
            var conduction = await edge.Synapse.ConductAsync(stimulus, preSynapticActivation: 1.0f, ct);
            if (conduction.IsVeto)
            {
                _ = vetoedTargets.Add(edge.TargetNeuronIndex);
                vetoes.Add(new SynapseVetoed(
                    edge.Synapse.Id,
                    topology.Neurons[edge.TargetNeuronIndex].Id,
                    stimulus.TraceId,
                    conduction.VetoReason ?? "Vetoed"));
                continue;
            }

            if (!conduction.DidConduct) { continue; }
            potentials[edge.TargetNeuronIndex] += conduction.PostSynapticCurrent * edge.ExcitatoryRowNormalizationScale;
            plasticity.RecordCausalTraversal(stimulus.TraceId, edge.Synapse.Id, 1.0f, hopDepth);
        }
    }

    private static List<ActivatedNeuron> SelectActivatedFrontier(
        IReadOnlyList<INeuron> neurons,
        float[] potentials,
        HashSet<int> vetoedTargets,
        int maxFrontierWidth)
    {
        var activated = new List<ActivatedNeuron>();
        for (var i = 0; i < neurons.Count; i++)
        {
            if (vetoedTargets.Contains(i)) { continue; }
            var activation = MathF.Tanh(potentials[i]);
            if (neurons[i].Threshold.IsReachedBy(activation))
            {
                activated.Add(new ActivatedNeuron(neurons[i], activation));
            }
        }

        return [.. activated
            .OrderByDescending(static item => item.ActivationScore)
            .Take(Math.Max(1, maxFrontierWidth))];
    }
}
