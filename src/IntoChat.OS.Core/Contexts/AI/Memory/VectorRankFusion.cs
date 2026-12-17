namespace IntoChat.OS.Modules.AI.Memory;

internal static class VectorRankFusion
{
    internal const double DenseWeight = 0.65;

    internal const double LexicalWeight = 0.35;

    internal const double MinHybridScore = 0.05;

    internal const int RrfK = 60;

    private const double DenseFloor = 0.02;
    private const double BlendBoost = 1.35;

    internal static IReadOnlyList<(T Item, double Score)> Fuse<T>(
        IReadOnlyList<(T Item, double Dense, double Lexical)> candidates)
    {
        ArgumentNullException.ThrowIfNull(candidates);
        if (candidates.Count == 0)
        {
            return [];
        }

        var denseRanks = AssignCompetitionRanks(candidates, static c => c.Dense, DenseFloor);
        var lexicalRanks = AssignCompetitionRanks(candidates, static c => c.Lexical, floor: 0.0);

        var rrf = new double[candidates.Count];
        for (var i = 0; i < candidates.Count; i++)
        {
            if (denseRanks[i] >= 0)
            {
                rrf[i] += DenseWeight * (1.0 / (RrfK + denseRanks[i] + 1));
            }

            if (lexicalRanks[i] >= 0)
            {
                rrf[i] += LexicalWeight * (1.0 / (RrfK + lexicalRanks[i] + 1));
            }
        }

        var maxPossible = (DenseWeight + LexicalWeight) * (1.0 / (RrfK + 1));
        var results = new List<(T Item, double Score)>(candidates.Count);
        for (var i = 0; i < candidates.Count; i++)
        {
            if (rrf[i] <= 0)
            {
                continue;
            }

            var normalized = Math.Clamp(rrf[i] / maxPossible, 0.0, 1.0);
            var rawBlend = (DenseWeight * candidates[i].Dense) + (LexicalWeight * candidates[i].Lexical);
            if (rawBlend <= MinHybridScore && candidates[i].Lexical <= 0)
            {
                continue;
            }

            results.Add((candidates[i].Item, Math.Max(normalized * rawBlend * BlendBoost, rawBlend)));
        }

        return results;
    }

    private static int[] AssignCompetitionRanks<T>(
        IReadOnlyList<(T Item, double Dense, double Lexical)> candidates,
        Func<(T Item, double Dense, double Lexical), double> signal,
        double floor)
    {
        var ranks = new int[candidates.Count];
        Array.Fill(ranks, -1);

        var ordered = new int[candidates.Count];
        var count = 0;
        for (var i = 0; i < candidates.Count; i++)
        {
            if (signal(candidates[i]) > floor)
            {
                ordered[count++] = i;
            }
        }

        Array.Sort(ordered, 0, count, Comparer<int>.Create((a, b) =>
        {
            var bySignal = signal(candidates[b]).CompareTo(signal(candidates[a]));
            return bySignal != 0 ? bySignal : a.CompareTo(b);
        }));

        var rank = 0;
        var previous = double.NaN;
        for (var k = 0; k < count; k++)
        {
            var index = ordered[k];
            var value = signal(candidates[index]);
            if (k > 0 && value < previous)
            {
                rank = k;
            }

            ranks[index] = rank;
            previous = value;
        }

        return ranks;
    }
}
