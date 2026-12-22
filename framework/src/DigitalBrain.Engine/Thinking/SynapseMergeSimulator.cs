using DigitalBrain.Engine.Synapses;

namespace DigitalBrain.Engine.Thinking;

public enum MergeResolutionPolicy
{
    PreferPersonalDelta,
    PreferIncomingBase,
    InhibitorySafetyWins
}

public sealed record SynapseConflict(
    SynapseId SynapseId,
    WeightedSynapse Current,
    WeightedSynapse Incoming,
    bool OppositePolarity,
    float WeightDelta);

public sealed record SynapseMergeReport(
    IReadOnlyList<WeightedSynapse> UnsatisfiedTargets,
    IReadOnlyList<WeightedSynapse> Added,
    IReadOnlyList<WeightedSynapse> Rebased,
    IReadOnlyList<SynapseConflict> Conflicts,
    IReadOnlyList<WeightedSynapse> MergedSynapses);

public sealed record BrainReplayDiff(
    Signal BenchmarkSignal,
    IReadOnlyList<Impulse<Signal>> CurrentOutputs,
    IReadOnlyList<Impulse<Signal>> CandidateOutputs,
    bool OutputsMatch);

public static class SynapseMergeSimulator
{
    public static SynapseMergeReport Simulate(
        IReadOnlyList<ISynapse> currentSynapses,
        IReadOnlyList<WeightedSynapse> incomingSynapses,
        IReadOnlySet<NeuronId> mountedNeurons,
        float conflictThreshold = 0.25f,
        MergeResolutionPolicy policy = MergeResolutionPolicy.PreferPersonalDelta)
    {
        ArgumentNullException.ThrowIfNull(currentSynapses);
        ArgumentNullException.ThrowIfNull(incomingSynapses);
        ArgumentNullException.ThrowIfNull(mountedNeurons);
        if (!float.IsFinite(conflictThreshold) || conflictThreshold <= 0f) { throw new ArgumentOutOfRangeException(nameof(conflictThreshold)); }

        var (byId, byRoute, merged) = IndexCurrentSynapses(currentSynapses);
        var (unsatisfied, added, rebased, conflicts) = (new List<WeightedSynapse>(), new List<WeightedSynapse>(), new List<WeightedSynapse>(), new List<SynapseConflict>());
        foreach (var incoming in incomingSynapses.OrderBy(static s => s.Id.Value, StringComparer.Ordinal))
        {
            if (!MatchesAnyMounted(incoming.Target, mountedNeurons)) { unsatisfied.Add(incoming); continue; }
            if (!TryFindExisting(incoming, byId, byRoute, out var current)) { added.Add(incoming); merged[incoming.Id] = incoming; continue; }
            ProcessMatch(current, incoming, conflictThreshold, policy, rebased, conflicts, merged);
        }

        return new SynapseMergeReport(unsatisfied, added, rebased, conflicts, [.. merged.Values.OrderBy(static s => s.Id.Value, StringComparer.Ordinal)]);
    }

    public static async ValueTask<IReadOnlyList<BrainReplayDiff>> ReplayAsync(
        IBrain currentBrain,
        IBrain candidateBrain,
        IReadOnlyList<Signal> benchmarkSignals,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(currentBrain);
        ArgumentNullException.ThrowIfNull(candidateBrain);
        ArgumentNullException.ThrowIfNull(benchmarkSignals);

        var diffs = new List<BrainReplayDiff>(benchmarkSignals.Count);
        for (var i = 0; i < benchmarkSignals.Count; i++)
        {
            var signal = benchmarkSignals[i];
            var currentOut = await CollectAsync(currentBrain, signal, ct);
            var candidateOut = await CollectAsync(candidateBrain, signal, ct);
            diffs.Add(new BrainReplayDiff(signal, currentOut, candidateOut, AreOutputsEqual(currentOut, candidateOut)));
        }

        return diffs;
    }

