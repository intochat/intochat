using System.Buffers;
using System.Runtime.InteropServices;

namespace DigitalBrain.Engine;

internal sealed partial class ResonanceEngine
{
    private const float HardInhibitionThreshold = -0.15f;
    private const int HubDampingDegree = 12;

    private readonly BrainOptions _options;

    public ResonanceEngine(BrainOptions options)
    {
        _options = options;
    }

    public ReadOnlyMemory<ActivatedTarget> EvaluateStep(
        BrainState state, CauseId cause, ReadOnlySpan<ActiveImpulse> frontier, int hopDepth, int maxFrontier)
    {
        var field = state.GetCompiledField();
        var count = field.NeuronCount;
        if (count == 0 || frontier.IsEmpty || maxFrontier <= 0) { return ReadOnlyMemory<ActivatedTarget>.Empty; }

        var potentials = ArrayPool<float>.Shared.Rent(count);
        var myelinated = ArrayPool<bool>.Shared.Rent(count);
        var vetoed = ArrayPool<bool>.Shared.Rent(count);
        Array.Clear(potentials, 0, count);
        Array.Clear(myelinated, 0, count);
        Array.Clear(vetoed, 0, count);
        try
        {
            return EvaluateStepCore(state, field, cause, frontier, hopDepth, maxFrontier, potentials, myelinated, vetoed);
        }
        finally
        {
            ArrayPool<float>.Shared.Return(potentials);
            ArrayPool<bool>.Shared.Return(myelinated);
            ArrayPool<bool>.Shared.Return(vetoed);
        }
    }

    private ActivatedTarget[] EvaluateStepCore(
        BrainState state, CsrSynapseField field, CauseId cause, ReadOnlySpan<ActiveImpulse> frontier,
        int hopDepth, int maxFrontier, float[] potentials, bool[] myelinated, bool[] vetoed)
    {
        var signals = new List<Signal>?[field.NeuronCount];
        var eligibility = new List<(SynapseId SynapseId, int TargetIdx, float PreDrive)>();
        for (var i = 0; i < frontier.Length; i++)
        {
            EvaluateImpulse(field, frontier[i], hopDepth, potentials, myelinated, vetoed, signals, eligibility);
        }

        var targets = SelectTargets(field, potentials, myelinated, vetoed, signals, maxFrontier);
        if (targets.Length > 0)
        {
            state.RecordStep(cause, hopDepth, MathF.Pow(_options.Learning.HopDecay, hopDepth), targets, CollectionsMarshal.AsSpan(eligibility), field);
        }

        return targets;
    }

    private static void EvaluateImpulse(
        CsrSynapseField field, ActiveImpulse active, int hopDepth,
        float[] potentials, bool[] myelinated, bool[] vetoed, List<Signal>?[] signals,
        List<(SynapseId SynapseId, int TargetIdx, float PreDrive)> eligibility)
    {
        var signalName = SignalName.Of(active.Impulse.Signal);
        var edges = active.Impulse.Source is { } source
            ? (field.TryGetIndex(source, out var srcIdx) ? field.GetRow(srcIdx) : [])
            : field.ExternalEdges;
        var damping = ComputePlasticDamping(edges, signalName);

        for (var e = 0; e < edges.Length; e++)
        {
            var edge = edges[e];
            if (edge.SignalType is not null && !string.Equals(edge.SignalType, signalName, StringComparison.Ordinal)) { continue; }
            ApplyEdge(edge, active, damping, potentials, myelinated, vetoed, signals, eligibility);
        }

        EvaluateDynamicSynapses(field, active, hopDepth, potentials, vetoed, signals, eligibility);
    }

    private static float ComputePlasticDamping(ReadOnlySpan<CsrEdge> edges, string signalName)
    {
        var plasticExcDegree = 0;
        for (var e = 0; e < edges.Length; e++)
        {
            var edge = edges[e];
            if (edge.IsPlastic && edge.Weight > 0f
                && (edge.SignalType is null || string.Equals(edge.SignalType, signalName, StringComparison.Ordinal)))
            {
                plasticExcDegree++;
            }
        }

        return plasticExcDegree <= HubDampingDegree ? 1f : 1f / MathF.Sqrt(plasticExcDegree / (float)HubDampingDegree);
    }

    private static void ApplyEdge(
        CsrEdge edge, ActiveImpulse active, float damping, float[] potentials, bool[] myelinated, bool[] vetoed,
        List<Signal>?[] signals, List<(SynapseId SynapseId, int TargetIdx, float PreDrive)> eligibility)
    {
        if (edge.Weight < 0f)
        {
            var inhCurrent = active.Activation * edge.Weight;
            if (inhCurrent <= HardInhibitionThreshold) { vetoed[edge.TargetIndex] = true; }
            else { potentials[edge.TargetIndex] += inhCurrent; }
            if (edge.IsPlastic) { eligibility.Add((edge.SynapseId, edge.TargetIndex, active.Activation)); }
            return;
        }

        if (!edge.IsPlastic && edge.Weight > 0f)
        {
            myelinated[edge.TargetIndex] = true;
            (signals[edge.TargetIndex] ??= []).Add(active.Impulse.Signal);
            return;
        }

        if (!edge.IsPlastic) { return; }
        if (edge.Weight > 0f)
        {
            potentials[edge.TargetIndex] += active.Activation * edge.Weight * damping;
            (signals[edge.TargetIndex] ??= []).Add(active.Impulse.Signal);
        }

        eligibility.Add((edge.SynapseId, edge.TargetIndex, active.Activation * damping));
    }

    private static void EvaluateDynamicSynapses(
        CsrSynapseField field, ActiveImpulse active, int hopDepth, float[] potentials, bool[] vetoed,
        List<Signal>?[] signals, List<(SynapseId SynapseId, int TargetIdx, float PreDrive)> eligibility)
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
        CsrSynapseField field, IResonanceSynapse dyn, ActiveImpulse active, int hopDepth, float[] potentials,
        bool[] vetoed, List<Signal>?[] signals, List<(SynapseId SynapseId, int TargetIdx, float PreDrive)> eligibility)
    {
        var neurons = field.Neurons;
        var thresholds = field.Thresholds;
        for (var t = 0; t < neurons.Length; t++)
        {
            if (!dyn.Target.Matches(neurons[t])) { continue; }
            var ctx = new ResonanceSynapseContext(active.Impulse, active.Activation, neurons[t], thresholds[t], hopDepth);
            var effect = dyn.Evaluate(in ctx);
            if (effect.Veto || effect.Current <= HardInhibitionThreshold) { vetoed[t] = true; continue; }
            if (effect.Current != 0f) { potentials[t] += effect.Current; }
            if (effect.Current > 0f) { (signals[t] ??= []).Add(active.Impulse.Signal); }
            if (effect.TrackLearning) { eligibility.Add((dyn.Id, t, active.Activation)); }
        }
    }

    private static ActivatedTarget[] SelectTargets(
        CsrSynapseField field, float[] potentials, bool[] myelinated, bool[] vetoed, List<Signal>?[] signals, int maxFrontier)
    {
        var list = new List<ActivatedTarget>();
        var neurons = field.Neurons;
        var thresholds = field.Thresholds;
        for (var t = 0; t < neurons.Length; t++)
        {
            if (vetoed[t] || signals[t] is null || signals[t]!.Count == 0) { continue; }
            if (myelinated[t]) { list.Add(new ActivatedTarget(neurons[t], 1f, signals[t]!.ToArray())); continue; }
            if (potentials[t] <= 0f) { continue; }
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
}
