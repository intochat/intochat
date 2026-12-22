using DigitalBrain.Engine.Synapses;

namespace DigitalBrain.Engine.Thinking;

internal static class ResonanceStepper
{
    private const float HardInhibitionThreshold = -0.15f;
    private const float HubDampingDegree = 12f;

    public static ActivatedTarget[] Evaluate(
        CsrSynapseField field,
        ReadOnlySpan<ActiveImpulse> impulses,
        int hopDepth,
        int maxFrontier,
        float hopDecay,
        HashSet<NeuronId> conceptNodes,
        Func<NeuronId, float> getThreshold,
        out List<(SynapseId SynapseId, int TargetIdx, float Contribution)> eligibility)
    {
        var count = field.Neurons.Length;
        var currents = new float[count];
        var vetoed = new bool[count];
        var signalsByTarget = new List<Signal>?[count];
        eligibility = [];
        var hopScale = MathF.Pow(hopDecay, hopDepth);

        for (var i = 0; i < impulses.Length; i++)
        {
            var active = impulses[i];
            var signalType = SignalTypes.Of(active.Impulse.Signal);
            var edges = ResolveEdges(field, active.Impulse.Source);
            var damping = edges.Length <= HubDampingDegree ? 1f : 1f / MathF.Sqrt(edges.Length / HubDampingDegree);
            ApplyCsrEdges(edges, active, signalType, damping, hopScale, currents, vetoed, signalsByTarget, eligibility);
            ApplyDynamicSynapses(field, active, hopDepth, hopScale, getThreshold, currents, vetoed, signalsByTarget, eligibility);
        }

        return SelectActivated(field, currents, vetoed, signalsByTarget, conceptNodes, getThreshold, maxFrontier);
    }

    public static void EnforceRowExcitatoryBudget(Dictionary<SynapseId, ISynapse> synapses, float budget)
    {
        var bySource = new Dictionary<NeuronTarget, List<WeightedSynapse>>();
        foreach (var synapse in synapses.Values)
        {
            if (synapse is WeightedSynapse w && w.EffectiveWeight > 0f)
            {
                if (!bySource.TryGetValue(w.Source, out var list)) { list = []; bySource[w.Source] = list; }
                list.Add(w);
            }
        }

        foreach (var list in bySource.Values)
        {
            var sum = 0f;
            for (var i = 0; i < list.Count; i++) { sum += list[i].EffectiveWeight; }
            if (sum <= budget) { continue; }
            var scale = budget / sum;
            for (var i = 0; i < list.Count; i++)
            {
                var w = list[i];
                var nextPersonal = (w.EffectiveWeight * scale) - w.BaseWeight;
                synapses[w.Id] = new WeightedSynapse(w.Id, w.Source, w.Target, w.BaseWeight, nextPersonal, w.IsPlastic, w.SignalType, w.Knowledge);
            }
        }
    }

    private static ReadOnlySpan<CsrEdge> ResolveEdges(CsrSynapseField field, NeuronId? source)
    {
        if (source is not { IsEmpty: false } id) { return field.ExternalEdges; }
        return field.NeuronIndex.TryGetValue(id, out var idx) ? field.GetOutgoing(idx) : [];
    }

    private static void ApplyCsrEdges(
        ReadOnlySpan<CsrEdge> edges,
        ActiveImpulse active,
        string signalType,
        float damping,
        float hopScale,
        float[] currents,
        bool[] vetoed,
        List<Signal>?[] signalsByTarget,
        List<(SynapseId, int, float)> eligibility)
    {
        for (var e = 0; e < edges.Length; e++)
        {
            var edge = edges[e];
            if (edge.SignalType is not null && !string.Equals(edge.SignalType, signalType, StringComparison.Ordinal)) { continue; }
            if (edge.Weight <= HardInhibitionThreshold) { vetoed[edge.TargetIndex] = true; continue; }

            var current = active.Activation * edge.Weight * damping;
            currents[edge.TargetIndex] += current;
            if (current > 0f) { (signalsByTarget[edge.TargetIndex] ??= []).Add(active.Impulse.Signal); }
            if (edge.IsPlastic) { eligibility.Add((edge.SynapseId, edge.TargetIndex, MathF.Abs(current) * hopScale)); }
        }
    }

    private static void ApplyDynamicSynapses(
        CsrSynapseField field,
        ActiveImpulse active,
        int hopDepth,
        float hopScale,
        Func<NeuronId, float> getThreshold,
        float[] currents,
        bool[] vetoed,
        List<Signal>?[] signalsByTarget,
        List<(SynapseId, int, float)> eligibility)
    {
        for (var s = 0; s < field.DynamicSynapses.Length; s++)
        {
            var synapse = field.DynamicSynapses[s];
            if (!MatchesSource(synapse.Source, active.Impulse.Source)) { continue; }
            for (var t = 0; t < field.Neurons.Length; t++)
            {
                var target = field.Neurons[t];
                if (!synapse.Target.Matches(target)) { continue; }
                var ctx = new ResonanceSynapseContext(active.Impulse, active.Activation, target, getThreshold(target), hopDepth);
                var effect = synapse.Evaluate(in ctx);
                if (effect.Veto) { vetoed[t] = true; continue; }
                if (effect.Current == 0f) { continue; }
                currents[t] += effect.Current;
                if (effect.Current > 0f) { (signalsByTarget[t] ??= []).Add(active.Impulse.Signal); }
                if (effect.TrackLearning) { eligibility.Add((synapse.Id, t, MathF.Abs(effect.Current) * hopScale)); }
            }
        }
    }

    private static ActivatedTarget[] SelectActivated(
        CsrSynapseField field,
        float[] currents,
        bool[] vetoed,
        List<Signal>?[] signalsByTarget,
        HashSet<NeuronId> conceptNodes,
        Func<NeuronId, float> getThreshold,
        int maxFrontier)
    {
        var candidates = new List<ActivatedTarget>();
        for (var i = 0; i < field.Neurons.Length; i++)
        {
            if (vetoed[i] || currents[i] <= 0f || signalsByTarget[i] is null) { continue; }
            var neuronId = field.Neurons[i];
            if (conceptNodes.Contains(neuronId)) { continue; }
            var activation = MathF.Tanh(currents[i]);
            if (activation < getThreshold(neuronId)) { continue; }
            candidates.Add(new ActivatedTarget(neuronId, activation, signalsByTarget[i]!.ToArray()));
        }

        if (candidates.Count <= maxFrontier) { return [.. candidates]; }
        return
        [
            .. candidates
                .OrderByDescending(static c => c.Activation)
                .ThenBy(static c => c.NeuronId.ToString(), StringComparer.Ordinal)
                .Take(maxFrontier)
                .OrderBy(static c => c.NeuronId.ToString(), StringComparer.Ordinal)
        ];
    }

    private static bool MatchesSource(NeuronTarget filter, NeuronId? source)
        => filter == NeuronTarget.All || (source is { IsEmpty: false } id && filter.Matches(id));
}
