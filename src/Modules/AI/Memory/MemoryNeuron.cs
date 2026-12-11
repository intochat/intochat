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
using IntoChat.OS.Modules.RelateDb;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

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
    public bool GraphImported { get; init; }
}

[Neuron("ai.memory", State = "memory")]
internal sealed partial class MemoryNeuron : Neuron<MemoryState>, IMemory
{
    internal const int MaxEpisodes = 1024;
    internal const int MaxFacts = 4096;
    internal const int MaxEdges = 4096;
    internal const int MaxNotes = 2048;
    private const double MinSemanticThreshold = 0.22;
    private const double HopDecay = 0.65;
    internal static readonly TimeSpan RecencyHalfLife = TimeSpan.FromDays(14);
    private const int SnippetCharacters = 240;
    private const int MaxSearchLimit = 32;
    private const int MaxTranscriptEntries = 48;
    private const int MaxTranscriptEntryCharacters = 2_000;
    private const string FactType = "fact";

    private readonly IMemoryEmbedder _embedder;
    private readonly IBrainActivityTap? _activityTap;
    private readonly DigitalBrain.Access.EdgeAuthority? _edgeAuthority;
    private readonly ILogger _logger;

    public MemoryNeuron(
        IMemoryEmbedder embedder,
        IBrainActivityTap? activityTap = null,
        DigitalBrain.Access.EdgeAuthority? edgeAuthority = null,
        ILogger<MemoryNeuron>? logger = null)
    {
        ArgumentNullException.ThrowIfNull(embedder);
        _embedder = embedder;
        _activityTap = activityTap;
        _edgeAuthority = edgeAuthority;
        _logger = (ILogger?)logger ?? NullLogger<MemoryNeuron>.Instance;
    }

    private IDisposable? EnterModuleScope()
        => _edgeAuthority?.Enter(_edgeAuthority.Module(AIModule.ModuleName, Id.Brain));

    public Task<MemorySnapshot> Read()
    {
        var start = Stopwatch.GetTimestamp();
        RecordActivity(BrainActivityKind.MemoryRead, nameof(Read), start);
        return Task.FromResult(new MemorySnapshot(State.Revision, State.Episodes, State.Facts)
        {
            Notes = State.Notes,
            Edges = State.Edges,
        });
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

    public Task<MemoryFact[]> ListFacts(CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        var start = Stopwatch.GetTimestamp();
        RecordActivity(BrainActivityKind.MemoryRead, nameof(ListFacts), start);
        return Task.FromResult(State.Facts);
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
        await MirrorEpisodeToPersonalMemoryAsync(episode).ConfigureAwait(true);
        RecordActivity(BrainActivityKind.MemoryWrite, nameof(CaptureEpisode), start);
        return episode;
    }

    public async Task<MemoryFact> RememberFact(string subject, string text, int importance = 5)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(subject);
        ArgumentException.ThrowIfNullOrWhiteSpace(text);
        var start = Stopwatch.GetTimestamp();

        var clamped = Math.Clamp(importance, 1, 10);
        var fact = new MemoryFact(
            ContentId("fact", subject.Trim().ToLowerInvariant(), text.Trim().ToLowerInvariant()),
            subject.Trim(),
            text.Trim(),
            clamped,
            Context.Time.GetUtcNow());
        var updatedFacts = State.Facts
            .Where(f => !string.Equals(f.Id, fact.Id, StringComparison.Ordinal))
            .Append(fact)
            .TakeLast(MaxFacts)
            .ToArray();
        await PersistStateAsync(State with { Revision = State.Revision + 1, Facts = updatedFacts }).ConfigureAwait(true);
        await MirrorFactToRelateAsync(fact).ConfigureAwait(true);
        await MirrorFactToPersonalMemoryAsync(fact).ConfigureAwait(true);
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
        await MirrorNoteToRelateAsync(note).ConfigureAwait(true);
        await MirrorNoteToPersonalMemoryAsync(note).ConfigureAwait(true);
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
        await MirrorNoteToRelateAsync(promoted).ConfigureAwait(true);
        await MirrorNoteToPersonalMemoryAsync(promoted).ConfigureAwait(true);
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
            await DeleteFromRelateAsync(trimmed, ct).ConfigureAwait(true);
            await DeleteFromPersonalMemoryAsync($"note:{trimmed}", ct).ConfigureAwait(true);
            RecordActivity(BrainActivityKind.MemoryWrite, nameof(Delete), start);
            return true;
        }