    private static (
        Dictionary<SynapseId, WeightedSynapse> ById,
        Dictionary<(NeuronTarget Source, NeuronTarget Target, string? SignalType), WeightedSynapse> ByRoute,
        Dictionary<SynapseId, WeightedSynapse> Merged) IndexCurrentSynapses(IReadOnlyList<ISynapse> currentSynapses)
    {
        var byId = new Dictionary<SynapseId, WeightedSynapse>();
        var byRoute = new Dictionary<(NeuronTarget, NeuronTarget, string?), WeightedSynapse>();
        var merged = new Dictionary<SynapseId, WeightedSynapse>();
        for (var i = 0; i < currentSynapses.Count; i++)
        {
            if (currentSynapses[i] is not WeightedSynapse w) { continue; }
            byId[w.Id] = w;
            byRoute[(w.Source, w.Target, w.SignalType)] = w;
            merged[w.Id] = w;
        }

        return (byId, byRoute, merged);
    }

    private static bool TryFindExisting(
        WeightedSynapse incoming,
        Dictionary<SynapseId, WeightedSynapse> byId,
        Dictionary<(NeuronTarget Source, NeuronTarget Target, string? SignalType), WeightedSynapse> byRoute,
        out WeightedSynapse current)
    {
        if (byId.TryGetValue(incoming.Id, out current!)) { return true; }
        return byRoute.TryGetValue((incoming.Source, incoming.Target, incoming.SignalType), out current!);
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
            MergeResolutionPolicy.PreferIncomingBase => new WeightedSynapse(
                current.Id,
                current.Source,
                current.Target,
                incoming.BaseWeight,
                incoming.PersonalDelta,
                current.IsPlastic || incoming.IsPlastic,
                current.SignalType,
                incoming.Knowledge ?? current.Knowledge),
            MergeResolutionPolicy.InhibitorySafetyWins => ResolveInhibitorySafety(current, incoming),
            _ => RebasePreservingPersonal(current, incoming)
        };

    private static WeightedSynapse ResolveInhibitorySafety(WeightedSynapse current, WeightedSynapse incoming)
    {
        if (current.EffectiveWeight < 0f || incoming.EffectiveWeight < 0f)
        {
            return current.EffectiveWeight <= incoming.EffectiveWeight
                ? current
                : new WeightedSynapse(
                    current.Id,
                    current.Source,
                    current.Target,
                    incoming.BaseWeight,
                    incoming.PersonalDelta,
                    current.IsPlastic || incoming.IsPlastic,
                    current.SignalType,
                    incoming.Knowledge ?? current.Knowledge);
        }

        return RebasePreservingPersonal(current, incoming);
    }

    private static WeightedSynapse RebasePreservingPersonal(WeightedSynapse current, WeightedSynapse incoming)
    {
        var personal = current.PersonalDelta;
        if (incoming.BaseWeight == 0f && personal == 0f) { personal = 1e-4f; }
        return new WeightedSynapse(
            current.Id,
            current.Source,
            current.Target,
            incoming.BaseWeight,
            personal,
            current.IsPlastic || incoming.IsPlastic,
            current.SignalType,
            incoming.Knowledge ?? current.Knowledge);
    }

    private static bool MatchesAnyMounted(NeuronTarget target, IReadOnlySet<NeuronId> mountedNeurons)
    {
        foreach (var neuron in mountedNeurons)
        {
            if (target.Matches(neuron)) { return true; }
        }

        return false;
    }

    private static async ValueTask<List<Impulse<Signal>>> CollectAsync(
        IBrain brain,
        Signal signal,
        CancellationToken ct)
    {
        var list = new List<Impulse<Signal>>();
        await foreach (var impulse in brain.PropagateAsync(signal, ct))
        {
            list.Add(impulse);
        }

        return list;
    }

    private static bool AreOutputsEqual(List<Impulse<Signal>> a, List<Impulse<Signal>> b)
    {
        if (a.Count != b.Count) { return false; }
        for (var i = 0; i < a.Count; i++)
        {
            if (a[i].Source != b[i].Source) { return false; }
            if (!string.Equals(SignalTypes.Of(a[i].Signal), SignalTypes.Of(b[i].Signal), StringComparison.Ordinal)) { return false; }
            if (!string.Equals(a[i].Signal.ToString(), b[i].Signal.ToString(), StringComparison.Ordinal)) { return false; }
        }

        return true;
    }
}
