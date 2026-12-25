using System.Numerics.Tensors;

namespace IntoChat.Memory;

internal static class HybridMemoryRanker
{
    private const double PureCosineThreshold = 0.35;
    private const double RrfK = 60.0;
    private const double RecencyHalfLifeDays = 14.0;

    public static MemorySearchResult[] Rank(
        IReadOnlyList<MemoryItem> candidates,
        string[] tokens,
        float[]? queryVec,
        DateTimeOffset nowUtc,
        int limit,
        Func<string, bool>? isActive = null,
        IReadOnlyDictionary<string, double>? qdrantScores = null,
        IReadOnlyDictionary<string, double>? graphNeighborScores = null)
    {
        var activeCandidates = isActive is null
            ? candidates
            : candidates.Where(i => isActive(i.Id)).ToArray();

        if (activeCandidates.Count == 0) { return []; }

        if (tokens.Length == 0 && queryVec is null)
        {
            return activeCandidates
                .OrderByDescending(static i => i.Importance)
                .ThenByDescending(static i => i.OccurredAt)
                .Take(limit)
                .Select(static i => new MemorySearchResult(i, 1.0))
                .ToArray();
        }

        if (tokens.Length == 0 && queryVec is not null)
        {
            return RankPureVector(activeCandidates, queryVec, qdrantScores, limit);
        }

        return RankHybridRrf(activeCandidates, tokens, queryVec, nowUtc, limit, qdrantScores, graphNeighborScores);
    }

    private static MemorySearchResult[] RankPureVector(
        IReadOnlyList<MemoryItem> candidates,
        float[] queryVec,
        IReadOnlyDictionary<string, double>? qdrantScores,
        int limit)
    {
        var matches = new List<MemorySearchResult>();
        foreach (var item in candidates)
        {
            var score = 0.0;
            if (qdrantScores is not null && qdrantScores.TryGetValue(item.Id, out var qScore))
            {
                score = Math.Clamp(qScore, 0.0, 1.0);
            }
            else if (item.Embedding is { Length: DeterministicMemoryEmbedder.Dimensions })
            {
                score = Math.Clamp((double)TensorPrimitives.CosineSimilarity(queryVec, item.Embedding), 0.0, 1.0);
            }

            if (score >= PureCosineThreshold)
            {
                matches.Add(new MemorySearchResult(item, score));
            }
        }

        return OrderAndTake(matches, limit);
    }

    private static MemorySearchResult[] RankHybridRrf(
        IReadOnlyList<MemoryItem> candidates,
        string[] tokens,
        float[]? queryVec,
        DateTimeOffset nowUtc,
        int limit,
        IReadOnlyDictionary<string, double>? qdrantScores,
        IReadOnlyDictionary<string, double>? graphNeighborScores)
    {
        var vectorRanks = BuildVectorRanks(candidates, queryVec, qdrantScores);
        var lexicalRanks = BuildLexicalRanks(candidates, tokens);
        var neighborRanks = BuildNeighborRanks(candidates, vectorRanks, lexicalRanks, graphNeighborScores);

        var matches = new List<MemorySearchResult>();
        foreach (var item in candidates)
        {
            var rrf = ComputeRrfScore(item.Id, vectorRanks, lexicalRanks, neighborRanks);
            if (rrf <= 0.0) { continue; }

            var ageDays = Math.Max(0.0, (nowUtc - item.OccurredAt).TotalDays);
            var recency = Math.Pow(0.5, ageDays / RecencyHalfLifeDays);
            matches.Add(new MemorySearchResult(item, rrf * recency));
        }

        return OrderAndTake(matches, limit);
    }

    private static Dictionary<string, int> BuildVectorRanks(
        IReadOnlyList<MemoryItem> candidates,
        float[]? queryVec,
        IReadOnlyDictionary<string, double>? qdrantScores)
    {
        if (queryVec is null && (qdrantScores is null || qdrantScores.Count == 0)) { return []; }

        var scored = new List<(string Id, double Score)>();
        foreach (var item in candidates)
        {
            double score = 0.0;
            if (qdrantScores is not null && qdrantScores.TryGetValue(item.Id, out var qScore))
            {
                score = Math.Clamp(qScore, 0.0, 1.0);
            }
            else if (queryVec is not null && item.Embedding is { Length: DeterministicMemoryEmbedder.Dimensions })
            {
                score = Math.Clamp((double)TensorPrimitives.CosineSimilarity(queryVec, item.Embedding), 0.0, 1.0);
            }

            if (score >= PureCosineThreshold) { scored.Add((item.Id, score)); }
        }

        return ToRankMap(scored);
    }

