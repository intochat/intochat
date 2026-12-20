using DigitalBrain;

namespace IntoChat.OS.Modules.AI.Memory;

internal static class MemoryRecall
{
    internal const double MinSemanticThreshold = 0.22;
    private const double HopDecay = 0.65;
    private const int SnippetCharacters = 240;

    internal static readonly TimeSpan RecencyHalfLife = TimeSpan.FromDays(14);

    internal static double Ranked(double score, bool owner, DateTimeOffset recordedAt, DateTimeOffset now)
    {
        var ageDays = Math.Max(0, (now - recordedAt).TotalDays);
        var recency = 0.35 + (0.65 * Math.Pow(0.5, ageDays / RecencyHalfLife.TotalDays));
        return score * recency * (owner ? 1.2 : 1.0);
    }

    internal static string Snippet(string text) => text.Length <= SnippetCharacters ? text : text[..SnippetCharacters] + "…";
    internal static string RefOf(string scope, string id) => scope + "#" + id;

    internal static bool TryParseRef(string? hitRef, out MemoryScope scope, out string id)
    {
        (scope, id) = (MemoryScope.Brain, string.Empty);
        if (string.IsNullOrWhiteSpace(hitRef)) { return false; }

        var hash = hitRef.LastIndexOf('#');
        if (hash <= 0 || hash == hitRef.Length - 1) { return false; }

        id = hitRef[(hash + 1)..].Trim();
        return MemoryScope.TryParseKey(hitRef[..hash].Trim(), out scope) && id.Length > 0;
    }

    internal static string? InferRepoScope(string? query)
    {
        if (string.IsNullOrWhiteSpace(query)) { return null; }
        foreach (var token in query.Split([' ', '\t', '\r', '\n', ',', '.', ';', '!', '?', '"', '\'', '(', ')'], StringSplitOptions.RemoveEmptyEntries))
        {
            if (token.StartsWith("repo:", StringComparison.OrdinalIgnoreCase) && token.Length > 5) { return token; }
        }
        return null;
    }

    internal static Candidate[] Candidates(MemoryAggregate aggregate, MemoryScope readScope, string query, float[] queryEmbedding, bool ownScopeOnly = false)
    {
        var terms = HybridMemoryScorer.Tokenize(query);
        var queryLocal = queryEmbedding.Length == HybridMemoryEmbedder.LocalDimension ? queryEmbedding : HybridMemoryEmbedder.LocalDeterministicEmbed(query);
        var activated = ComputeEntityActivation(ownScopeOnly ? aggregate.EdgesIn(readScope) : aggregate.EdgesVisibleTo(readScope), terms, queryLocal);
        var inferredScope = InferRepoScope(query);
        var scopes = ownScopeOnly ? [readScope] : aggregate.AllScopes().Where(readScope.MayRead).ToArray();
        var hits = new List<Candidate>();

        foreach (var targetScope in scopes)
        {
            CollectNoteCandidates(targetScope, aggregate.NotesIn(targetScope), terms, queryEmbedding, queryLocal, activated, inferredScope, hits);
            CollectEpisodeCandidates(targetScope, aggregate.EpisodesIn(targetScope), terms, queryLocal, activated, hits);
            CollectFactCandidates(targetScope, aggregate.FactsIn(targetScope), terms, queryLocal, activated, hits);
        }
        return [.. hits];
    }

    private static void CollectNoteCandidates(
        MemoryScope itemScope, MemoryNote[] notes, string[] terms, float[] queryEmbedding, float[] queryLocal,
        Dictionary<string, double> activated, string? inferredScope, List<Candidate> hits)
    {
        foreach (var note in notes)
        {
            var doc = $"{note.Scope} {note.Subject} {note.Body}";
            var lexical = HybridMemoryScorer.LexicalScore(doc, terms);
            var noteVec = note.Embedding is { Length: HybridMemoryEmbedder.LocalDimension } ? note.Embedding : HybridMemoryEmbedder.LocalDeterministicEmbed($"{note.Subject}: {note.Body}");
            var cosine = note.Embedding is not null && note.Embedding.Length == queryEmbedding.Length ? HybridMemoryScorer.Cosine(queryEmbedding, note.Embedding) : HybridMemoryScorer.Cosine(queryLocal, noteVec);
            var reached = Reached(doc, note.Entities, activated);
            if (lexical <= 0 && cosine < MinSemanticThreshold && reached <= 0) { continue; }

            var raw = (0.45 * lexical) + (0.40 * (cosine >= MinSemanticThreshold ? cosine : 0)) + (0.20 * reached);
            var score = raw * (1.0 + (note.Importance / 20.0)) * (HybridMemoryScorer.ScopeMatches(note.Scope, inferredScope) ? 1.25 : 0.9);
            if (score > 0.08) { hits.Add(new Candidate(itemScope, note.Id, note.Kind, $"[{note.Scope}] {note.Subject}: {note.Body}", score, note.RecordedAt, note.Trust == MemoryTrust.Owner)); }
        }
    }

