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
        int limit)
    {
        if (candidates.Count == 0) { return []; }

        if (tokens.Length == 0 && queryVec is null)
        {
            return candidates
                .OrderByDescending(static i => i.Importance)
                .ThenByDescending(static i => i.OccurredAt)
                .Take(limit)
                .Select(static i => new MemorySearchResult(i, 1.0))
                .ToArray();
        }

        if (tokens.Length == 0 && queryVec is not null)
        {
            return RankPureVector(candidates, queryVec, limit);
        }

        return RankHybridRrf(candidates, tokens, queryVec, nowUtc, limit);
    }

    private static MemorySearchResult[] RankPureVector(
        IReadOnlyList<MemoryItem> candidates,
        float[] queryVec,
        int limit)
    {
        var matches = new List<MemorySearchResult>();
        foreach (var item in candidates)
        {
            if (item.Embedding is not { Length: DeterministicMemoryEmbedder.Dimensions }) { continue; }
            var cosine = Math.Clamp((double)TensorPrimitives.CosineSimilarity(queryVec, item.Embedding), 0.0, 1.0);
            if (cosine >= PureCosineThreshold)
            {
                matches.Add(new MemorySearchResult(item, cosine));
            }
        }

        return OrderAndTake(matches, limit);
    }

    private static MemorySearchResult[] RankHybridRrf(
        IReadOnlyList<MemoryItem> candidates,
        string[] tokens,
        float[]? queryVec,
        DateTimeOffset nowUtc,
        int limit)
    {
        var vectorRanks = BuildVectorRanks(candidates, queryVec);
        var lexicalRanks = BuildLexicalRanks(candidates, tokens);
        var neighborRanks = BuildNeighborRanks(candidates, vectorRanks, lexicalRanks);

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

    private static Dictionary<string, int> BuildVectorRanks(IReadOnlyList<MemoryItem> candidates, float[]? queryVec)
    {
        if (queryVec is null) { return []; }

        var scored = new List<(string Id, double Score)>();
        foreach (var item in candidates)
        {
            if (item.Embedding is not { Length: DeterministicMemoryEmbedder.Dimensions }) { continue; }
            var cosine = Math.Clamp((double)TensorPrimitives.CosineSimilarity(queryVec, item.Embedding), 0.0, 1.0);
            if (cosine >= PureCosineThreshold) { scored.Add((item.Id, cosine)); }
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
        Dictionary<string, int> lexicalRanks)
    {
        var seeds = candidates.Where(i => vectorRanks.ContainsKey(i.Id) || lexicalRanks.ContainsKey(i.Id)).ToList();
        if (seeds.Count == 0) { return []; }

        var scored = new List<(string Id, double Score)>();
        foreach (var item in candidates)
        {
            var links = CountZettelkastenLinks(item, seeds);
            if (links > 0) { scored.Add((item.Id, links)); }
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
