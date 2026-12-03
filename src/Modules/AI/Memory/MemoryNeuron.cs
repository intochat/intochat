using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using DigitalBrain;
using DigitalBrain.Capabilities;
using DigitalBrain.Kernel;
using DigitalBrain.Neurons;
using DigitalBrain.Runtime.Orleans.Capabilities;
using DigitalBrain.State;
using IntoChat.OS.Modules.Flutter.Conversations;

namespace IntoChat.OS.Modules.AI.Memory;

// Facts and Edges are what a scope kept before its knowledge store became the one home of facts and entity links. They are read
// once into the store (GraphImported) and kept, never written again; Synced marked the earlier copy and is no longer read.
[ExportableState]
internal sealed record MemoryState(
    long Revision,
    MemoryEpisode[] Episodes,
    MemoryFact[] Facts,
    bool Synced = false)
{
    public MemoryState() : this(0, [], []) { }

    public MemoryNote[] Notes { get; init; } = [];
    public MemoryGraphEdge[] Edges { get; init; } = [];
    public bool GraphImported { get; init; }
}

[Neuron("ai.memory", State = "memory")]
internal sealed class MemoryNeuron : Neuron<MemoryState>, IMemory
{
    // The key of the knowledge store a brain-system or unscoped memory uses.
    internal const string BaselineStoreKey = "memory";
    internal const int MaxEpisodes = 1024;
    internal const int MaxNotes = 2048;
    private const double MinSemanticThreshold = 0.22;
    private const double HopDecay = 0.65;
    internal static readonly TimeSpan RecencyHalfLife = TimeSpan.FromDays(14);
    private const int SnippetCharacters = 240;
    private const int MaxSearchLimit = 32;
    private const int MaxTranscriptEntries = 48;
    private const int MaxTranscriptEntryCharacters = 2_000;

    private const string FactType = "fact";
    private const string EntityType = "entity";
    private const string SubjectProperty = "subject";
    // Only the copies of notes an earlier version put in the store carry a trust property.
    private const string NoteTrustProperty = "trust";

    private readonly IMemoryEmbedder _embedder;
    private readonly IBrainActivityTap? _activityTap;

    public MemoryNeuron(IMemoryEmbedder embedder, IBrainActivityTap? activityTap = null)
    {
        ArgumentNullException.ThrowIfNull(embedder);
        _embedder = embedder;
        _activityTap = activityTap;
    }

    // An activation holds the neuron alone, so the one-time import of facts and edges kept before the store owned them is made here, not in a read.
    protected override Task OnActivate(CancellationToken cancellationToken) => ImportLegacyGraphAsync();

    public async Task<MemorySnapshot> Read()
    {
        var start = Stopwatch.GetTimestamp();
        var (facts, edges) = await GraphAsync().ConfigureAwait(true);
        RecordActivity(BrainActivityKind.MemoryRead, nameof(Read), start);
        return new MemorySnapshot(State.Revision, State.Episodes, facts)
        {
            Notes = State.Notes,
            Edges = [.. edges.Select(static e => new MemoryGraphEdge(e.SourceId, e.TargetId, e.Relation, e.Weight))],
        };
    }

    public async Task<MemorySnapshot> Export(CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        var start = Stopwatch.GetTimestamp();
        var snapshot = await Read().ConfigureAwait(true);
        RecordActivity(BrainActivityKind.MemoryRead, nameof(Export), start);
        return snapshot;
    }

    public Task<MemoryNote[]> ListRules(string? scope = null, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        var start = Stopwatch.GetTimestamp();
        var cleanScope = string.IsNullOrWhiteSpace(scope) ? null : scope.Trim();
        var rules = State.Notes
            .Where(n => cleanScope is null || string.Equals(n.Scope, cleanScope, StringComparison.OrdinalIgnoreCase))
            .OrderByDescending(static n => n.Importance)
            .ThenByDescending(static n => n.RecordedAt)
            .ToArray();
        RecordActivity(BrainActivityKind.MemoryRead, nameof(ListRules), start);
        return Task.FromResult(rules);
    }

    public async Task<MemoryFact[]> ListFacts(CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        var start = Stopwatch.GetTimestamp();
        var (facts, _) = await GraphAsync().ConfigureAwait(true);
        RecordActivity(BrainActivityKind.MemoryRead, nameof(ListFacts), start);
        return facts;
    }

    public Task<MemoryEpisode> RecordEpisode(string agent, string summary, int importance = 5)
        => CaptureEpisode(agent, summary, importance);

    public async Task<MemoryEpisode> CaptureEpisode(string agent, string summary, int importance = 5)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(agent);
        ArgumentException.ThrowIfNullOrWhiteSpace(summary);
        var start = Stopwatch.GetTimestamp();

