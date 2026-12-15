using DigitalBrain;

namespace IntoChat.OS.Modules.AI.Memory;

/// <summary>
/// Pure hybrid recall over a <see cref="MemoryAggregate"/>: lexical overlap, deterministic semantic similarity, two-hop
/// entity spreading activation, owner authority and recency. The grain handles I/O (query embedding) and calls in here.
/// </summary>
internal static class MemoryRecall
{
    internal const double MinSemanticThreshold = 0.22;
    private const double HopDecay = 0.65;
    private const int SnippetCharacters = 240;

    internal static readonly TimeSpan RecencyHalfLife = TimeSpan.FromDays(14);

    // Owner-confirmed items outrank agent-written ones, and an item loses half its recency weight every 14 days
    // (down to a floor, so an old owner rule still surfaces).
    internal static double Ranked(double score, bool owner, DateTimeOffset recordedAt, DateTimeOffset now)
    {
        var ageDays = Math.Max(0, (now - recordedAt).TotalDays);
        var recency = 0.35 + (0.65 * Math.Pow(0.5, ageDays / RecencyHalfLife.TotalDays));
        var authority = owner ? 1.2 : 1.0;
        return score * recency * authority;
    }

    internal static string Snippet(string text) => text.Length <= SnippetCharacters ? text : text[..SnippetCharacters] + "…";

    internal static string RefOf(string scope, string id) => scope + "#" + id;

    internal static bool TryParseRef(string? hitRef, out MemoryScope scope, out string id)
    {
        scope = MemoryScope.Brain;
        id = string.Empty;
        if (string.IsNullOrWhiteSpace(hitRef))
        {
            return false;
        }

        var hash = hitRef.LastIndexOf('#');
        if (hash <= 0 || hash == hitRef.Length - 1)
        {
            return false;
        }

        var scopeKey = hitRef[..hash].Trim();
        id = hitRef[(hash + 1)..].Trim();
        return MemoryScope.TryParseKey(scopeKey, out scope) && id.Length > 0;
    }

    internal static string? InferRepoScope(string? query)
    {
        if (string.IsNullOrWhiteSpace(query)) { return null; }
        foreach (var token in query.Split([' ', '\t', '\r', '\n', ',', '.', ';', '!', '?', '"', '\'', '(', ')'], StringSplitOptions.RemoveEmptyEntries))
        {
            if (token.StartsWith("repo:", StringComparison.OrdinalIgnoreCase) && token.Length > 5)
            {
                return token;
            }
        }
        return null;
    }

    internal static Candidate[] Candidates(
        MemoryAggregate aggregate,
        MemoryScope readScope,
        string query,
        float[] queryEmbedding)
    {
        var terms = HybridMemoryScorer.Tokenize(query);
        var queryLocalEmbedding = queryEmbedding.Length == HybridMemoryEmbedder.LocalDimension
            ? queryEmbedding
            : HybridMemoryEmbedder.LocalDeterministicEmbed(query);
        var edges = aggregate.EdgesVisibleTo(readScope);
        var activatedEntities = ComputeEntityActivation(edges, terms, queryLocalEmbedding);
        var inferredScope = InferRepoScope(query);
        var hits = new List<Candidate>();

        foreach (var note in aggregate.NotesVisibleTo(readScope))
        {
            var doc = $"{note.Scope} {note.Subject} {note.Body}";
            var lexical = HybridMemoryScorer.LexicalScore(doc, terms);
            var noteLocal = note.Embedding is { Length: HybridMemoryEmbedder.LocalDimension }
                ? note.Embedding
                : HybridMemoryEmbedder.LocalDeterministicEmbed($"{note.Subject}: {note.Body}");
            var cosine = note.Embedding is not null && note.Embedding.Length == queryEmbedding.Length
                ? HybridMemoryScorer.Cosine(queryEmbedding, note.Embedding)
                : HybridMemoryScorer.Cosine(queryLocalEmbedding, noteLocal);
            var reached = Reached(doc, note.Entities, activatedEntities);

            if (lexical <= 0 && cosine < MinSemanticThreshold && reached <= 0)
            {
                continue;
            }

            var raw = (0.45 * lexical) + (0.40 * (cosine >= MinSemanticThreshold ? cosine : 0)) + (0.20 * reached);
            var scopeBoost = HybridMemoryScorer.ScopeMatches(note.Scope, inferredScope) ? 1.25 : 0.9;
            var score = raw * (1.0 + (note.Importance / 20.0)) * scopeBoost;
            if (score > 0.08)
            {
                hits.Add(new Candidate(note.Id, note.Kind, $"[{note.Scope}] {note.Subject}: {note.Body}", score, note.RecordedAt, note.Trust == MemoryTrust.Owner));
            }
        }

        foreach (var episode in aggregate.EpisodesVisibleTo(readScope))
        {
            var doc = $"{episode.Agent} {episode.Summary}";
            var lexical = HybridMemoryScorer.LexicalScore(doc, terms);
            var epVec = HybridMemoryEmbedder.LocalDeterministicEmbed(episode.Summary);
            var cosine = HybridMemoryScorer.Cosine(queryLocalEmbedding, epVec);
            var reached = Reached(doc, null, activatedEntities);

            if (lexical <= 0 && cosine < MinSemanticThreshold && reached <= 0)
            {
                continue;
            }

            var raw = lexical > 0
                ? Math.Max(lexical, (0.55 * lexical) + (0.30 * Math.Max(0, cosine)) + (0.15 * reached))
                : (0.70 * Math.Max(0, cosine)) + (0.30 * reached);
            var score = raw * (1.0 + (episode.Importance / 20.0));
            if (score > 0.08)
            {
                hits.Add(new Candidate(episode.Id, "episode", episode.Summary, score, episode.RecordedAt, Owner: false));
            }
        }

        foreach (var fact in aggregate.FactsVisibleTo(readScope))
        {
            var doc = $"{fact.Subject}: {fact.Text}";
            var lexical = HybridMemoryScorer.LexicalScore(doc, terms);
            var factVec = HybridMemoryEmbedder.LocalDeterministicEmbed(doc);
            var cosine = HybridMemoryScorer.Cosine(queryLocalEmbedding, factVec);
            var reached = Reached(doc, [fact.Subject], activatedEntities);

            if (lexical <= 0 && cosine < MinSemanticThreshold && reached <= 0)
            {
                continue;
            }

            var raw = lexical > 0
                ? Math.Max(lexical, (0.55 * lexical) + (0.30 * Math.Max(0, cosine)) + (0.15 * reached))
                : (0.60 * Math.Max(0, cosine)) + (0.40 * reached);
            var score = raw * (1.0 + (fact.Importance / 20.0));
            if (score > 0.08)
            {
                hits.Add(new Candidate(fact.Id, "fact", doc, score, fact.RecordedAt, Owner: false));
            }
        }

        return [.. hits];
    }