        if (State.Episodes.Any(e => string.Equals(e.Id, trimmed, StringComparison.Ordinal)))
        {
            var remainingEpisodes = State.Episodes.Where(e => !string.Equals(e.Id, trimmed, StringComparison.Ordinal)).ToArray();
            await PersistStateAsync(State with { Revision = State.Revision + 1, Episodes = remainingEpisodes }).ConfigureAwait(true);
            await DeleteFromRelateAsync(trimmed, ct).ConfigureAwait(true);
            await DeleteFromPersonalMemoryAsync($"ep:{trimmed}", ct).ConfigureAwait(true);
            RecordActivity(BrainActivityKind.MemoryWrite, nameof(Delete), start);
            return true;
        }

        if (State.Facts.Any(f => string.Equals(f.Id, trimmed, StringComparison.Ordinal)))
        {
            var remainingFacts = State.Facts.Where(f => !string.Equals(f.Id, trimmed, StringComparison.Ordinal)).ToArray();
            await PersistStateAsync(State with { Revision = State.Revision + 1, Facts = remainingFacts }).ConfigureAwait(true);
            await DeleteFromRelateAsync(trimmed, ct).ConfigureAwait(true);
            await DeleteFromPersonalMemoryAsync($"fact:{trimmed}", ct).ConfigureAwait(true);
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

        var updatedEdges = State.Edges
            .Where(e => !(string.Equals(e.SourceEntity, edge.SourceEntity, StringComparison.Ordinal)
                && string.Equals(e.TargetEntity, edge.TargetEntity, StringComparison.Ordinal)
                && string.Equals(e.Relation, edge.Relation, StringComparison.OrdinalIgnoreCase)))
            .Append(edge)
            .TakeLast(MaxEdges)
            .ToArray();
        await PersistStateAsync(State with { Revision = State.Revision + 1, Edges = updatedEdges }).ConfigureAwait(true);
        await MirrorEdgeToRelateAsync(edge).ConfigureAwait(true);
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

    private async Task<List<Candidate>> Candidates(string query, string? inferredScope, int limit)
    {
        _ = limit;
        var terms = HybridMemoryScorer.Tokenize(query);
        var queryEmbedding = await _embedder.EmbedAsync(query).ConfigureAwait(true);
        var queryLocalEmbedding = queryEmbedding.Length == HybridMemoryEmbedder.LocalDimension
            ? queryEmbedding
            : HybridMemoryEmbedder.LocalDeterministicEmbed(query);
        var activatedEntities = ComputeEntityActivation(terms, queryLocalEmbedding);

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

        foreach (var episode in State.Episodes)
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

        foreach (var fact in State.Facts)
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
                hits.Add(new Candidate(fact.Id, FactType, doc, score, fact.RecordedAt, Owner: false));
            }
        }

