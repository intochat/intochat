using System.Security.Cryptography;
using System.Text;
using DigitalBrain;
using DigitalBrain.Capabilities;
using DigitalBrain.Neurons;
using DigitalBrain.Runtime.Orleans.Capabilities;
using DigitalBrain.State;
using IntoChat.OS.Modules.Flutter.Conversations;

namespace IntoChat.OS.Modules.AI.Memory;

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
}

[Neuron("ai.memory", State = "memory")]
internal sealed class MemoryNeuron : Neuron<MemoryState>, IMemory
{
    internal const int MaxEpisodes = 1024;
    internal const int MaxFacts = 4096;
    internal const int MaxNotes = 2048;
    private const int MaxEdges = 4096;
    private const double MinSemanticThreshold = 0.22;
    internal static readonly TimeSpan RecencyHalfLife = TimeSpan.FromDays(14);
    private const int SnippetCharacters = 240;
    private const int MaxSearchLimit = 32;
    private const int MaxTranscriptEntries = 48;
    private const int MaxTranscriptEntryCharacters = 2_000;

    private readonly IMemoryEmbedder _embedder;

    public MemoryNeuron(IMemoryEmbedder embedder)
    {
        ArgumentNullException.ThrowIfNull(embedder);
        _embedder = embedder;
    }

    // An activation holds the neuron alone, so the copy of memory the knowledge store has not seen yet is made here, not in a read.
    protected override Task OnActivate(CancellationToken cancellationToken) => SyncAsync();

    public Task<MemorySnapshot> Read()
        => Task.FromResult(new MemorySnapshot(State.Revision, State.Episodes, State.Facts)
        {
            Notes = State.Notes,
            Edges = State.Edges,
        });

    public async Task<MemoryEpisode> CaptureEpisode(string agent, string summary, int importance = 5)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(agent);
        ArgumentException.ThrowIfNullOrWhiteSpace(summary);

        var clamped = Math.Clamp(importance, 1, 10);
        // Content-addressed: a redelivered consolidation signal or a repeated capture of the same episode is one episode.
        var id = ContentId("episode", agent.Trim(), summary.Trim());
        if (State.Episodes.FirstOrDefault(e => e.Id == id) is { } known)
        {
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
        return episode;
    }

    public async Task<MemoryFact> RememberFact(string subject, string text, int importance = 5)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(subject);
        ArgumentException.ThrowIfNullOrWhiteSpace(text);

