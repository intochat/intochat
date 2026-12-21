using DigitalBrain.Configuration;
using DigitalBrain.Neurons;
using DigitalBrain.Plasticity;
using DigitalBrain.Topology;
using Microsoft.Extensions.Options;

namespace DigitalBrain.Propagation;

public sealed class MembranePotentials
{
    private readonly Lock _gate = new();
    private readonly Dictionary<NeuronId, (float Potential, DateTimeOffset UpdatedAt)> _entries = [];
    private readonly TimeProvider _timeProvider;
    private readonly double _halfLifeSeconds;

    public MembranePotentials(TimeProvider timeProvider, TimeSpan halfLife)
    {
        ArgumentNullException.ThrowIfNull(timeProvider);
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(halfLife, TimeSpan.Zero);
        _timeProvider = timeProvider;
        _halfLifeSeconds = halfLife.TotalSeconds;
    }

    public IReadOnlyList<ActivatedNeuron> IntegrateAndSelectFrontier(
        IReadOnlyList<NeuronDescriptor> neurons,
        ReadOnlySpan<float> deltaCurrents,
        IReadOnlySet<int> vetoedIndices,
        int maxFrontierWidth)
    {
        ArgumentNullException.ThrowIfNull(neurons);
        ArgumentNullException.ThrowIfNull(vetoedIndices);

        var now = _timeProvider.GetUtcNow();
        lock (_gate)
        {
            var candidates = AccumulateThresholdCandidates(neurons, deltaCurrents, vetoedIndices, now);
            return CommitSelectedFrontier(candidates, maxFrontierWidth, now);
        }
    }

    private List<(int Index, NeuronDescriptor Neuron, float Potential, float Activation)> AccumulateThresholdCandidates(
        IReadOnlyList<NeuronDescriptor> neurons,
        ReadOnlySpan<float> deltaCurrents,
        IReadOnlySet<int> vetoedIndices,
        DateTimeOffset now)
    {
        var candidates = new List<(int Index, NeuronDescriptor Neuron, float Potential, float Activation)>();
        for (var i = 0; i < neurons.Count; i++)
        {
            var neuron = neurons[i];
            if (vetoedIndices.Contains(i)) { _ = _entries.Remove(neuron.Id); continue; }
            var delta = deltaCurrents[i];
            var hasExisting = _entries.TryGetValue(neuron.Id, out var existing);
            if (!hasExisting && MathF.Abs(delta) <= 1e-6f) { continue; }

            var integrated = (hasExisting ? DecayToNow(existing.Potential, existing.UpdatedAt, now) : 0f) + delta;
            var activation = MathF.Tanh(integrated);
            if (neuron.EffectiveThreshold.IsReachedBy(activation)) { candidates.Add((i, neuron, integrated, activation)); }
            else if (integrated > 1e-5f) { _entries[neuron.Id] = (integrated, now); }
            else { _ = _entries.Remove(neuron.Id); }
        }

        return candidates;
    }

    private List<ActivatedNeuron> CommitSelectedFrontier(
        List<(int Index, NeuronDescriptor Neuron, float Potential, float Activation)> candidates,
        int maxFrontierWidth,
        DateTimeOffset now)
    {
        var selected = candidates
            .OrderByDescending(static c => c.Activation)
            .Take(Math.Max(1, maxFrontierWidth))
            .ToArray();

        var selectedIndices = new HashSet<int>(selected.Select(static s => s.Index));
        foreach (var candidate in candidates)
        {
            if (selectedIndices.Contains(candidate.Index)) { _ = _entries.Remove(candidate.Neuron.Id); }
            else { _entries[candidate.Neuron.Id] = (candidate.Potential, now); }
        }

        return [.. selected.Select(static s => new ActivatedNeuron(s.Neuron.Id, s.Activation))];
    }

    private float DecayToNow(float potential, DateTimeOffset lastUpdated, DateTimeOffset now)
    {
        var elapsedSeconds = Math.Max(0.0, (now - lastUpdated).TotalSeconds);
        if (elapsedSeconds <= 0.0) { return potential; }
        var factor = Math.Pow(0.5, elapsedSeconds / _halfLifeSeconds);
        return (float)(potential * factor);
    }
}

