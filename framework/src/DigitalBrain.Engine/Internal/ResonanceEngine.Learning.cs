namespace DigitalBrain.Engine;

internal sealed partial class ResonanceEngine
{
    public IReadOnlyList<ISynapse> Learn(BrainState state, CauseId cause, Outcome outcome)
    {
        if (!state.TryGetTrace(cause, out var trace) || trace is null) { return []; }

        var dirty = new HashSet<SynapseId>();
        ApplyEligibilityUpdates(state, trace, outcome, dirty);
        if (_options.Learning.EnableCausalShortcuts && outcome.Valence > 0f)
        {
            CausalStdpRule.Apply(state, trace, outcome, _options.Learning, dirty);
        }

        if (dirty.Count > 0) { EnforceRowExcitatoryBudget(state, _options.Learning.RowExcitatoryBudget, dirty); }
        return ResolveDirtySynapses(state, dirty);
    }

    private void ApplyEligibilityUpdates(BrainState state, CauseTrace trace, Outcome outcome, HashSet<SynapseId> dirty)
    {
        foreach (var (synapseId, eligibility) in trace.Eligibility)
        {
            if (!state.TryGetSynapse(synapseId, out var synapse) || synapse is null) { continue; }
            if (synapse is WeightedSynapse weighted)
            {
                var updated = weighted.Adapt(outcome, eligibility, _options.Learning.Rate);
                if (updated != weighted) { state.PatchWeightedSynapse(updated); _ = dirty.Add(updated.Id); }
            }
            else if (synapse is IResonanceSynapse dynamicSynapse)
            {
                var updated = dynamicSynapse.Adapt(outcome, eligibility, _options.Learning.Rate);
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
            if (synapses[i] is not WeightedSynapse w || !w.IsPlastic || w.EffectiveWeight <= 0f) { continue; }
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
            var nextEffective = Math.Clamp(w.EffectiveWeight * scale, 0f, 1f);
            var updated = new WeightedSynapse(w.Id, w.Source, w.Target, w.BaseWeight, nextEffective - w.BaseWeight, w.IsPlastic, w.SignalType, w.Knowledge);
            state.PatchWeightedSynapse(updated);
            _ = dirty.Add(updated.Id);
        }
    }

    private static List<ISynapse> ResolveDirtySynapses(BrainState state, HashSet<SynapseId> dirty)
    {
        if (dirty.Count == 0) { return []; }
        var changed = new List<ISynapse>(dirty.Count);
        foreach (var id in dirty)
        {
            if (state.TryGetSynapse(id, out var synapse) && synapse is not null) { changed.Add(synapse); }
        }

        return changed;
    }
}