        var clamped = Math.Clamp(importance, 1, 10);
        var fact = new MemoryFact(
            ContentId("fact", subject.Trim().ToLowerInvariant(), text.Trim().ToLowerInvariant()),
            subject.Trim(),
            text.Trim(),
            clamped,
            Context.Time.GetUtcNow());
        var existing = State.Facts
            .Where(f => f.Id != fact.Id
                     && (!string.Equals(f.Subject, fact.Subject, StringComparison.OrdinalIgnoreCase)
                         || !string.Equals(f.Text, fact.Text, StringComparison.OrdinalIgnoreCase)))
            .Append(fact)
            .TakeLast(MaxFacts)
            .ToArray();
        var next = State with { Revision = State.Revision + 1, Facts = existing };
        await PersistStateAsync(next).ConfigureAwait(true);
        await SyncAsync().ConfigureAwait(true);
        if (TryGetStore() is { } store)
        {
            await store.RecordNodeAsync(ToNode(fact)).ConfigureAwait(true);
        }
        return fact;
    }

    public async Task<MemoryNote> RememberPreference(string scope, string subject, string body, int importance = 8)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(subject);
        ArgumentException.ThrowIfNullOrWhiteSpace(body);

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
            "preference",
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
        if (TryGetStore() is { } store)
        {
            await store.RecordNodeAsync(ToNode(note)).ConfigureAwait(true);
        }
        return note;
    }

    public async Task<MemoryNote> PromoteNote(string noteId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(noteId);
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
        return promoted;
    }

    public async Task<MemoryGraphEdge> LinkEntities(string sourceEntity, string relation, string targetEntity, double weight = 1.0)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sourceEntity);
        ArgumentException.ThrowIfNullOrWhiteSpace(relation);
        ArgumentException.ThrowIfNullOrWhiteSpace(targetEntity);

        var edge = new MemoryGraphEdge(
            sourceEntity.Trim(),
            targetEntity.Trim(),
            relation.Trim(),
            Math.Clamp(weight, 0.1, 2.0));

        var updatedEdges = State.Edges
            .Where(e => !(string.Equals(e.SourceEntity, edge.SourceEntity, StringComparison.OrdinalIgnoreCase)
                && string.Equals(e.TargetEntity, edge.TargetEntity, StringComparison.OrdinalIgnoreCase)
                && string.Equals(e.Relation, edge.Relation, StringComparison.OrdinalIgnoreCase)))
            .Append(edge)
            .TakeLast(MaxEdges)
            .ToArray();

        var next = State with { Revision = State.Revision + 1, Edges = updatedEdges };
        await PersistStateAsync(next).ConfigureAwait(true);

        if (TryGetStore() is { } store)
        {
            await store.RecordNodeAsync(new KnowledgeNode(edge.SourceEntity, edge.SourceEntity, "entity", new Dictionary<string, string>(StringComparer.Ordinal), null, 5, Context.Time.GetUtcNow())).ConfigureAwait(true);
            await store.RecordNodeAsync(new KnowledgeNode(edge.TargetEntity, edge.TargetEntity, "entity", new Dictionary<string, string>(StringComparer.Ordinal), null, 5, Context.Time.GetUtcNow())).ConfigureAwait(true);
            await store.RecordEdgeAsync(new KnowledgeEdge(edge.SourceEntity, edge.TargetEntity, edge.Relation, edge.Weight, null, Context.Time.GetUtcNow())).ConfigureAwait(true);
        }

        return edge;
    }

    public async Task<MemoryRecallHit[]> Recall(string query, int limit = 5)
    {
        if (string.IsNullOrWhiteSpace(query) || limit <= 0)
        {
            return [];
        }

        var pack = await RecallPack(query, activeScope: null, limit).ConfigureAwait(true);
        return pack.RecalledItems;
    }

    // [ReadOnlyCall, Interleaves]: it may run beside a write turn and for a read-only caller, so it writes nothing. The one-time copy
    // of memory into the knowledge store happens when the neuron activates (OnActivate) and on RememberFact.
    public async Task<MemoryRecallPack> RecallPack(string query, string? activeScope = null, int limit = 5)
    {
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

        return new MemoryRecallPack(ownerRules, ordered);
    }

    // Every local item that matches the query: BM25-style lexical overlap, cosine similarity and 2-hop entity activation, then
    // personalized PageRank from this scope's own knowledge store, whose hit replaces the lexical hit for the same item.
    private async Task<List<Candidate>> Candidates(string query, string? inferredScope, int graphLimit)
    {
        var terms = HybridMemoryScorer.Tokenize(query);
        var queryEmbedding = await _embedder.EmbedAsync(query).ConfigureAwait(true);
        var queryLocalEmbedding = queryEmbedding.Length == HybridMemoryEmbedder.LocalDimension
            ? queryEmbedding
            : HybridMemoryEmbedder.LocalDeterministicEmbed(query);

        var hits = new List<Candidate>();

        // 1. Hybrid score over Notes (BM25 lexical + cosine similarity + 2-hop entity graph activation).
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
            var graph = HybridMemoryScorer.GraphActivation(doc, note.Entities, terms, State.Edges);

            if (lexical <= 0 && cosine < MinSemanticThreshold && graph <= 0)
            {
                continue;
            }

            var raw = (0.45 * lexical) + (0.40 * cosine) + (0.15 * graph);
            var scopeBoost = HybridMemoryScorer.ScopeMatches(note.Scope, inferredScope) ? 1.25 : 0.9;
            var score = raw * (1.0 + (note.Importance / 20.0)) * scopeBoost;
            if (score > 0.08)
            {
                hits.Add(new Candidate(note.Id, note.Kind, $"[{note.Scope}] {note.Subject}: {note.Body}", score, note.RecordedAt, note.Trust == MemoryTrust.Owner));
            }
        }

        // 2. Hybrid score over Facts.
        foreach (var fact in State.Facts)
        {
            var doc = $"{fact.Subject} {fact.Text}";
            var lexical = HybridMemoryScorer.LexicalScore(doc, terms);
            var factVec = HybridMemoryEmbedder.LocalDeterministicEmbed(doc);
            var cosine = HybridMemoryScorer.Cosine(queryLocalEmbedding, factVec);
            var graph = HybridMemoryScorer.GraphActivation(doc, null, terms, State.Edges);

            if (lexical <= 0 && cosine < MinSemanticThreshold && graph <= 0)
            {
                continue;
            }

            var raw = lexical > 0
                ? Math.Max(lexical, (0.55 * lexical) + (0.30 * cosine) + (0.15 * graph))
                : (0.70 * cosine) + (0.30 * graph);
            var score = raw * (1.0 + (fact.Importance / 20.0));
            if (score > 0.08)
            {
                hits.Add(new Candidate(fact.Id, "fact", $"{fact.Subject}: {fact.Text}", score, fact.RecordedAt, Owner: false));
            }
        }

        // 3. Hybrid score over Episodes.
        foreach (var episode in State.Episodes)
        {
            var doc = $"{episode.Agent} {episode.Summary}";
            var lexical = HybridMemoryScorer.LexicalScore(doc, terms);
            var epVec = HybridMemoryEmbedder.LocalDeterministicEmbed(episode.Summary);
            var cosine = HybridMemoryScorer.Cosine(queryLocalEmbedding, epVec);
            var graph = HybridMemoryScorer.GraphActivation(doc, null, terms, State.Edges);

            if (lexical <= 0 && cosine < MinSemanticThreshold && graph <= 0)
            {
                continue;
            }

            var raw = lexical > 0
                ? Math.Max(lexical, (0.55 * lexical) + (0.30 * cosine) + (0.15 * graph))
                : (0.70 * cosine) + (0.30 * graph);
            var score = raw * (1.0 + (episode.Importance / 20.0));
            if (score > 0.08)
            {
                hits.Add(new Candidate(episode.Id, "episode", episode.Summary, score, episode.RecordedAt, Owner: false));
            }
        }

        // 4. Graph hits from the knowledge store replace the lexical hit for the same fact and add facts reached by relations.
        if (TryGetStore() is { } store)
        {
            foreach (var hit in await store.SemanticSearchAsync(query, graphLimit).ConfigureAwait(true))
            {
                var known = hits.FirstOrDefault(h => h.Id == hit.Node.Id);
                hits.RemoveAll(h => h.Id == hit.Node.Id);
                var text = hit.AssociativePath is { Count: > 1 } path ? $"{hit.Node.Label} (via {string.Join(" → ", path)})" : hit.Node.Label;
                hits.Add(new Candidate(hit.Node.Id, "fact", text, hit.RelevanceScore, known?.RecordedAt ?? hit.Node.CreatedAt, known?.Owner ?? false));
            }
        }

        return hits;
    }

    private sealed record Candidate(string Id, string Kind, string Text, double Score, DateTimeOffset RecordedAt, bool Owner);

    // Rung 1. Owner-confirmed items outrank agent-written ones, and an item loses half its recency weight every 14 days
    // (down to a floor, so an old owner rule still surfaces). Each lattice scope is asked for its own hits only.
    public async Task<MemorySearchHit[]> Search(string query, int limit = 8, bool ownScopeOnly = false)
    {
        if (string.IsNullOrWhiteSpace(query) || limit <= 0)
        {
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
                hits.AddRange(await Get<IMemory>(new NeuronId(Id.Brain, "ai.memory", scope)).Search(query, bounded, ownScopeOnly: true).ConfigureAwait(true));
            }
        }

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

            return await Get<IMemory>(new NeuronId(Id.Brain, "ai.memory", scope)).Expand(hitRef, neighbors).ConfigureAwait(true);
        }

        var count = Math.Clamp(neighbors, 0, 12);
        if (State.Notes.FirstOrDefault(n => n.Id == itemId) is { } note)
        {
            var keys = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { note.Subject };
            foreach (var entity in note.Entities ?? []) { keys.Add(entity); }
            return new MemoryExpansion(hitRef, Id.Key, note.Kind, $"[{note.Scope}] {note.Subject}: {note.Body}", Linked(itemId, keys, count));
        }

        if (State.Facts.FirstOrDefault(f => f.Id == itemId) is { } fact)
        {
            return new MemoryExpansion(hitRef, Id.Key, "fact", $"{fact.Subject}: {fact.Text}",
                Linked(itemId, new HashSet<string>(StringComparer.OrdinalIgnoreCase) { fact.Subject }, count));
        }

        if (State.Episodes.FirstOrDefault(e => e.Id == itemId) is { } episode)
        {
            // An episode's neighbours are the same agent's episodes nearest to it in time.
            MemorySearchHit[] around = [.. State.Episodes
                .Where(e => e.Id != episode.Id && string.Equals(e.Agent, episode.Agent, StringComparison.Ordinal))
                .OrderBy(e => Math.Abs((e.RecordedAt - episode.RecordedAt).Ticks))
                .Take(count)
                .Select(e => new MemorySearchHit(RefOf(Id.Key, e.Id), Id.Key, "episode", Snippet(e.Summary), e.Importance, e.RecordedAt))];
            return new MemoryExpansion(hitRef, Id.Key, "episode", episode.Summary, around);
        }

        if (TryGetStore() is { } store && await store.GetAsync(itemId).ConfigureAwait(true) is { } node)
        {
            return new MemoryExpansion(hitRef, Id.Key, node.Type, node.Label, []);
        }

        throw new KeyNotFoundException($"Memory item '{hitRef}' was not found.");
    }

    // Items that share a subject or entity with the opened one, or sit one graph edge away from it.
    private MemorySearchHit[] Linked(string selfId, HashSet<string> keys, int count)
    {
        foreach (var edge in State.Edges)
        {
            if (keys.Contains(edge.SourceEntity)) { keys.Add(edge.TargetEntity); }
            else if (keys.Contains(edge.TargetEntity)) { keys.Add(edge.SourceEntity); }
        }

        var linked = new List<MemorySearchHit>();
        foreach (var note in State.Notes)
        {
            if (note.Id != selfId && (keys.Contains(note.Subject) || (note.Entities ?? []).Any(keys.Contains)))
            {
                linked.Add(new MemorySearchHit(RefOf(Id.Key, note.Id), Id.Key, note.Kind, Snippet($"[{note.Scope}] {note.Subject}: {note.Body}"), note.Importance, note.RecordedAt));
            }
        }

        foreach (var fact in State.Facts)
        {
            if (fact.Id != selfId && keys.Contains(fact.Subject))
            {
                linked.Add(new MemorySearchHit(RefOf(Id.Key, fact.Id), Id.Key, "fact", Snippet($"{fact.Subject}: {fact.Text}"), fact.Importance, fact.RecordedAt));
            }
        }

        return [.. linked.OrderByDescending(h => h.Score).ThenByDescending(h => h.RecordedAt).Take(count)];
    }

    // Rung 3. Only a caller of this brain, only an owner-trusted thread, and only a thread this scope belongs to:
    // an agent overlay reads the threads its agent is seated in, a squad scope its own room, an app scope none.
    public async Task<MemoryTranscript> ReadTranscript(string conversationId, string turnId, int around = 1)
    {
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

    // Each scope has its own knowledge store keyed like the scope, so a specialist, squad or app graph is never the host graph
    // (only the baseline store, keyed "memory", feeds the brain graph). A malformed scoped key gets no store at all.
    private IKnowledgeStore? TryGetStore()
    {
        string storeKey;
        if (MemoryScopes.TryParse(Id.Key, out var kind, out _))
        {
            storeKey = kind == MemoryScopeKind.BrainSystem ? KnowledgeGraphSource.StoreKey : Id.Key;
        }
        else if (Id.Key.StartsWith("memory/", StringComparison.Ordinal))
        {
            return null;
        }
        else
        {
            storeKey = KnowledgeGraphSource.StoreKey;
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

    private async Task SyncAsync()
    {
        // Nothing to copy yet: the flag stays unset rather than costing a write on every fresh activation.
        if (State.Synced || (State.Facts.Length == 0 && State.Notes.Length == 0 && State.Edges.Length == 0) || TryGetStore() is not { } store) { return; }
        foreach (var fact in State.Facts)
        {
            await store.RecordNodeAsync(ToNode(fact)).ConfigureAwait(true);
        }
        foreach (var note in State.Notes)
        {
            await store.RecordNodeAsync(ToNode(note)).ConfigureAwait(true);
        }
        foreach (var edge in State.Edges)
        {
            await store.RecordNodeAsync(new KnowledgeNode(edge.SourceEntity, edge.SourceEntity, "entity", new Dictionary<string, string>(StringComparer.Ordinal), null, 5, Context.Time.GetUtcNow())).ConfigureAwait(true);
            await store.RecordNodeAsync(new KnowledgeNode(edge.TargetEntity, edge.TargetEntity, "entity", new Dictionary<string, string>(StringComparer.Ordinal), null, 5, Context.Time.GetUtcNow())).ConfigureAwait(true);
            await store.RecordEdgeAsync(new KnowledgeEdge(edge.SourceEntity, edge.TargetEntity, edge.Relation, edge.Weight, null, Context.Time.GetUtcNow())).ConfigureAwait(true);
        }
        var next = State with { Revision = State.Revision + 1, Synced = true };
        await PersistStateAsync(next).ConfigureAwait(true);
    }

    private static KnowledgeNode ToNode(MemoryFact fact)
        => new(fact.Id, $"{fact.Subject}: {fact.Text}", "fact",
            new Dictionary<string, string>(StringComparer.Ordinal) { ["subject"] = fact.Subject }, null, fact.Importance, fact.RecordedAt);

    private static KnowledgeNode ToNode(MemoryNote note)
        => new(note.Id, $"[{note.Scope}] {note.Subject}: {note.Body}", "fact",
            new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["subject"] = note.Subject,
                ["scope"] = note.Scope,
                ["trust"] = note.Trust.ToString(),
            },
            null,
            note.Importance,
            note.RecordedAt);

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