    private static Dictionary<string, int> BuildLexicalRanks(IReadOnlyList<MemoryItem> candidates, string[] tokens)
    {
        var scored = new List<(string Id, double Score)>();
        foreach (var item in candidates)
        {
            var score = ComputeLexicalScore(item, tokens);
            if (score > 0.0) { scored.Add((item.Id, score)); }
        }

        return ToRankMap(scored);
    }

    private static Dictionary<string, int> BuildNeighborRanks(
        IReadOnlyList<MemoryItem> candidates,
        Dictionary<string, int> vectorRanks,
        Dictionary<string, int> lexicalRanks,
        IReadOnlyDictionary<string, double>? graphNeighborScores)
    {
        var seeds = candidates.Where(i => vectorRanks.ContainsKey(i.Id) || lexicalRanks.ContainsKey(i.Id)).ToList();
        var scored = new List<(string Id, double Score)>();
        foreach (var item in candidates)
        {
            var score = seeds.Count > 0 ? CountZettelkastenLinks(item, seeds) : 0.0;
            if (graphNeighborScores is not null && graphNeighborScores.TryGetValue(item.Id, out var graphScore))
            {
                score += graphScore * 2.0;
            }

            if (score > 0.0) { scored.Add((item.Id, score)); }
        }

        return ToRankMap(scored);
    }

    private static int CountZettelkastenLinks(MemoryItem item, List<MemoryItem> seeds)
    {
        var links = 0;
        foreach (var seed in seeds)
        {
            if (string.Equals(seed.Id, item.Id, StringComparison.Ordinal)) { continue; }
            var sharedCid = !string.IsNullOrWhiteSpace(item.InformationCid)
                && string.Equals(item.InformationCid, seed.InformationCid, StringComparison.Ordinal);
            var wikiLinked = HasWikiLink(seed, item) || HasWikiLink(item, seed);
            if (sharedCid || wikiLinked) { links++; }
        }

        return links;
    }

    private static bool HasWikiLink(MemoryItem source, MemoryItem target)
        => (!string.IsNullOrWhiteSpace(target.Title)
                && source.Content.Contains($"[[{target.Title}]]", StringComparison.OrdinalIgnoreCase))
            || (!string.IsNullOrWhiteSpace(target.Id)
                && source.Content.Contains($"[[{target.Id}]]", StringComparison.OrdinalIgnoreCase));

    private static double ComputeLexicalScore(MemoryItem item, string[] tokens)
    {
        var hits = 0.0;
        foreach (var token in tokens)
        {
            var inTitle = item.Title.Contains(token, StringComparison.OrdinalIgnoreCase);
            var inContent = item.Content.Contains(token, StringComparison.OrdinalIgnoreCase);
            if (inTitle) { hits += 1.5; }
            else if (inContent) { hits += 1.0; }
        }

        return hits / tokens.Length;
    }

    private static double ComputeRrfScore(
        string id,
        Dictionary<string, int> vectorRanks,
        Dictionary<string, int> lexicalRanks,
        Dictionary<string, int> neighborRanks)
    {
        var score = 0.0;
        if (vectorRanks.TryGetValue(id, out var vRank)) { score += 1.0 / (RrfK + vRank); }
        if (lexicalRanks.TryGetValue(id, out var lRank)) { score += 1.0 / (RrfK + lRank); }
        if (neighborRanks.TryGetValue(id, out var nRank)) { score += 1.0 / (RrfK + nRank); }
        return score;
    }

    private static Dictionary<string, int> ToRankMap(List<(string Id, double Score)> scored)
    {
        var ranks = new Dictionary<string, int>(StringComparer.Ordinal);
        var rank = 1;
        foreach (var entry in scored.OrderByDescending(static s => s.Score))
        {
            ranks[entry.Id] = rank++;
        }

        return ranks;
    }

    private static MemorySearchResult[] OrderAndTake(List<MemorySearchResult> matches, int limit)
        => matches
            .OrderByDescending(static m => m.Score)
            .ThenByDescending(static m => m.Item.Importance)
            .ThenByDescending(static m => m.Item.OccurredAt)
            .Take(limit)
            .ToArray();
}
