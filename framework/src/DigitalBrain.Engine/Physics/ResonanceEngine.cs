using System.Runtime.InteropServices;
using DigitalBrain.Engine.State;
using DigitalBrain.Engine.Synapses;

namespace DigitalBrain.Engine.Physics;

public sealed class ResonanceEngine : IBrainEngine
{
    private const float HardInhibitionThreshold = -0.15f;
    private const float HubDampingDegree = 12f;

    private readonly BrainOptions _options;

    public ResonanceEngine(BrainOptions? options = null)
    {
        _options = options ?? new BrainOptions();
        _options.Validate();
    }

    public ReadOnlyMemory<ActivatedTarget> EvaluateStep(
        BrainState state,
        CauseId cause,
        ReadOnlySpan<ActiveImpulse> frontier,
        int hopDepth,
        int maxFrontier)
    {
        ArgumentNullException.ThrowIfNull(state);
        var field = state.GetCompiledField();
        if (field.NeuronCount == 0 || frontier.IsEmpty || maxFrontier <= 0) { return ReadOnlyMemory<ActivatedTarget>.Empty; }

        var (potentials, vetoed, signals) = (new float[field.NeuronCount], new bool[field.NeuronCount], new List<Signal>?[field.NeuronCount]);
        var eligibility = new List<(SynapseId SynapseId, int TargetIdx, float Contribution)>();
        for (var i = 0; i < frontier.Length; i++)
        {
            EvaluateImpulse(field, frontier[i], hopDepth, potentials, vetoed, signals, eligibility);
        }

        var targets = SelectTargets(field, potentials, vetoed, signals, maxFrontier);
        if (targets.Length > 0)
        {
            state.RecordStep(cause, hopDepth, MathF.Pow(_options.Learning.HopDecay, hopDepth), targets, CollectionsMarshal.AsSpan(eligibility), field);
        }

        return targets;
    }

    public IReadOnlyList<SynapseId> Learn(BrainState state, CauseId cause, Outcome outcome)
    {
        ArgumentNullException.ThrowIfNull(state);
        if (!state.TryGetTrace(cause, out var trace) || trace is null) { return []; }

        var dirty = new HashSet<SynapseId>();
        ApplyEligibilityUpdates(state, trace, outcome, dirty);
        if (_options.Learning.EnableCausalShortcuts && outcome.Valence > 0f)
        {
            CausalStdpRule.Apply(state, trace, outcome, _options.Learning, dirty);
        }

        if (dirty.Count > 0) { EnforceRowExcitatoryBudget(state, _options.Learning.RowExcitatoryBudget, dirty); }
        return [.. dirty];
    }

    private static void EvaluateImpulse(
        CsrSynapseField field,
        ActiveImpulse active,
        int hopDepth,
        float[] potentials,
        bool[] vetoed,
        List<Signal>?[] signals,
        List<(SynapseId SynapseId, int TargetIdx, float Contribution)> eligibility)
    {
        var signalName = SignalName.Of(active.Impulse.Signal);
        var edges = active.Impulse.Source is { } source
            ? (field.TryGetIndex(source, out var srcIdx) ? field.GetRow(srcIdx) : [])
            : field.ExternalEdges;
        var damping = edges.Length <= HubDampingDegree ? 1f : 1f / MathF.Sqrt(edges.Length / HubDampingDegree);

        for (var e = 0; e < edges.Length; e++)
        {
            var edge = edges[e];
            if (edge.SignalType is not null && !string.Equals(edge.SignalType, signalName, StringComparison.Ordinal)) { continue; }
            if (edge.Weight <= HardInhibitionThreshold) { vetoed[edge.TargetIndex] = true; continue; }
            var current = active.Activation * edge.Weight * damping;
            potentials[edge.TargetIndex] += current;
            if (current > 0f) { (signals[edge.TargetIndex] ??= []).Add(active.Impulse.Signal); }
            if (edge.IsPlastic) { eligibility.Add((edge.SynapseId, edge.TargetIndex, MathF.Abs(current))); }
        }

        EvaluateDynamicSynapses(field, active, hopDepth, potentials, vetoed, signals, eligibility);
    }

    private static void EvaluateDynamicSynapses(
        CsrSynapseField field,
        ActiveImpulse active,
        int hopDepth,
        float[] potentials,
        bool[] vetoed,
        List<Signal>?[] signals,
        List<(SynapseId SynapseId, int TargetIdx, float Contribution)> eligibility)
    {
        var dynamics = field.DynamicSynapses;
        for (var d = 0; d < dynamics.Length; d++)
        {
            var dyn = dynamics[d];
            if (active.Impulse.Source is { } src && !dyn.Source.Matches(src)) { continue; }
            if (active.Impulse.Source is null && dyn.Source != NeuronTarget.All) { continue; }
            EvaluateDynamicTargets(field, dyn, active, hopDepth, potentials, vetoed, signals, eligibility);
        }
    }

