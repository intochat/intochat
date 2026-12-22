namespace DigitalBrain.Engine;

public static class KnowledgeMerger
{
    public static KnowledgeMergeReport Merge(
        IReadOnlyList<ISynapse> currentSynapses,
        IReadOnlyList<WeightedSynapse> incomingSynapses,
        IReadOnlySet<NeuronId>? mountedNeurons = null,
        float conflictThreshold = 0.25f,
        MergeResolutionPolicy policy = MergeResolutionPolicy.PreferPersonalDelta)
    {
        ArgumentNullException.ThrowIfNull(currentSynapses);
        ArgumentNullException.ThrowIfNull(incomingSynapses);
        if (!float.IsFinite(conflictThreshold) || conflictThreshold <= 0f) { throw new ArgumentOutOfRangeException(nameof(conflictThreshold)); }

        var (byId, byRoute, merged, preserved) = IndexCurrentSynapses(currentSynapses);
        var (unsatisfied, added, rebased, conflicts) = (new List<WeightedSynapse>(), new List<WeightedSynapse>(), new List<WeightedSynapse>(), new List<SynapseConflict>());
        foreach (var incoming in incomingSynapses.OrderBy(static s => s.Id.Value, StringComparer.Ordinal))
        {
            if (mountedNeurons is not null && !MatchesAnyMounted(incoming.Target, mountedNeurons)) { unsatisfied.Add(incoming); continue; }
            if (!TryFindExisting(incoming, byId, byRoute, out var matches)) { added.Add(incoming); merged[incoming.Id] = incoming; continue; }
            foreach (var current in matches)
            {
                ProcessMatch(current, incoming, conflictThreshold, policy, rebased, conflicts, merged);
            }
        }

        var orderedWeighted = merged.Values.OrderBy(static s => s.Id.Value, StringComparer.Ordinal).ToArray();
        List<ISynapse> allPreserved = [.. preserved.OrderBy(static s => s.Id.Value, StringComparer.Ordinal), .. orderedWeighted];
        return new KnowledgeMergeReport(unsatisfied, added, rebased, conflicts, orderedWeighted)
        {
            PreservedSynapses = allPreserved
        };
    }

    public static IReadOnlyList<WeightedSynapse> ExtractDiff(IReadOnlyList<ISynapse> synapses, KnowledgeId? knowledge = null)
    {
        ArgumentNullException.ThrowIfNull(synapses);
        var diff = new List<WeightedSynapse>();
        for (var i = 0; i < synapses.Count; i++)
        {
            if (synapses[i] is not WeightedSynapse w) { continue; }
            if (knowledge is not null && w.Knowledge != knowledge) { continue; }
            if (w.PersonalDelta != 0f || w.Id.Value.StartsWith("stdp:", StringComparison.Ordinal))
            {
                diff.Add(w);
            }
        }

        diff.Sort(static (a, b) => StringComparer.Ordinal.Compare(a.Id.Value, b.Id.Value));
        return diff;
    }

    public static IReadOnlyList<SynapseId> SelectForRemoval(IReadOnlyList<ISynapse> synapses, KnowledgeId knowledge)
    {
        ArgumentNullException.ThrowIfNull(synapses);
        if (knowledge.IsEmpty) { throw new ArgumentException("KnowledgeId cannot be empty.", nameof(knowledge)); }

        var ids = new List<SynapseId>();
        for (var i = 0; i < synapses.Count; i++)
        {
            if (synapses[i] is WeightedSynapse w && w.Knowledge == knowledge) { ids.Add(w.Id); }
        }

        ids.Sort(static (a, b) => StringComparer.Ordinal.Compare(a.Value, b.Value));
        return ids;
    }