        return hits;
    }

    private Dictionary<string, double> ComputeEntityActivation(string[] terms, float[] queryLocalEmbedding)
    {
        var scores = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);
        if (State.Edges.Length == 0) { return scores; }

        var entities = State.Edges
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
                foreach (var edge in State.Edges)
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

        if (State.Notes.FirstOrDefault(n => n.Id == itemId) is { } note)
        {
            var keys = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { note.Subject };
            foreach (var entity in note.Entities ?? []) { keys.Add(entity); }
            RecordActivity(BrainActivityKind.MemoryRead, nameof(Expand), start);
            return new MemoryExpansion(hitRef, Id.Key, note.Kind, $"[{note.Scope}] {note.Subject}: {note.Body}", Linked(itemId, keys, count, State.Facts, State.Edges));
        }

        if (State.Facts.FirstOrDefault(f => f.Id == itemId) is { } fact)
        {
            RecordActivity(BrainActivityKind.MemoryRead, nameof(Expand), start);
            return new MemoryExpansion(hitRef, Id.Key, FactType, $"{fact.Subject}: {fact.Text}",
                Linked(itemId, new HashSet<string>(StringComparer.OrdinalIgnoreCase) { fact.Subject }, count, State.Facts, State.Edges));
        }

        throw new KeyNotFoundException($"Memory item '{hitRef}' was not found.");
    }

    // Items that share a subject or entity with the opened one, or sit one graph edge away from it.
    private MemorySearchHit[] Linked(string selfId, HashSet<string> keys, int count, MemoryFact[] facts, MemoryGraphEdge[] edges)
    {
        foreach (var edge in edges)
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

    private async Task MirrorFactToRelateAsync(MemoryFact fact)
    {
        try
        {
            if (Context.ClassOf("relate.graph") is null && Context.ClassOf("relate") is null) { return; }
            var agentCaller = IsAgentCaller();
            using var scope = EnterModuleScope();
            var graph = Brain.Get<IRelateGraph>();
            await MemoryGraphOntology.UpsertSupersededMemoryNodeAsync(
                graph,
                label: "Fact",
                scope: Id.Key,
                nodeId: fact.Id,
                subject: fact.Subject,
                body: fact.Text,
                trust: agentCaller ? "agent" : "owner",
                importance: fact.Importance,
                recordedAt: fact.RecordedAt).ConfigureAwait(true);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            LogRelateFactMirrorSkipped(_logger, ex);
        }
    }

    private async Task MirrorNoteToRelateAsync(MemoryNote note)
    {
        try
        {
            if (Context.ClassOf("relate.graph") is null && Context.ClassOf("relate") is null) { return; }
            using var scope = EnterModuleScope();
            var graph = Brain.Get<IRelateGraph>();
            var label = string.Equals(note.Kind, "rule", StringComparison.OrdinalIgnoreCase) ? "Rule" : "Preference";
            await MemoryGraphOntology.UpsertSupersededMemoryNodeAsync(
                graph,
                label: label,
                scope: note.Scope,
                nodeId: note.Id,
                subject: note.Subject,
                body: note.Body,
                trust: note.Trust == MemoryTrust.Owner ? "owner" : "agent",
                importance: note.Importance,
                recordedAt: note.RecordedAt).ConfigureAwait(true);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger.LogWarning(ex, "RelateDB rule/preference mirror failed for {NoteId}.", note.Id);
        }
    }

    private async Task DeleteFromRelateAsync(string itemId, CancellationToken ct)
    {
        try
        {
            if (Context.ClassOf("relate.graph") is null && Context.ClassOf("relate") is null) { return; }
            using var scope = EnterModuleScope();
            var graph = Brain.Get<IRelateGraph>();
            await graph.Mutate(
                "MATCH (n) WHERE (n:Fact OR n:Rule OR n:Preference OR n:Episode) AND (n.id = $scoped OR n.id ENDS WITH $suffix) DETACH DELETE n",
                new Dictionary<string, object?> { ["scoped"] = $"{Id.Key}:{itemId}", ["suffix"] = $":{itemId}" },
                ct).ConfigureAwait(true);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger.LogWarning(ex, "RelateDB delete sync failed for {ItemId}.", itemId);
        }
    }

    private async Task MirrorEdgeToRelateAsync(MemoryGraphEdge edge)
    {
        try
        {
            if (Context.ClassOf("relate.graph") is null && Context.ClassOf("relate") is null) { return; }
            using var scope = EnterModuleScope();
            var graph = Brain.Get<IRelateGraph>();
            var srcKey = $"{Id.Key}:{edge.SourceEntity}";
            var dstKey = $"{Id.Key}:{edge.TargetEntity}";
            await graph.UpsertNodeAsync("Entity", "id", srcKey, new Dictionary<string, object?> { ["name"] = edge.SourceEntity, ["scope"] = Id.Key }).ConfigureAwait(true);
            await graph.UpsertNodeAsync("Entity", "id", dstKey, new Dictionary<string, object?> { ["name"] = edge.TargetEntity, ["scope"] = Id.Key }).ConfigureAwait(true);
            await graph.UpsertRelationshipAsync("Entity", "id", srcKey, "LINKED_TO", "Entity", "id", dstKey, new Dictionary<string, object?>
            {
                ["relation"] = edge.Relation,
                ["weight"] = edge.Weight,
            }).ConfigureAwait(true);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            LogRelateEdgeMirrorSkipped(_logger, ex);
        }
    }

    private async Task MirrorFactToPersonalMemoryAsync(MemoryFact fact)
    {
        if (Context.ClassOf("ai.personal-memory") is null) { return; }
        try
        {
            var agentCaller = IsAgentCaller();
            using var scope = EnterModuleScope();
            await Brain.Get<IPersonalMemory>(IPersonalMemory.DefaultKey)
                .SaveEntry($"fact:{fact.Id}", new MemoryEntryWrite(
                    Kind: MemoryEntryKind.Fact,
                    Trust: agentCaller ? MemoryTrustLevel.SharedParticipant : MemoryTrustLevel.OwnerDirect,
                    Title: fact.Subject,
                    Summary: $"{fact.Subject}: {fact.Text}",
                    OccurredAt: fact.RecordedAt,
                    Scope: Id.Key,
                    Importance: fact.Importance,
                    SourceRef: fact.Id))
                .ConfigureAwait(true);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            LogPersonalMemoryFactSyncSkipped(_logger, ex);
        }
    }

    private async Task MirrorNoteToPersonalMemoryAsync(MemoryNote note)
    {
        if (Context.ClassOf("ai.personal-memory") is null) { return; }
        try
        {
            var isRule = string.Equals(note.Kind, "rule", StringComparison.OrdinalIgnoreCase);
            var trust = note.Trust == MemoryTrust.Owner
                ? (isRule ? MemoryTrustLevel.OwnerRule : MemoryTrustLevel.OwnerDirect)
                : MemoryTrustLevel.SharedParticipant;
            using var scope = EnterModuleScope();
            await Brain.Get<IPersonalMemory>(IPersonalMemory.DefaultKey)
                .SaveEntry($"note:{note.Id}", new MemoryEntryWrite(
                    Kind: isRule ? MemoryEntryKind.Rule : MemoryEntryKind.Preference,
                    Trust: trust,
                    Title: note.Subject,
                    Summary: note.Body,
                    OccurredAt: note.RecordedAt,
                    Scope: note.Scope,
                    Importance: note.Importance,
                    SourceRef: note.Id,
                    Topics: note.Entities))
                .ConfigureAwait(true);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            LogPersonalMemoryNoteSyncSkipped(_logger, ex);
        }
    }

    private async Task MirrorEpisodeToPersonalMemoryAsync(MemoryEpisode episode)
    {
        if (Context.ClassOf("ai.personal-memory") is null) { return; }
        try
        {
            using var scope = EnterModuleScope();
            await Brain.Get<IPersonalMemory>(IPersonalMemory.DefaultKey)
                .SaveEntry($"ep:{episode.Id}", new MemoryEntryWrite(
                    Kind: MemoryEntryKind.ChatEpisode,
                    Trust: MemoryTrustLevel.OwnerDirect,
                    Title: $"Episode ({episode.Agent})",
                    Summary: episode.Summary,
                    OccurredAt: episode.RecordedAt,
                    Scope: Id.Key,
                    Importance: episode.Importance,
                    SourceRef: episode.Id,
                    Participants: [episode.Agent]))
                .ConfigureAwait(true);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            LogPersonalMemoryEpisodeSyncSkipped(_logger, ex);
        }
    }

    private async Task DeleteFromPersonalMemoryAsync(string memoryId, CancellationToken ct)
    {
        if (Context.ClassOf("ai.personal-memory") is null) { return; }
        try
        {
            using var scope = EnterModuleScope();
            await Brain.Get<IPersonalMemory>(IPersonalMemory.DefaultKey).ForgetEntry(memoryId, ct).ConfigureAwait(true);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            LogPersonalMemoryDeleteSyncSkipped(_logger, ex);
        }
    }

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

    [LoggerMessage(Level = LogLevel.Debug, Message = "ai.memory RelateDB fact mirror skipped")]
    private static partial void LogRelateFactMirrorSkipped(ILogger logger, Exception error);

    [LoggerMessage(Level = LogLevel.Debug, Message = "ai.memory RelateDB edge mirror skipped")]
    private static partial void LogRelateEdgeMirrorSkipped(ILogger logger, Exception error);

    [LoggerMessage(Level = LogLevel.Debug, Message = "ai.memory IPersonalMemory fact sync skipped")]
    private static partial void LogPersonalMemoryFactSyncSkipped(ILogger logger, Exception error);

    [LoggerMessage(Level = LogLevel.Debug, Message = "ai.memory IPersonalMemory note sync skipped")]
    private static partial void LogPersonalMemoryNoteSyncSkipped(ILogger logger, Exception error);

    [LoggerMessage(Level = LogLevel.Debug, Message = "ai.memory IPersonalMemory episode sync skipped")]
    private static partial void LogPersonalMemoryEpisodeSyncSkipped(ILogger logger, Exception error);

    [LoggerMessage(Level = LogLevel.Debug, Message = "ai.memory IPersonalMemory delete sync skipped")]
    private static partial void LogPersonalMemoryDeleteSyncSkipped(ILogger logger, Exception error);
}
