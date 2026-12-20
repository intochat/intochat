namespace IntoChat.OS.Modules.AI.Decisions;

[Flags]
public enum VennRegion
{
    None = 0,
    Resonance = 1,
    Decision = 2,
    Context = 4,
    TripleIntersection = Resonance | Decision | Context,
}

public sealed record VennSelectionInput(
    IReadOnlyDictionary<string, float>? ResonanceScores = null,
    IReadOnlyDictionary<string, double>? DecisionConfidences = null,
    IReadOnlySet<string>? ContextMembers = null);

public sealed record VennRankedCandidate(
    string Id,
    VennRegion Region,
    int SetCount,
    double Score);

public static class VennCandidateSelector
{
    private const double ResonanceWeight = 0.40;
    private const double DecisionWeight = 0.40;
    private const double ContextWeight = 0.20;
    private const double DoubleIntersectionBonus = 1.0;
    private const double TripleIntersectionBonus = 2.0;

    public static VennRankedCandidate[] SelectTopK(VennSelectionInput input, int maxCandidates)
    {
        ArgumentNullException.ThrowIfNull(input);
        if (maxCandidates <= 0)
        {
            return [];
        }

        var ids = CollectCandidateIds(input);
        if (ids.Count == 0)
        {
            return [];
        }

        var ranked = new List<VennRankedCandidate>(ids.Count);
        foreach (var id in ids)
        {
            var candidate = ScoreCandidate(id, input);
            if (candidate.SetCount > 0)
            {
                ranked.Add(candidate);
            }
        }

        ranked.Sort(CompareCandidates);
        return ranked.Count <= maxCandidates ? [.. ranked] : [.. ranked.Take(maxCandidates)];
    }

    private static HashSet<string> CollectCandidateIds(VennSelectionInput input)
    {
        var ids = new HashSet<string>(StringComparer.Ordinal);
        AddKeys(ids, input.ResonanceScores);
        AddKeys(ids, input.DecisionConfidences);
        if (input.ContextMembers is not null)
        {
            foreach (var id in input.ContextMembers)
            {
                if (!string.IsNullOrWhiteSpace(id))
                {
                    ids.Add(id);
                }
            }
        }

        return ids;
    }

    private static void AddKeys<TValue>(HashSet<string> target, IReadOnlyDictionary<string, TValue>? source)
    {
        if (source is null)
        {
            return;
        }

        foreach (var key in source.Keys)
        {
            if (!string.IsNullOrWhiteSpace(key))
            {
                target.Add(key);
            }
        }
    }

    private static VennRankedCandidate ScoreCandidate(string id, VennSelectionInput input)
    {
        var r = ReadResonance(id, input.ResonanceScores);
        var d = ReadDecision(id, input.DecisionConfidences);
        var hasM = input.ContextMembers is not null && input.ContextMembers.Contains(id);
        var region = VennRegion.None;
        var count = 0;

        if (r > 0d) { region |= VennRegion.Resonance; count++; }
        if (d > 0d) { region |= VennRegion.Decision; count++; }
        if (hasM) { region |= VennRegion.Context; count++; }

        var bonus = count == 3 ? TripleIntersectionBonus : count == 2 ? DoubleIntersectionBonus : 0d;
        var baseScore = (ResonanceWeight * r) + (DecisionWeight * d) + (ContextWeight * (hasM ? 1d : 0d));
        return new VennRankedCandidate(id, region, count, bonus + baseScore);
    }

    private static double ReadResonance(string id, IReadOnlyDictionary<string, float>? scores)
        => scores is not null && scores.TryGetValue(id, out var raw) && !float.IsNaN(raw)
            ? Math.Clamp(raw, 0f, 1f)
            : 0d;

    private static double ReadDecision(string id, IReadOnlyDictionary<string, double>? confidences)
        => confidences is not null && confidences.TryGetValue(id, out var raw) && !double.IsNaN(raw)
            ? Math.Clamp(raw, 0d, 1d)
            : 0d;

    private static int CompareCandidates(VennRankedCandidate a, VennRankedCandidate b)
    {
        var countCmp = b.SetCount.CompareTo(a.SetCount);
        if (countCmp != 0)
        {
            return countCmp;
        }

        var scoreCmp = b.Score.CompareTo(a.Score);
        return scoreCmp != 0 ? scoreCmp : string.CompareOrdinal(a.Id, b.Id);
    }
}