    private static (
        Dictionary<SynapseId, WeightedSynapse> ById,
        Dictionary<(NeuronTarget Source, NeuronTarget Target, string? SignalType), List<WeightedSynapse>> ByRoute,
        Dictionary<SynapseId, WeightedSynapse> Merged,
        List<ISynapse> PreservedNonWeighted) IndexCurrentSynapses(IReadOnlyList<ISynapse> currentSynapses)
    {
        var byId = new Dictionary<SynapseId, WeightedSynapse>();
        var byRoute = new Dictionary<(NeuronTarget, NeuronTarget, string?), List<WeightedSynapse>>();
        var merged = new Dictionary<SynapseId, WeightedSynapse>();
        var preserved = new List<ISynapse>();
        for (var i = 0; i < currentSynapses.Count; i++)
        {
            if (currentSynapses[i] is not WeightedSynapse w) { preserved.Add(currentSynapses[i]); continue; }
            byId[w.Id] = w;
            merged[w.Id] = w;
            var route = (w.Source, w.Target, w.SignalType);
            if (!byRoute.TryGetValue(route, out var list)) { byRoute[route] = list = []; }
            list.Add(w);
        }

        return (byId, byRoute, merged, preserved);
    }

    private static bool TryFindExisting(
        WeightedSynapse incoming,
        Dictionary<SynapseId, WeightedSynapse> byId,
        Dictionary<(NeuronTarget Source, NeuronTarget Target, string? SignalType), List<WeightedSynapse>> byRoute,
        out IReadOnlyList<WeightedSynapse> matches)
    {
        if (byId.TryGetValue(incoming.Id, out var direct))
        {
            matches = [direct];
            return true;
        }

        if (byRoute.TryGetValue((incoming.Source, incoming.Target, incoming.SignalType), out var routed) && routed.Count > 0)
        {
            matches = routed;
            return true;
        }

        matches = [];
        return false;
    }

    private static void ProcessMatch(
        WeightedSynapse current,
        WeightedSynapse incoming,
        float conflictThreshold,
        MergeResolutionPolicy policy,
        List<WeightedSynapse> rebased,
        List<SynapseConflict> conflicts,
        Dictionary<SynapseId, WeightedSynapse> merged)
    {
        var opposite = current.EffectiveWeight != 0f
            && incoming.BaseWeight != 0f
            && MathF.Sign(current.EffectiveWeight) != MathF.Sign(incoming.BaseWeight);
        var delta = MathF.Abs(current.EffectiveWeight - incoming.BaseWeight);

        if (opposite || delta >= conflictThreshold)
        {
            conflicts.Add(new SynapseConflict(current.Id, current, incoming, opposite, delta));
            merged[current.Id] = ResolveConflict(current, incoming, policy);
            return;
        }

        var next = RebasePreservingPersonal(current, incoming);
        rebased.Add(next);
        merged[current.Id] = next;
    }

    private static WeightedSynapse ResolveConflict(
        WeightedSynapse current,
        WeightedSynapse incoming,
        MergeResolutionPolicy policy)
        => policy switch
        {
            MergeResolutionPolicy.PreferIncomingBase => CopyIncoming(current, incoming),
            MergeResolutionPolicy.InhibitorySafetyWins => ResolveInhibitorySafety(current, incoming),
            _ => RebasePreservingPersonal(current, incoming)
        };

    private static WeightedSynapse ResolveInhibitorySafety(WeightedSynapse current, WeightedSynapse incoming)
    {
        if (current.EffectiveWeight < 0f || incoming.EffectiveWeight < 0f)
        {
            return current.EffectiveWeight <= incoming.EffectiveWeight ? current : CopyIncoming(current, incoming);
        }

        return RebasePreservingPersonal(current, incoming);
    }

    private static WeightedSynapse CopyIncoming(WeightedSynapse current, WeightedSynapse incoming)
        => new(
            current.Id,
            current.Source,
            current.Target,
            incoming.BaseWeight,
            incoming.PersonalDelta,
            current.IsPlastic || incoming.IsPlastic,
            current.SignalType,
            incoming.Knowledge ?? current.Knowledge);

    private static WeightedSynapse RebasePreservingPersonal(WeightedSynapse current, WeightedSynapse incoming)
        => new(
            current.Id,
            current.Source,
            current.Target,
            incoming.BaseWeight,
            current.PersonalDelta,
            current.IsPlastic || incoming.IsPlastic,
            current.SignalType,
            incoming.Knowledge ?? current.Knowledge);

    private static bool MatchesAnyMounted(NeuronTarget target, IReadOnlySet<NeuronId> mountedNeurons)
    {
        foreach (var neuron in mountedNeurons)
        {
            if (target.Matches(neuron)) { return true; }
        }

        return false;
    }
}