        var clamped = Math.Clamp(importance, 1, 10);
        // Content-addressed: a redelivered consolidation signal or a repeated capture of the same episode is one episode.
        var id = ContentId("episode", agent.Trim(), summary.Trim());
        if (State.Episodes.FirstOrDefault(e => e.Id == id) is { } known)
        {
            RecordActivity(BrainActivityKind.MemoryWrite, nameof(CaptureEpisode), start);
            return known;
        }

        var episode = new MemoryEpisode(
            id,
            agent.Trim(),
            summary.Trim(),
            clamped,
            Context.Time.GetUtcNow());
        var episodes = State.Episodes.Append(episode).TakeLast(MaxEpisodes).ToArray();
        var next = State with { Revision = State.Revision + 1, Episodes = episodes };
        await PersistStateAsync(next).ConfigureAwait(true);
        RecordActivity(BrainActivityKind.MemoryWrite, nameof(CaptureEpisode), start);
        return episode;
    }

    public async Task<MemoryFact> RememberFact(string subject, string text, int importance = 5)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(subject);
        ArgumentException.ThrowIfNullOrWhiteSpace(text);
        var start = Stopwatch.GetTimestamp();

        var clamped = Math.Clamp(importance, 1, 10);
        // Content-addressed in any case, so the same fact written twice replaces its one node in the store.
        var fact = new MemoryFact(
            ContentId("fact", subject.Trim().ToLowerInvariant(), text.Trim().ToLowerInvariant()),
            subject.Trim(),
            text.Trim(),
            clamped,
            Context.Time.GetUtcNow());
        await RequireStore().RecordNodeAsync(ToNode(fact)).ConfigureAwait(true);
        await PersistStateAsync(State with { Revision = State.Revision + 1 }).ConfigureAwait(true);
        RecordActivity(BrainActivityKind.MemoryWrite, nameof(RememberFact), start);
        return fact;
    }

    public Task<MemoryNote> RememberRule(string subject, string ruleText, string scope = "owner", int importance = 9)
        => RememberNoteCoreAsync(scope, subject, ruleText, importance, "rule", nameof(RememberRule));

    public Task<MemoryNote> RememberPreference(string scope, string subject, string body, int importance = 8)
        => RememberNoteCoreAsync(scope, subject, body, importance, "preference", nameof(RememberPreference));

    private async Task<MemoryNote> RememberNoteCoreAsync(string scope, string subject, string body, int importance, string kind, string method)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(subject);
        ArgumentException.ThrowIfNullOrWhiteSpace(body);
        var start = Stopwatch.GetTimestamp();

        var normalizedScope = string.IsNullOrWhiteSpace(scope) ? "owner" : scope.Trim();
        var clamped = Math.Clamp(importance, 1, 10);
        // Caller-enforced trust: model/agent tool calls record as Agent trust until promoted by a person;
        // direct person/platform calls record as Owner trust.
        var trust = IsAgentCaller() ? MemoryTrust.Agent : MemoryTrust.Owner;
        var trimmedSubject = subject.Trim();
        var trimmedBody = body.Trim();
        var embedding = await _embedder.EmbedAsync($"{trimmedSubject}: {trimmedBody}").ConfigureAwait(true);
        var entities = ExtractEntities(normalizedScope, trimmedSubject);

        var note = new MemoryNote(
            Guid.NewGuid().ToString("N"),
            kind,
            normalizedScope,
            trust,
            trimmedSubject,
            trimmedBody,
            clamped,
            Context.Time.GetUtcNow(),
            embedding,
            entities);

        var updatedNotes = State.Notes
            .Where(existing => !(string.Equals(existing.Scope, note.Scope, StringComparison.OrdinalIgnoreCase)
                && string.Equals(existing.Subject, note.Subject, StringComparison.OrdinalIgnoreCase)
                && existing.Trust <= note.Trust))
            .Append(note)
            .TakeLast(MaxNotes)
            .ToArray();

        var next = State with { Revision = State.Revision + 1, Notes = updatedNotes };
        await PersistStateAsync(next).ConfigureAwait(true);
        RecordActivity(BrainActivityKind.MemoryWrite, method, start);
        return note;
    }

    public async Task<MemoryNote> PromoteNote(string noteId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(noteId);
        var start = Stopwatch.GetTimestamp();
        if (IsAgentCaller())
        {
            throw new DigitalBrain.Rules.RuleViolationException(
                new DigitalBrain.Rules.Rejected("PromoteNote", ["owner-only"], ["Only a person may promote a memory note to owner rule trust."]));
        }

        var target = State.Notes.FirstOrDefault(n => string.Equals(n.Id, noteId.Trim(), StringComparison.Ordinal))
            ?? throw new KeyNotFoundException($"Memory note '{noteId}' was not found.");

        var promoted = target with { Trust = MemoryTrust.Owner };
        var updatedNotes = State.Notes.Select(n => n.Id == promoted.Id ? promoted : n).ToArray();
        var next = State with { Revision = State.Revision + 1, Notes = updatedNotes };
        await PersistStateAsync(next).ConfigureAwait(true);
        RecordActivity(BrainActivityKind.MemoryWrite, nameof(PromoteNote), start);
        return promoted;
    }

    public async Task<bool> Delete(string itemId, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(itemId);
        ct.ThrowIfCancellationRequested();
        var start = Stopwatch.GetTimestamp();
        var trimmed = itemId.Trim();

        if (State.Notes.FirstOrDefault(n => string.Equals(n.Id, trimmed, StringComparison.Ordinal)) is { } note)
        {
            if (IsAgentCaller() && note.Trust == MemoryTrust.Owner)
            {
                throw new DigitalBrain.Rules.RuleViolationException(
                    new DigitalBrain.Rules.Rejected("Delete", ["owner-only"], ["Only a person may delete an owner-trusted rule."]));
            }
            var remainingNotes = State.Notes.Where(n => !string.Equals(n.Id, trimmed, StringComparison.Ordinal)).ToArray();
            await PersistStateAsync(State with { Revision = State.Revision + 1, Notes = remainingNotes }).ConfigureAwait(true);
            RecordActivity(BrainActivityKind.MemoryWrite, nameof(Delete), start);
            return true;
        }

        if (State.Episodes.Any(e => string.Equals(e.Id, trimmed, StringComparison.Ordinal)))
        {
            var remainingEpisodes = State.Episodes.Where(e => !string.Equals(e.Id, trimmed, StringComparison.Ordinal)).ToArray();
            await PersistStateAsync(State with { Revision = State.Revision + 1, Episodes = remainingEpisodes }).ConfigureAwait(true);
            RecordActivity(BrainActivityKind.MemoryWrite, nameof(Delete), start);
            return true;
        }

        if (TryGetStore() is { } store && await store.GetAsync(trimmed, ct).ConfigureAwait(true) is not null)
        {
            await store.DeleteNodeAsync(trimmed, ct).ConfigureAwait(true);
            await PersistStateAsync(State with { Revision = State.Revision + 1 }).ConfigureAwait(true);
            RecordActivity(BrainActivityKind.MemoryWrite, nameof(Delete), start);
            return true;
        }

        RecordActivity(BrainActivityKind.MemoryWrite, nameof(Delete), start);
        return false;
    }

    public async Task<MemoryGraphEdge> LinkEntities(string sourceEntity, string relation, string targetEntity, double weight = 1.0)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sourceEntity);
        ArgumentException.ThrowIfNullOrWhiteSpace(relation);
        ArgumentException.ThrowIfNullOrWhiteSpace(targetEntity);
        var start = Stopwatch.GetTimestamp();

        var edge = new MemoryGraphEdge(
            sourceEntity.Trim(),
            targetEntity.Trim(),
            relation.Trim(),
            Math.Clamp(weight, 0.1, 2.0));

        var store = RequireStore();
        var now = Context.Time.GetUtcNow();
        // An entity the store already holds keeps its label and importance; the relation is recorded either way.
        await store.AddMissingAsync([EntityNode(edge.SourceEntity, now), EntityNode(edge.TargetEntity, now)], []).ConfigureAwait(true);
        await store.RecordEdgeAsync(ToEdge(edge, now)).ConfigureAwait(true);
        await PersistStateAsync(State with { Revision = State.Revision + 1 }).ConfigureAwait(true);
        RecordActivity(BrainActivityKind.MemoryWrite, nameof(LinkEntities), start);
        return edge;
    }

    public async Task<MemoryRecallHit[]> Recall(string query, int limit = 5)
    {
        var start = Stopwatch.GetTimestamp();
        var pack = await RecallPack(query, activeScope: null, limit).ConfigureAwait(true);
        var hits = new List<MemoryRecallHit>(pack.RecalledItems.Length + pack.OwnerRules.Length);
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var item in pack.RecalledItems)
        {
            if (seen.Add(item.Id)) { hits.Add(item); }
        }
        foreach (var rule in pack.OwnerRules)
        {
            if (seen.Add(rule.Id))
            {
                hits.Add(new MemoryRecallHit(rule.Id, rule.Kind, $"[{rule.Scope}] {rule.Subject}: {rule.Body}", 1.0));
            }
        }
        RecordActivity(BrainActivityKind.MemoryRead, nameof(Recall), start);
        return [.. hits];
    }

    // [ReadOnlyCall, Interleaves]: it may run beside a write turn and for a read-only caller, so it writes nothing. The one-time import
    // of facts and edges kept before the store owned them happens when the neuron activates (OnActivate).
    public async Task<MemoryRecallPack> RecallPack(string query, string? activeScope = null, int limit = 5)
    {
        var start = Stopwatch.GetTimestamp();
        var inferredScope = string.IsNullOrWhiteSpace(activeScope) ? InferRepoScope(query) : activeScope.Trim();

        // Slot P2: Deterministic Owner-trusted rules matching global / owner / active repo scope.
        var ownerRules = State.Notes
            .Where(n => n.Trust == MemoryTrust.Owner && HybridMemoryScorer.ScopeMatches(n.Scope, inferredScope))
            .OrderByDescending(n => n.Importance)
            .ThenByDescending(n => n.RecordedAt)
            .Take(12)
            .ToArray();

        if (string.IsNullOrWhiteSpace(query) || limit <= 0)
        {
            RecordActivity(BrainActivityKind.MemoryRead, nameof(RecallPack), start);
            return new MemoryRecallPack(ownerRules, []);
        }

        var hits = (await Candidates(query, inferredScope, limit).ConfigureAwait(true))
            .Select(static c => new MemoryRecallHit(c.Id, c.Kind, c.Text, c.Score))
            .ToList();

        var ordered = hits
            .OrderByDescending(h => h.Score)
            .ThenBy(h => h.Id, StringComparer.Ordinal)
            .Take(limit)
            .ToArray();

        RecordActivity(BrainActivityKind.MemoryRead, nameof(RecallPack), start);
        return new MemoryRecallPack(ownerRules, ordered);
    }

    // Every item that matches the query. The scope's knowledge store is the one graph recall: its facts, and the entities its
    // personalized PageRank reaches, come from it as it ranks them. Notes and episodes stay in this neuron and are scored by word
    // overlap and embedding similarity, plus the store's activation of an entity they name.
    private async Task<List<Candidate>> Candidates(string query, string? inferredScope, int limit)
    {
        var terms = HybridMemoryScorer.Tokenize(query);
        var queryEmbedding = await _embedder.EmbedAsync(query).ConfigureAwait(true);
        var queryLocalEmbedding = queryEmbedding.Length == HybridMemoryEmbedder.LocalDimension
            ? queryEmbedding
            : HybridMemoryEmbedder.LocalDeterministicEmbed(query);
        var graph = await GraphRecallAsync(query, Math.Max(16, limit * 2)).ConfigureAwait(true);

        var hits = new List<Candidate>();

        foreach (var note in State.Notes)
        {
            var doc = $"{note.Scope} {note.Subject} {note.Body}";
            var lexical = HybridMemoryScorer.LexicalScore(doc, terms);
            var noteLocal = note.Embedding is { Length: HybridMemoryEmbedder.LocalDimension }
                ? note.Embedding
                : HybridMemoryEmbedder.LocalDeterministicEmbed($"{note.Subject}: {note.Body}");
            var cosine = note.Embedding is not null && note.Embedding.Length == queryEmbedding.Length
                ? HybridMemoryScorer.Cosine(queryEmbedding, note.Embedding)
                : HybridMemoryScorer.Cosine(queryLocalEmbedding, noteLocal);
            var reached = Reached(doc, note.Entities, graph);

            if (lexical <= 0 && cosine < MinSemanticThreshold && reached <= 0)
            {
                continue;
            }

            var raw = (0.45 * lexical) + (0.40 * cosine) + (0.15 * reached);
            var scopeBoost = HybridMemoryScorer.ScopeMatches(note.Scope, inferredScope) ? 1.25 : 0.9;
            var score = raw * (1.0 + (note.Importance / 20.0)) * scopeBoost;
            if (score > 0.08)
            {
                hits.Add(new Candidate(note.Id, note.Kind, $"[{note.Scope}] {note.Subject}: {note.Body}", score, note.RecordedAt, note.Trust == MemoryTrust.Owner));
            }
        }

        foreach (var episode in State.Episodes)
        {
            var doc = $"{episode.Agent} {episode.Summary}";
            var lexical = HybridMemoryScorer.LexicalScore(doc, terms);
            var epVec = HybridMemoryEmbedder.LocalDeterministicEmbed(episode.Summary);
            var cosine = HybridMemoryScorer.Cosine(queryLocalEmbedding, epVec);
            var reached = Reached(doc, null, graph);

            if (lexical <= 0 && cosine < MinSemanticThreshold && reached <= 0)
            {
                continue;
            }

            var raw = lexical > 0
                ? Math.Max(lexical, (0.55 * lexical) + (0.30 * cosine) + (0.15 * reached))
                : (0.70 * cosine) + (0.30 * reached);
            var score = raw * (1.0 + (episode.Importance / 20.0));
            if (score > 0.08)
            {
                hits.Add(new Candidate(episode.Id, "episode", episode.Summary, score, episode.RecordedAt, Owner: false));
            }
        }

        // A note is this neuron's own, with its trust, so the copy of it an earlier version put in the store is never a second hit.
        foreach (var hit in graph)
        {
            if (IsNoteCopy(hit.Node) || hits.Exists(h => h.Id == hit.Node.Id))
            {
                continue;
            }

            var text = hit.AssociativePath is { Count: > 1 } path ? $"{hit.Node.Label} (via {string.Join(" → ", path)})" : hit.Node.Label;
            hits.Add(new Candidate(hit.Node.Id, FactType, text, hit.RelevanceScore, hit.Node.CreatedAt, Owner: false));
        }

        return hits;
    }

    // How strongly the store's graph recall reached an entity this item names (one of its entities, or the entity's id in its text):
    // 1 for an entity the query itself matched, times 0.65 for each relation on the store's path from such an entity.
    private static double Reached(string document, string[]? entities, IReadOnlyList<KnowledgeRecallHit> graph)
    {
        double best = 0;
        foreach (var hit in graph)
        {
            if (!string.Equals(hit.Node.Type, EntityType, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            var id = hit.Node.Id;
            var named = (entities?.Any(e => string.Equals(e, id, StringComparison.OrdinalIgnoreCase)) ?? false)
                || document.Contains(id, StringComparison.OrdinalIgnoreCase);
            var activation = hit.AssociativePath is { Count: > 1 } path ? Math.Pow(HopDecay, path.Count - 1) : 1.0;
            if (named && activation > best)
            {
                best = activation;
            }
        }
        return best;
    }

    private sealed record Candidate(string Id, string Kind, string Text, double Score, DateTimeOffset RecordedAt, bool Owner);

    // Rung 1. Owner-confirmed items outrank agent-written ones, and an item loses half its recency weight every 14 days
    // (down to a floor, so an old owner rule still surfaces). Each lattice scope is asked for its own hits only.
    public async Task<MemorySearchHit[]> Search(string query, int limit = 8, bool ownScopeOnly = false)
    {
        var start = Stopwatch.GetTimestamp();
        if (string.IsNullOrWhiteSpace(query) || limit <= 0)
        {
            RecordActivity(BrainActivityKind.MemoryRead, nameof(Search), start);
            return [];
        }

        var bounded = Math.Min(limit, MaxSearchLimit);
        var now = Context.Time.GetUtcNow();
        var hits = (await Candidates(query, InferRepoScope(query), bounded).ConfigureAwait(true))
            .Select(c => new MemorySearchHit(
                RefOf(Id.Key, c.Id),
                Id.Key,
                c.Kind,
                Snippet(c.Text),
                Ranked(c.Score, c.Owner, c.RecordedAt, now),
                c.RecordedAt))
            .ToList();

        if (!ownScopeOnly)
        {
            foreach (var scope in MemoryScopes.ReadLattice(Id.Key).Skip(1))
            {
                hits.AddRange(await Brain.Get<IMemory>(scope).Search(query, bounded, ownScopeOnly: true).ConfigureAwait(true));
            }
        }

        RecordActivity(BrainActivityKind.MemoryRead, nameof(Search), start);
        return [.. hits
            .OrderByDescending(h => h.Score)
            .ThenBy(h => h.Ref, StringComparer.Ordinal)
            .Take(bounded)];
    }

    internal static double Ranked(double score, bool owner, DateTimeOffset recordedAt, DateTimeOffset now)
    {
        var ageDays = Math.Max(0, (now - recordedAt).TotalDays);
        var recency = 0.35 + (0.65 * Math.Pow(0.5, ageDays / RecencyHalfLife.TotalDays));
        var authority = owner ? 1.2 : 1.0;
        return score * recency * authority;
    }

    // Rung 2. A ref names its scope: one outside this memory's lattice is refused, one inside it is opened by its own scope.
    public async Task<MemoryExpansion> Expand(string hitRef, int neighbors = 4)
    {
        var start = Stopwatch.GetTimestamp();
        if (!TryParseRef(hitRef, out var scope, out var itemId))
        {
            throw new ArgumentException($"'{hitRef}' is not a memory search ref ('{{scope}}#{{id}}').", nameof(hitRef));
        }

        if (!string.Equals(scope, Id.Key, StringComparison.Ordinal))
        {
            if (!MemoryScopes.CanRead(Id.Key, scope))
            {
                throw new UnauthorizedAccessException($"Memory scope '{Id.Key}' cannot read '{scope}'.");
            }

            var delegated = await Brain.Get<IMemory>(scope).Expand(hitRef, neighbors).ConfigureAwait(true);
            RecordActivity(BrainActivityKind.MemoryRead, nameof(Expand), start);
            return delegated;
        }

        var count = Math.Clamp(neighbors, 0, 12);
        if (State.Episodes.FirstOrDefault(e => e.Id == itemId) is { } episode)
        {
            // An episode's neighbours are the same agent's episodes nearest to it in time.
            MemorySearchHit[] around = [.. State.Episodes
                .Where(e => e.Id != episode.Id && string.Equals(e.Agent, episode.Agent, StringComparison.Ordinal))
                .OrderBy(e => Math.Abs((e.RecordedAt - episode.RecordedAt).Ticks))
                .Take(count)
                .Select(e => new MemorySearchHit(RefOf(Id.Key, e.Id), Id.Key, "episode", Snippet(e.Summary), e.Importance, e.RecordedAt))];
            RecordActivity(BrainActivityKind.MemoryRead, nameof(Expand), start);
            return new MemoryExpansion(hitRef, Id.Key, "episode", episode.Summary, around);
        }

        var (facts, edges) = await GraphAsync().ConfigureAwait(true);
        if (State.Notes.FirstOrDefault(n => n.Id == itemId) is { } note)
        {
            var keys = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { note.Subject };
            foreach (var entity in note.Entities ?? []) { keys.Add(entity); }
            RecordActivity(BrainActivityKind.MemoryRead, nameof(Expand), start);
            return new MemoryExpansion(hitRef, Id.Key, note.Kind, $"[{note.Scope}] {note.Subject}: {note.Body}", Linked(itemId, keys, count, facts, edges));
        }

        if (facts.FirstOrDefault(f => f.Id == itemId) is { } fact)
        {
            RecordActivity(BrainActivityKind.MemoryRead, nameof(Expand), start);
            return new MemoryExpansion(hitRef, Id.Key, FactType, $"{fact.Subject}: {fact.Text}",
                Linked(itemId, new HashSet<string>(StringComparer.OrdinalIgnoreCase) { fact.Subject }, count, facts, edges));
        }

        if (await StoreNodeAsync(itemId).ConfigureAwait(true) is { } node)
        {
            RecordActivity(BrainActivityKind.MemoryRead, nameof(Expand), start);
            return new MemoryExpansion(hitRef, Id.Key, node.Type, node.Label, []);
        }

        throw new KeyNotFoundException($"Memory item '{hitRef}' was not found.");
    }

    // Items that share a subject or entity with the opened one, or sit one graph edge away from it.
    private MemorySearchHit[] Linked(string selfId, HashSet<string> keys, int count, MemoryFact[] facts, KnowledgeEdge[] edges)
    {
        foreach (var edge in edges)
        {
            if (keys.Contains(edge.SourceId)) { keys.Add(edge.TargetId); }
            else if (keys.Contains(edge.TargetId)) { keys.Add(edge.SourceId); }
        }

        var linked = new List<MemorySearchHit>();
        foreach (var note in State.Notes)
        {
            if (note.Id != selfId && (keys.Contains(note.Subject) || (note.Entities ?? []).Any(keys.Contains)))
            {
                linked.Add(new MemorySearchHit(RefOf(Id.Key, note.Id), Id.Key, note.Kind, Snippet($"[{note.Scope}] {note.Subject}: {note.Body}"), note.Importance, note.RecordedAt));
            }
        }

        foreach (var fact in facts)
        {
            if (fact.Id != selfId && keys.Contains(fact.Subject))
            {
                linked.Add(new MemorySearchHit(RefOf(Id.Key, fact.Id), Id.Key, FactType, Snippet($"{fact.Subject}: {fact.Text}"), fact.Importance, fact.RecordedAt));
            }
        }

        return [.. linked.OrderByDescending(h => h.Score).ThenByDescending(h => h.RecordedAt).Take(count)];
    }

    // Rung 3. Only a caller of this brain, only an owner-trusted thread, and only a thread this scope belongs to:
    // an agent overlay reads the threads its agent is seated in, a squad scope its own room, an app scope none.
    public async Task<MemoryTranscript> ReadTranscript(string conversationId, string turnId, int around = 1)
    {
        var start = Stopwatch.GetTimestamp();
        RequireSameBrain();
        ArgumentException.ThrowIfNullOrWhiteSpace(turnId);
        if (!ConversationId.TryParse(conversationId, out var convId))
        {
            throw new ArgumentException($"Invalid conversation id '{conversationId}'.", nameof(conversationId));
        }

        if (!MemoryScopes.TryParse(Id.Key, out var kind, out var owner) || kind == MemoryScopeKind.AppMemory)
        {
            throw new UnauthorizedAccessException($"Memory scope '{Id.Key}' cannot read conversation transcripts.");
        }

        if (kind == MemoryScopeKind.SquadShared && !string.Equals(owner, convId.Value, StringComparison.Ordinal))
        {
            throw new UnauthorizedAccessException($"Squad memory '{Id.Key}' reads only its own room.");
        }

        var view = await Get<IConversation>(new NeuronId(Id.Brain, IConversation.Type, IConversation.KeyOf(convId))).Read().ConfigureAwait(true);
        if (view.TrustPosture != ThreadTrustPosture.OwnerTrusted)
        {
            throw new UnauthorizedAccessException("Transcripts are read only from owner-trusted conversations.");
        }

        if (kind == MemoryScopeKind.AgentOverlay
            && !view.SeatedAgents.Any(a => string.Equals(a.AgentId, "agent-" + owner, StringComparison.Ordinal)))
        {
            throw new UnauthorizedAccessException($"Agent memory '{Id.Key}' reads only conversations its agent is seated in.");
        }

        var turn = turnId.Trim();
        var runs = view.Entries
            .Select(e => EntryIds.RunOf(e.Id))
            .OfType<string>()
            .Distinct(StringComparer.Ordinal)
            .ToList();
        var index = runs.IndexOf(turn);
        if (index < 0)
        {
            throw new KeyNotFoundException($"Turn '{turn}' was not found in conversation '{convId.Value}'.");
        }

        var span = Math.Clamp(around, 0, 3);
        var window = runs.Skip(Math.Max(0, index - span)).Take(index - Math.Max(0, index - span) + span + 1).ToHashSet(StringComparer.Ordinal);
        var entries = view.Entries
            .Where(e => EntryIds.RunOf(e.Id) is { } run && window.Contains(run))
            .Select(ToTranscriptEntry)
            .Where(static e => e.Text.Length > 0)
            .ToList();
        var truncated = entries.Count > MaxTranscriptEntries || entries.Any(static e => e.Text.Length > MaxTranscriptEntryCharacters);
        RecordActivity(BrainActivityKind.MemoryRead, nameof(ReadTranscript), start);
        return new MemoryTranscript(
            convId.Value,
            turn,
            [.. entries.Take(MaxTranscriptEntries).Select(static e => e.Text.Length > MaxTranscriptEntryCharacters ? e with { Text = e.Text[..MaxTranscriptEntryCharacters] } : e)],
            truncated);
    }

    private static MemoryTranscriptEntry ToTranscriptEntry(ConversationEntry entry)
    {
        var speaker = entry.By switch
        {
            Participant.Human human => human.Account.Value,
            Participant.Assistant assistant => assistant.AgentId,
            _ => "unknown",
        };
        var text = entry switch
        {
            Said { Deleted: true } => string.Empty,
            Said said => said.Text,
            Called called => $"(tool call {called.Tool}) {called.ArgsJson}",
            Returned returned => $"(tool result {returned.Tool}, {(returned.Ok ? "ok" : "failed")}) {returned.ResultJson}",
            Summarized summarized => "(summary) " + summarized.Summary,
            _ => string.Empty,
        };
        return new MemoryTranscriptEntry(entry.Id.Value, speaker, entry.At, text);
    }

    internal static string RefOf(string scope, string id) => scope + "#" + id;

    internal static bool TryParseRef(string? hitRef, out string scope, out string id)
    {
        scope = string.Empty;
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

        scope = hitRef[..hash].Trim();
        id = hitRef[(hash + 1)..].Trim();
        return MemoryScopes.IsValid(scope) && id.Length > 0;
    }

    private static string Snippet(string text) => text.Length <= SnippetCharacters ? text : text[..SnippetCharacters] + "…";

    // SHA-256 over the item's identity, so the same fact or episode written twice is one item.
    internal static string ContentId(string kind, params string[] parts)
    {
        var bytes = SHA256.HashData(Encoding.UTF8.GetBytes(kind + "\u001f" + string.Join('\u001f', parts)));
        return Convert.ToHexStringLower(bytes.AsSpan(0, 16));
    }

    private Task PersistStateAsync(MemoryState next) => Save(next, new MemoryChanged(next.Revision, next.Episodes.Length, next.Facts.Length)
    {
        NoteCount = next.Notes.Length,
    });

    // Each scope has its own knowledge store keyed like the scope, so a specialist, squad or app graph is never the host graph;
    // the brain-system scope and an unscoped memory share the baseline store. A malformed scoped key gets no store at all.
    private IKnowledgeStore? TryGetStore()
    {
        string storeKey;
        if (MemoryScopes.TryParse(Id.Key, out var kind, out _))
        {
            storeKey = kind == MemoryScopeKind.BrainSystem ? BaselineStoreKey : Id.Key;
        }
        else if (Id.Key.StartsWith("memory/", StringComparison.Ordinal))
        {
            return null;
        }
        else
        {
            storeKey = BaselineStoreKey;
        }

        try
        {
            return Get<IKnowledgeStore>(new NeuronId(Id.Brain, "ai.knowledge-store", storeKey));
        }
        catch (InvalidOperationException)
        {
            return null;
        }
    }

    private IKnowledgeStore RequireStore()
        => TryGetStore() ?? throw new InvalidOperationException($"Memory scope '{Id.Key}' has no knowledge store, so it keeps no facts or entity links.");

    // The store checks the stamped caller again. A grant on this memory admits only the store calls this memory makes on the caller's
    // behalf (GrantRules: the hop's Via is this scope), never the caller's own direct calls to the store. Only a caller let in here some
    // other way (none today) would be refused the store; it reads memory without the graph rather than not at all.

    // This scope's facts and relations as its store holds them; with no store, the facts it kept before the store owned them.
    private async Task<(MemoryFact[] Facts, KnowledgeEdge[] Edges)> GraphAsync()
    {
        if (TryGetStore() is not { } store)
        {
            return (State.Facts, []);
        }

        KnowledgeGraphView view;
        try
        {
            view = await store.GetGraphViewAsync(null, 0).ConfigureAwait(true);
        }
        catch (UnauthorizedAccessException)
        {
            return ([], []);
        }

        MemoryFact[] facts = [.. view.Nodes.Where(IsFact).OrderBy(static n => n.CreatedAt).Select(ToFact)];
        return (facts, [.. view.Edges]);
    }

    private async Task<IReadOnlyList<KnowledgeRecallHit>> GraphRecallAsync(string query, int limit)
    {
        try
        {
            return TryGetStore() is { } store ? await store.SemanticSearchAsync(query, limit).ConfigureAwait(true) : [];
        }
        catch (UnauthorizedAccessException)
        {
            return [];
        }
    }

    private async Task<KnowledgeNode?> StoreNodeAsync(string id)
    {
        try
        {
            return TryGetStore() is { } store ? await store.GetAsync(id).ConfigureAwait(true) : null;
        }
        catch (UnauthorizedAccessException)
        {
            return null;
        }
    }

    // Before the store was the one home of facts and entity links, a scope kept them in its own state as well. They are copied into
    // the store once, adding only what it does not hold (nothing it has is overwritten and nothing deleted since comes back), and are
    // left in place, so nothing is dropped. Notes are this neuron's own, with their trust, and are not copied.
    private async Task ImportLegacyGraphAsync()
    {
        // Nothing to import: the flag stays unset rather than costing a write on every fresh activation.
        if (State.GraphImported || (State.Facts.Length == 0 && State.Edges.Length == 0) || TryGetStore() is not { } store) { return; }
        var now = Context.Time.GetUtcNow();
        KnowledgeNode[] nodes = [.. State.Facts.Select(ToNode), .. State.Edges.SelectMany(e => new[] { EntityNode(e.SourceEntity, now), EntityNode(e.TargetEntity, now) })];
        KnowledgeEdge[] edges = [.. State.Edges.Select(e => ToEdge(e, now))];
        try
        {
            await store.AddMissingAsync(nodes, edges).ConfigureAwait(true);
        }
        catch (UnauthorizedAccessException)
        {
            // Activated by a caller its store refuses: the flag stays unset, so an activation by one it admits imports them.
            return;
        }
        var next = State with { Revision = State.Revision + 1, GraphImported = true };
        await PersistStateAsync(next).ConfigureAwait(true);
    }

    private static KnowledgeNode ToNode(MemoryFact fact)
        => new(fact.Id, $"{fact.Subject}: {fact.Text}", FactType,
            new Dictionary<string, string>(StringComparer.Ordinal) { [SubjectProperty] = fact.Subject }, null, fact.Importance, fact.RecordedAt);

    private static bool IsFact(KnowledgeNode node)
        => string.Equals(node.Type, FactType, StringComparison.Ordinal)
            && node.Properties.ContainsKey(SubjectProperty)
            && !IsNoteCopy(node);

    private static bool IsNoteCopy(KnowledgeNode node) => node.Properties.ContainsKey(NoteTrustProperty);

    private static MemoryFact ToFact(KnowledgeNode node)
    {
        var subject = node.Properties[SubjectProperty];
        var prefix = subject + ": ";
        var text = node.Label.StartsWith(prefix, StringComparison.Ordinal) ? node.Label[prefix.Length..] : node.Label;
        return new MemoryFact(node.Id, subject, text, (int)Math.Clamp(Math.Round(node.Importance), 1, 10), node.CreatedAt);
    }

    private static KnowledgeNode EntityNode(string entity, DateTimeOffset now)
        => new(entity, entity, EntityType, new Dictionary<string, string>(StringComparer.Ordinal), null, 5, now);

    private static KnowledgeEdge ToEdge(MemoryGraphEdge edge, DateTimeOffset now)
        => new(edge.SourceEntity, edge.TargetEntity, edge.Relation, edge.Weight, null, now);

    private bool IsAgentCaller() => Context.Caller?.Actor is DigitalBrain.Access.Actor.Agent;

    private static string[] ExtractEntities(string scope, string subject)
    {
        var list = new List<string>();
        if (!string.IsNullOrWhiteSpace(scope) && !string.Equals(scope, "owner", StringComparison.OrdinalIgnoreCase) && !string.Equals(scope, "global", StringComparison.OrdinalIgnoreCase))
        {
            list.Add(scope);
        }
        if (!string.IsNullOrWhiteSpace(subject))
        {
            list.Add(subject);
        }
        return [.. list.Distinct(StringComparer.OrdinalIgnoreCase)];
    }

    private void RecordActivity(BrainActivityKind kind, string method, long startTimestamp, bool isError = false)
    {
        if (_activityTap is not { IsEnabled: true } tap) { return; }
        tap.Record(new BrainActivityEvent(
            kind,
            Id.Brain,
            SourceNeuron: null,
            Id,
            "ai.memory",
            method,
            TraceId: null,
            (long)Stopwatch.GetElapsedTime(startTimestamp).TotalMicroseconds,
            isError,
            Context.Time.GetUtcNow()));
    }

    private static string? InferRepoScope(string? query)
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
}