public readonly record struct ActivatedNeuron(NeuronId NeuronId, float ActivationScore);

public sealed record PropagationStepResult(
    IReadOnlyList<ActivatedNeuron> ActivatedFrontier,
    IReadOnlyList<SynapseVetoed> Vetoes);

public interface ISignalPropagator
{
    ValueTask<PropagationStepResult> StepAsync(
        INeuronRuntime neuronRuntime,
        ISynapseGraph synapseGraph,
        ISynapsePlasticity plasticity,
        SignalEnvelope stimulus,
        float preSynapticActivation,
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
    private readonly MembranePotentials _membranePotentials;

    public SignalPropagator(IOptions<BrainOptions>? options = null, TimeProvider? timeProvider = null)
    {
        var validated = BrainDomainOptionsValidator.FreezeOrThrow(options?.Value ?? new BrainOptions());
        _membranePotentials = new MembranePotentials(timeProvider ?? TimeProvider.System, validated.MembraneHalfLife);
    }

    public SignalPropagator(MembranePotentials membranePotentials)
    {
        ArgumentNullException.ThrowIfNull(membranePotentials);
        _membranePotentials = membranePotentials;
    }

    public async ValueTask<PropagationStepResult> StepAsync(
        INeuronRuntime neuronRuntime,
        ISynapseGraph synapseGraph,
        ISynapsePlasticity plasticity,
        SignalEnvelope stimulus,
        float preSynapticActivation,
        int hopDepth,
        int maxFrontierWidth,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(neuronRuntime);
        ArgumentNullException.ThrowIfNull(synapseGraph);
        ArgumentNullException.ThrowIfNull(plasticity);
        ArgumentNullException.ThrowIfNull(stimulus);

        var snapshot = synapseGraph.GetCompiledSnapshot(neuronRuntime);
        var neurons = snapshot.Neurons;
        if (neurons.Count == 0) { return new PropagationStepResult([], []); }

        var deltaCurrents = new float[neurons.Count];
        var vetoedIndices = new HashSet<int>();
        var vetoes = new List<SynapseVetoed>();

        var outgoingEdges = snapshot.GetOutgoingEdges(stimulus.Publisher);
        for (var i = 0; i < outgoingEdges.Length; i++)
        {
            var edge = outgoingEdges.Span[i];
            var conduction = await edge.Synapse.ConductAsync(stimulus, preSynapticActivation, ct);
            if (conduction.IsVeto)
            {
                _ = vetoedIndices.Add(edge.TargetNeuronIndex);
                vetoes.Add(new SynapseVetoed(
                    edge.Synapse.Id,
                    neurons[edge.TargetNeuronIndex].Id,
                    stimulus.TraceId,
                    conduction.VetoReason ?? "Vetoed"));
                continue;
            }

            if (!conduction.DidConduct) { continue; }
            deltaCurrents[edge.TargetNeuronIndex] += conduction.PostSynapticCurrent * edge.ExcitatoryRowNormalizationScale;
            plasticity.RecordCausalTraversal(stimulus.TraceId, edge.Synapse.Id, preSynapticActivation, hopDepth);
        }

        var frontier = _membranePotentials.IntegrateAndSelectFrontier(neurons, deltaCurrents, vetoedIndices, maxFrontierWidth);
        return new PropagationStepResult(frontier, vetoes);
    }

    public async ValueTask<SynapseVetoed?> CheckSubscriberVetoAsync(
        INeuronRuntime neuronRuntime,
        ISynapseGraph synapseGraph,
        SignalEnvelope stimulus,
        NeuronDescriptor subscriber,
        CancellationToken ct = default)
    {
        var snapshot = synapseGraph.GetCompiledSnapshot(neuronRuntime);
        var candidateVetoes = snapshot.FindVetoSynapsesMatching(stimulus.Publisher, subscriber);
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
}