    private static void EvaluateDynamicTargets(
        CsrSynapseField field,
        IResonanceSynapse dyn,
        ActiveImpulse active,
        int hopDepth,
        float[] potentials,
        bool[] vetoed,
        List<Signal>?[] signals,
        List<(SynapseId SynapseId, int TargetIdx, float Contribution)> eligibility)
    {
        var neurons = field.Neurons;
        var thresholds = field.Thresholds;
        for (var t = 0; t < neurons.Length; t++)
        {
            if (!dyn.Target.Matches(neurons[t])) { continue; }
            var ctx = new ResonanceSynapseContext(active.Impulse, active.Activation, neurons[t], thresholds[t], hopDepth);
            var effect = dyn.Evaluate(in ctx);
            if (effect.Veto) { vetoed[t] = true; continue; }
            if (effect.Current == 0f) { continue; }
            potentials[t] += effect.Current;
            if (effect.Current > 0f) { (signals[t] ??= []).Add(active.Impulse.Signal); }
            if (effect.TrackLearning) { eligibility.Add((dyn.Id, t, MathF.Abs(effect.Current))); }
        }
    }

    private static ActivatedTarget[] SelectTargets(
        CsrSynapseField field, float[] potentials, bool[] vetoed, List<Signal>?[] signals, int maxFrontier)
    {
        var list = new List<ActivatedTarget>();
        var neurons = field.Neurons;
        var thresholds = field.Thresholds;
        for (var t = 0; t < neurons.Length; t++)
        {
            if (vetoed[t] || potentials[t] <= 0f || signals[t] is null || signals[t]!.Count == 0) { continue; }
            var activation = MathF.Tanh(potentials[t]);
            if (activation >= thresholds[t]) { list.Add(new ActivatedTarget(neurons[t], activation, signals[t]!.ToArray())); }
        }

        if (list.Count <= maxFrontier) { return [.. list]; }
        list.Sort(CompareActivationDescending);
        var top = list.Take(maxFrontier).ToArray();
        Array.Sort(top, CompareNeuronOrder);
        return top;
    }

    private static int CompareActivationDescending(ActivatedTarget a, ActivatedTarget b)
    {
        var cmp = b.Activation.CompareTo(a.Activation);
        return cmp != 0 ? cmp : CompareNeuronOrder(a, b);
    }

    private static int CompareNeuronOrder(ActivatedTarget a, ActivatedTarget b)
    {
        var cmp = StringComparer.Ordinal.Compare(a.NeuronId.Type, b.NeuronId.Type);
        return cmp != 0 ? cmp : StringComparer.Ordinal.Compare(a.NeuronId.Key, b.NeuronId.Key);
    }

    private void ApplyEligibilityUpdates(BrainState state, CauseTrace trace, Outcome outcome, HashSet<SynapseId> dirty)
    {
        foreach (var (synapseId, contribution) in trace.Eligibility)
        {
            if (!state.TryGetSynapse(synapseId, out var synapse) || synapse is null) { continue; }
            if (synapse is WeightedSynapse weighted)
            {
                var updated = weighted.Adapt(outcome, contribution, _options.Learning.Rate);
                if (updated != weighted) { state.PatchWeightedSynapse(updated); _ = dirty.Add(updated.Id); }
            }
            else if (synapse is IResonanceSynapse dynamicSynapse)
            {
                var updated = dynamicSynapse.Adapt(outcome, contribution, _options.Learning.Rate);
                if (!ReferenceEquals(updated, dynamicSynapse)) { state.UpsertSynapse(updated); _ = dirty.Add(updated.Id); }
            }
        }
    }

    private static void EnforceRowExcitatoryBudget(BrainState state, float budget, HashSet<SynapseId> dirty)
    {
        var bySource = new Dictionary<NeuronTarget, List<WeightedSynapse>>();
        var synapses = state.GetSynapses();
        for (var i = 0; i < synapses.Count; i++)
        {
            if (synapses[i] is not WeightedSynapse w || w.EffectiveWeight <= 0f) { continue; }
            if (!bySource.TryGetValue(w.Source, out var list)) { bySource[w.Source] = list = []; }
            list.Add(w);
        }

        foreach (var list in bySource.Values) { RescaleRowIfOverBudget(state, list, budget, dirty); }
    }

    private static void RescaleRowIfOverBudget(BrainState state, List<WeightedSynapse> row, float budget, HashSet<SynapseId> dirty)
    {
        var sum = 0f;
        for (var i = 0; i < row.Count; i++) { sum += row[i].EffectiveWeight; }
        if (sum <= budget) { return; }

        var scale = budget / sum;
        for (var i = 0; i < row.Count; i++)
        {
            var w = row[i];
            if (!w.IsPlastic) { continue; }
            var nextEffective = Math.Clamp(w.EffectiveWeight * scale, 1e-4f, 1f);
            var nextPersonal = nextEffective - w.BaseWeight;
            if (w.BaseWeight == 0f && nextPersonal == 0f) { nextPersonal = 1e-4f; }
            var updated = new WeightedSynapse(w.Id, w.Source, w.Target, w.BaseWeight, nextPersonal, w.IsPlastic, w.SignalType, w.Knowledge);
            state.PatchWeightedSynapse(updated);
            _ = dirty.Add(updated.Id);
        }
    }
}