    private static Dictionary<string, double> ComputeEntityActivation(MemoryGraphEdge[] edges, string[] terms, float[] queryLocalEmbedding)
    {
        var scores = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);
        if (edges.Length == 0) { return scores; }

        var entities = edges
            .SelectMany(static e => new[] { e.SourceEntity, e.TargetEntity })
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();

        foreach (var entity in entities)
        {
            var namedInQuery = terms.Any(t => t.Contains(entity, StringComparison.OrdinalIgnoreCase)) ? 1.0 : 0.0;
            var lex = Math.Max(namedInQuery, HybridMemoryScorer.LexicalScore(entity, terms));
            var cos = HybridMemoryScorer.Cosine(queryLocalEmbedding, HybridMemoryEmbedder.LocalDeterministicEmbed(entity));
            var seed = Math.Max(lex, cos >= MinSemanticThreshold ? 0.7 * cos : 0);
            if (seed > 0)
            {
                scores[entity] = seed;
            }
        }

        // 2-hop spreading activation across linked entities.
        for (var hop = 0; hop < 2 && scores.Count > 0; hop++)
        {
            var snapshot = scores.ToArray();
            foreach (var (seedEntity, seedVal) in snapshot)
            {
                foreach (var edge in edges)
                {
                    if (string.Equals(edge.SourceEntity, seedEntity, StringComparison.OrdinalIgnoreCase))
                    {
                        var next = seedVal * HopDecay * Math.Clamp(edge.Weight, 0.1, 2.0);
                        if (!scores.TryGetValue(edge.TargetEntity, out var cur) || next > cur)
                        {
                            scores[edge.TargetEntity] = next;
                        }
                    }
                    else if (string.Equals(edge.TargetEntity, seedEntity, StringComparison.OrdinalIgnoreCase))
                    {
                        var next = seedVal * HopDecay * Math.Clamp(edge.Weight, 0.1, 2.0);
                        if (!scores.TryGetValue(edge.SourceEntity, out var cur) || next > cur)
                        {
                            scores[edge.SourceEntity] = next;
                        }
                    }
                }
            }
        }

        return scores;
    }

    private static double Reached(string document, string[]? entities, Dictionary<string, double> activatedEntities)
    {
        double best = 0;
        foreach (var (entity, activation) in activatedEntities)
        {
            var named = (entities?.Any(e => string.Equals(e, entity, StringComparison.OrdinalIgnoreCase)) ?? false)
                || document.Contains(entity, StringComparison.OrdinalIgnoreCase);
            if (named && activation > best)
            {
                best = activation;
            }
        }
        return best;
    }

    internal sealed record Candidate(string Id, string Kind, string Text, double Score, DateTimeOffset RecordedAt, bool Owner);
}