    private static void CollectEpisodeCandidates(
        MemoryScope itemScope, MemoryEpisode[] episodes, string[] terms, float[] queryLocal, Dictionary<string, double> activated, List<Candidate> hits)
    {
        foreach (var ep in episodes)
        {
            var doc = $"{ep.Agent} {ep.Summary}";
            var lexical = HybridMemoryScorer.LexicalScore(doc, terms);
            var cosine = HybridMemoryScorer.Cosine(queryLocal, HybridMemoryEmbedder.LocalDeterministicEmbed(ep.Summary));
            var reached = Reached(doc, null, activated);
            if (lexical <= 0 && cosine < MinSemanticThreshold && reached <= 0) { continue; }

            var raw = lexical > 0 ? Math.Max(lexical, (0.55 * lexical) + (0.30 * Math.Max(0, cosine)) + (0.15 * reached)) : (0.70 * Math.Max(0, cosine)) + (0.30 * reached);
            var score = raw * (1.0 + (ep.Importance / 20.0));
            if (score > 0.08) { hits.Add(new Candidate(itemScope, ep.Id, "episode", ep.Summary, score, ep.RecordedAt, Owner: false)); }
        }
    }

    private static void CollectFactCandidates(
        MemoryScope itemScope, MemoryFact[] facts, string[] terms, float[] queryLocal, Dictionary<string, double> activated, List<Candidate> hits)
    {
        foreach (var fact in facts)
        {
            var doc = $"{fact.Subject}: {fact.Text}";
            var lexical = HybridMemoryScorer.LexicalScore(doc, terms);
            var cosine = HybridMemoryScorer.Cosine(queryLocal, HybridMemoryEmbedder.LocalDeterministicEmbed(doc));
            var reached = Reached(doc, [fact.Subject], activated);
            if (lexical <= 0 && cosine < MinSemanticThreshold && reached <= 0) { continue; }

            var raw = lexical > 0 ? Math.Max(lexical, (0.55 * lexical) + (0.30 * Math.Max(0, cosine)) + (0.15 * reached)) : (0.60 * Math.Max(0, cosine)) + (0.40 * reached);
            var score = raw * (1.0 + (fact.Importance / 20.0));
            if (score > 0.08) { hits.Add(new Candidate(itemScope, fact.Id, "fact", doc, score, fact.RecordedAt, Owner: false)); }
        }
    }

    private static Dictionary<string, double> ComputeEntityActivation(MemoryGraphEdge[] edges, string[] terms, float[] queryLocal)
    {
        var scores = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);
        if (edges.Length == 0) { return scores; }

        foreach (var entity in edges.SelectMany(static e => new[] { e.SourceEntity, e.TargetEntity }).Distinct(StringComparer.OrdinalIgnoreCase))
        {
            var lex = Math.Max(terms.Any(t => t.Contains(entity, StringComparison.OrdinalIgnoreCase)) ? 1.0 : 0.0, HybridMemoryScorer.LexicalScore(entity, terms));
            var cos = HybridMemoryScorer.Cosine(queryLocal, HybridMemoryEmbedder.LocalDeterministicEmbed(entity));
            var seed = Math.Max(lex, cos >= MinSemanticThreshold ? 0.7 * cos : 0);
            if (seed > 0) { scores[entity] = seed; }
        }

        for (var hop = 0; hop < 2 && scores.Count > 0; hop++)
        {
            foreach (var (seedEntity, seedVal) in scores.ToArray())
            {
                PropagateEdgeHop(edges, seedEntity, seedVal, scores);
            }
        }
        return scores;
    }

    private static void PropagateEdgeHop(MemoryGraphEdge[] edges, string seedEntity, double seedVal, Dictionary<string, double> scores)
    {
        foreach (var edge in edges)
        {
            var neighbor = string.Equals(edge.SourceEntity, seedEntity, StringComparison.OrdinalIgnoreCase) ? edge.TargetEntity
                : string.Equals(edge.TargetEntity, seedEntity, StringComparison.OrdinalIgnoreCase) ? edge.SourceEntity : null;
            if (neighbor is null) { continue; }
            var next = seedVal * HopDecay * Math.Clamp(edge.Weight, 0.1, 2.0);
            if (!scores.TryGetValue(neighbor, out var cur) || next > cur) { scores[neighbor] = next; }
        }
    }

    private static double Reached(string document, string[]? entities, Dictionary<string, double> activatedEntities)
    {
        double best = 0;
        foreach (var (entity, activation) in activatedEntities)
        {
            var named = (entities?.Any(e => string.Equals(e, entity, StringComparison.OrdinalIgnoreCase)) ?? false) || document.Contains(entity, StringComparison.OrdinalIgnoreCase);
            if (named && activation > best) { best = activation; }
        }
        return best;
    }

    internal sealed record Candidate(MemoryScope Scope, string Id, string Kind, string Text, double Score, DateTimeOffset RecordedAt, bool Owner);
}
