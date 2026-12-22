using DigitalBrain.Engine.State;
using DigitalBrain.Engine.Synapses;

namespace DigitalBrain.Engine.Physics;

internal static class CausalStdpRule
{
    public static void Apply(
        BrainState state,
        CauseTrace trace,
        Outcome outcome,
        LearningOptions learning,
        HashSet<SynapseId> dirty)
    {
        var activations = trace.Activations;
        for (var i = 0; i < activations.Count; i++)
        {
            var u = activations[i];
            if (u.EmittedSignalTypes.Count == 0) { continue; }
            for (var j = i + 1; j < activations.Count; j++)
            {
                var v = activations[j];
                var deltaHop = v.HopDepth - u.HopDepth;
                if (deltaHop < 2 || deltaHop > learning.ShortcutWindow || u.NeuronId == v.NeuronId) { continue; }
                ProcessPair(state, activations, u, v, deltaHop, outcome, learning, dirty);
            }
        }
    }

    private static void ProcessPair(
        BrainState state,
        List<CausalHopActivation> activations,
        CausalHopActivation u,
        CausalHopActivation v,
        int deltaHop,
        Outcome outcome,
        LearningOptions learning,
        HashSet<SynapseId> dirty)
    {
        var stdpDelta = learning.Rate * learning.ShortcutGain * outcome.Valence
            * u.Activation * v.Activation * MathF.Pow(learning.HopDecay, deltaHop - 1);
        if (!float.IsFinite(stdpDelta) || stdpDelta <= 0f) { return; }

        foreach (var emittedType in u.EmittedSignalTypes)
        {
            if (!state.HasObservedAcceptance(v.NeuronId, emittedType)) { continue; }
            var shortcut = UpsertShortcut(state, u.NeuronId, v.NeuronId, emittedType, stdpDelta, dirty);
            if (shortcut.EffectiveWeight >= learning.ShortcutThreshold && learning.DetourDecayMultiplier > 0f)
            {
                DecayDetours(state, activations, u, v, stdpDelta * learning.DetourDecayMultiplier, dirty);
            }
        }
    }

    private static WeightedSynapse UpsertShortcut(
        BrainState state,
        NeuronId u,
        NeuronId v,
        string signalType,
        float stdpDelta,
        HashSet<SynapseId> dirty)
    {
        var shortcutId = new SynapseId($"stdp:{u.Type}:{u.Key}->{v.Type}:{v.Key}:{signalType}");
        if (state.TryGetSynapse(shortcutId, out var existing) && existing is WeightedSynapse w)
        {
            var nextEffective = Math.Clamp(w.EffectiveWeight + stdpDelta, -1f, 1f);
            var updated = new WeightedSynapse(shortcutId, w.Source, w.Target, w.BaseWeight, nextEffective - w.BaseWeight, true, w.SignalType, w.Knowledge);
            state.PatchWeightedSynapse(updated);
            _ = dirty.Add(shortcutId);
            return updated;
        }

        var created = new WeightedSynapse(shortcutId, (NeuronTarget)u, (NeuronTarget)v, 0f, Math.Clamp(stdpDelta, 1e-4f, 1f), isPlastic: true, signalType: signalType);
        state.UpsertSynapse(created);
        _ = dirty.Add(shortcutId);
        return created;
    }

    private static void DecayDetours(
        BrainState state,
        List<CausalHopActivation> activations,
        CausalHopActivation u,
        CausalHopActivation v,
        float decayAmount,
        HashSet<SynapseId> dirty)
    {
        var intermediates = CollectIntermediates(activations, u.HopDepth, v.HopDepth);
        if (intermediates.Count == 0) { return; }

        var synapses = state.GetSynapses();
        for (var i = 0; i < synapses.Count; i++)
        {
            if (synapses[i] is not WeightedSynapse w || !w.IsPlastic || w.EffectiveWeight <= 0f) { continue; }
            if (!w.Source.Matches(u.NeuronId) || !MatchesAny(w.Target, intermediates)) { continue; }

            var nextEffective = MathF.Max(1e-4f, w.EffectiveWeight - decayAmount);
            var nextPersonal = nextEffective - w.BaseWeight;
            if (w.BaseWeight == 0f && nextPersonal == 0f) { nextPersonal = 1e-4f; }
            var updated = new WeightedSynapse(
                w.Id, w.Source, w.Target, w.BaseWeight, nextPersonal, w.IsPlastic, w.SignalType, w.Knowledge);
            state.PatchWeightedSynapse(updated);
            _ = dirty.Add(updated.Id);
        }
    }

    private static HashSet<NeuronId> CollectIntermediates(
        List<CausalHopActivation> activations,
        int minHop,
        int maxHop)
    {
        var set = new HashSet<NeuronId>();
        for (var i = 0; i < activations.Count; i++)
        {
            var act = activations[i];
            if (act.HopDepth > minHop && act.HopDepth < maxHop) { _ = set.Add(act.NeuronId); }
        }

        return set;
    }

    private static bool MatchesAny(NeuronTarget target, HashSet<NeuronId> neurons)
    {
        foreach (var n in neurons)
        {
            if (target.Matches(n)) { return true; }
        }

        return false;
    }
}
