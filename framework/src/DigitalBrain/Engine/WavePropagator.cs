using DigitalBrain.Dgi;
using DigitalBrain.Information;

namespace DigitalBrain.Engine;

public sealed record WokenNeuronStimulus(
    IDgiNeuron Neuron,
    float Activation,
    Signal DeliveredPayload,
    InformationSpan? AttachedEvidence);

public sealed record WavePropagationResult(
    IReadOnlyList<WokenNeuronStimulus> WokenNeurons,
    WaveStepSnapshot Snapshot);

public sealed class WavePropagator
{
    private readonly ConcurrentWorkingPotentials _workingPotentials = new();

    public async ValueTask<WavePropagationResult> PropagateStepAsync(
        CsrSynapseField field,
        ThreeFactorPlasticity plasticity,
        SignalEnvelope stimulus,
        int depth,
        int topKFrontier,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(field);
        ArgumentNullException.ThrowIfNull(plasticity);
        ArgumentNullException.ThrowIfNull(stimulus);

        var count = field.Neurons.Count;
        if (count == 0)
        {
            var emptySnap = new WaveStepSnapshot(depth, new Dictionary<NeuronId, float>(), [], []);
            return new WavePropagationResult([], emptySnap);
        }

        var currents = _workingPotentials.PullDecayed(field.Neurons, decay: 0.55f);
        var hardVetoedTargets = new HashSet<int>();
        var vetoes = new List<WaveVetoDiagnostic>();
        var overrides = new Dictionary<int, (Signal? Payload, InformationSpan? Evidence)>();

        await AccumulateCurrentsAsync(field, plasticity, stimulus, depth, currents, hardVetoedTargets, vetoes, overrides, ct);

        var woken = SelectWokenFrontier(field, stimulus, currents, hardVetoedTargets, overrides, topKFrontier);
        _workingPotentials.Save(field.Neurons, currents, hardVetoedTargets);

        var activationMap = BuildActivationDictionary(field.Neurons, currents, hardVetoedTargets);
        var snapshot = new WaveStepSnapshot(depth, activationMap, woken.Select(w => w.Neuron.Id).ToArray(), vetoes);
        return new WavePropagationResult(woken, snapshot);
    }

    private static async ValueTask AccumulateCurrentsAsync(
        CsrSynapseField field,
        ThreeFactorPlasticity plasticity,
        SignalEnvelope stimulus,
        int depth,
        float[] currents,
        HashSet<int> hardVetoedTargets,
        List<WaveVetoDiagnostic> vetoes,
        Dictionary<int, (Signal? Payload, InformationSpan? Evidence)> overrides,
        CancellationToken ct)
    {
        if (!field.TryGetNeuronIndex(stimulus.Publisher, out var srcIndex)) { return; }

        var edges = field.OutgoingEdges(srcIndex, stimulus.Payload).ToArray();
        foreach (var edge in edges)
        {
            if (!MatchesSignalFilter(edge.Synapse, field.Neurons[srcIndex], stimulus.Payload)) { continue; }

            var cond = await edge.Synapse.EvaluateAsync(stimulus, preActivation: 1.0f, ct);
            if (cond.HardVetoTriggered && CanVeto(edge.Synapse.Ring, stimulus.Ring))
            {
                _ = hardVetoedTargets.Add(edge.TargetIndex);
                vetoes.Add(new WaveVetoDiagnostic(
                    edge.Synapse.Id,
                    edge.Synapse.Ring,
                    field.Neurons[edge.TargetIndex].Id,
                    cond.VetoReason ?? "HardVeto"));
                continue;
            }

            if (!cond.Allowed) { continue; }
            if (edge.Synapse.Polarity == SynapsePolarity.Inhibitory && !CanInhibit(edge.Synapse.Ring, field.Neurons[edge.TargetIndex]))
            {
                continue;
            }

            var scaledCurrent = cond.PostCurrent * edge.NormalizedRowScale;
            currents[edge.TargetIndex] += scaledCurrent;
            if (cond.TransformedPayload is not null || cond.AttachedEvidence is not null)
            {
                overrides[edge.TargetIndex] = (cond.TransformedPayload, cond.AttachedEvidence);
            }

            plasticity.RecordTraversal(stimulus.TraceId, edge.Synapse.Id, 1.0f, scaledCurrent, depth);
        }
    }

    private static bool MatchesSignalFilter(IDgiSynapse synapse, IDgiNeuron source, Signal payload)
        => synapse.From.Matches(source, payload);

    private static bool CanVeto(AuthorityRing guardRing, AuthorityRing stimulusRing)
        => guardRing <= AuthorityRing.OwnerTrusted || guardRing <= stimulusRing;

    private static bool CanInhibit(AuthorityRing synapseRing, IDgiNeuron target)
        => !(synapseRing == AuthorityRing.ImportedPack && target.Id.Brain.IsSystem);

    private static List<WokenNeuronStimulus> SelectWokenFrontier(
        CsrSynapseField field,
        SignalEnvelope stimulus,
        float[] currents,
        HashSet<int> hardVetoedTargets,
        Dictionary<int, (Signal? Payload, InformationSpan? Evidence)> overrides,
        int topKFrontier)
    {
        var candidates = new List<WokenNeuronStimulus>();
        for (var idx = 0; idx < field.Neurons.Count; idx++)
        {
            if (hardVetoedTargets.Contains(idx)) { continue; }
            var neuron = field.Neurons[idx];
            var activation = MathF.Tanh(currents[idx]);
            if (activation < neuron.ActivationThreshold) { continue; }

            overrides.TryGetValue(idx, out var custom);
            candidates.Add(new WokenNeuronStimulus(
                neuron,
                activation,
                custom.Payload ?? stimulus.Payload,
                custom.Evidence ?? stimulus.Information));
        }

        return candidates
            .OrderByDescending(c => c.Activation)
            .Take(Math.Max(1, topKFrontier))
            .ToList();
    }

    private static Dictionary<NeuronId, float> BuildActivationDictionary(
        IReadOnlyList<IDgiNeuron> neurons,
        float[] currents,
        HashSet<int> hardVetoedTargets)
    {
        var dict = new Dictionary<NeuronId, float>(neurons.Count);
        for (var i = 0; i < neurons.Count; i++)
        {
            dict[neurons[i].Id] = hardVetoedTargets.Contains(i) ? -1f : MathF.Tanh(currents[i]);
        }

        return dict;
    }

    private sealed class ConcurrentWorkingPotentials
    {
        private readonly Lock _gate = new();
        private readonly Dictionary<NeuronId, float> _residual = [];

        public float[] PullDecayed(IReadOnlyList<IDgiNeuron> neurons, float decay)
        {
            var arr = new float[neurons.Count];
            lock (_gate)
            {
                for (var i = 0; i < neurons.Count; i++)
                {
                    if (_residual.TryGetValue(neurons[i].Id, out var prev))
                    {
                        arr[i] = prev * decay;
                    }
                }
            }

            return arr;
        }

        public void Save(IReadOnlyList<IDgiNeuron> neurons, float[] currents, HashSet<int> hardVetoed)
        {
            lock (_gate)
            {
                for (var i = 0; i < neurons.Count; i++)
                {
                    var fired = !hardVetoed.Contains(i) && MathF.Tanh(currents[i]) >= neurons[i].ActivationThreshold;
                    _residual[neurons[i].Id] = fired || hardVetoed.Contains(i) ? 0f : MathF.Max(0f, currents[i]);
                }
            }
        }
    }
}
