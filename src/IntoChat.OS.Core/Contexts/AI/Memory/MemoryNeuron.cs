using System.Diagnostics;
using System.Text;
using DigitalBrain;
using DigitalBrain.Capabilities;
using DigitalBrain.Kernel;
using DigitalBrain.Neurons;
using DigitalBrain.State;
using IntoChat.OS.Modules.Flutter.Conversations;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace IntoChat.OS.Modules.AI.Memory;

/// <summary>
/// The one stateful <c>ai.memory</c> neuron of a brain, keyed only by <see cref="IMemory.DefaultKey"/> ("memory"). Every
/// logical scope — Brain, Agent overlay, Squad shared, App — is data on each entry inside <see cref="MemoryAggregate"/>, so a
/// turn writes once and a recall reads the caller's lattice in one turn instead of fanning out over scope grains.
/// A caller that still addresses <c>memory/bots/{id}</c>, <c>memory/squads/{id}</c> or <c>memory/apps/{id}</c> resolves
/// this same class at that old key; such an instance holds no memory of its own and forwards through
/// <see cref="IMemoryScoped"/> to the baseline neuron, which folds the old key's stored record in on first use. The neuron
/// owns no mirror writes: the Personal Archive (<c>IPersonalMemory</c>) and the RelateDB graph are separate contexts.
/// </summary>
[Neuron("ai.memory", State = "memory")]
internal sealed partial class MemoryNeuron : Neuron<MemoryAggregateState>, IMemory, IMemoryScoped
{
    private const int MaxTranscriptEntries = 48;
    private const int MaxTranscriptEntryCharacters = 2_000;
    private const string FactType = "fact";
    private readonly IMemoryEmbedder _embedder;
    private readonly IBrainActivityTap? _activityTap;
    private MemoryAggregate _aggregate = MemoryAggregate.Empty();

    public MemoryNeuron(
        IMemoryEmbedder embedder,
        IBrainActivityTap? activityTap = null,
        ILogger<MemoryNeuron>? logger = null)
    {
        ArgumentNullException.ThrowIfNull(embedder);
        _embedder = embedder;
        _activityTap = activityTap;
        _ = logger;
    }

    protected override Task OnActivate(CancellationToken cancellationToken)
    {
        _aggregate = MemoryAggregate.Load(State);
        return Task.CompletedTask;
    }

    /// <summary>
    /// True for the one brain-scoped instance (<see cref="IMemory.DefaultKey"/>). Any other key of this class is a legacy
    /// per-scope address that holds no state and forwards to the baseline instance.
    /// </summary>
    private bool IsBaselineKey => string.Equals(Id.Key, IMemory.DefaultKey, StringComparison.Ordinal);

    /// <summary>The scope this instance resolves to when serving <see cref="IMemory"/> directly.</summary>
    private MemoryScope LocalScope => MemoryScope.TryParseKey(Id.Key, out var scope) ? scope : MemoryScope.Brain;

    /// <summary>The brain baseline scope bound to this neuron.</summary>
    private Scoped Memory => new(this, MemoryScope.Brain);

    /// <summary>The baseline instance, reached by legacy key instances that forward their calls.</summary>
    private IMemoryScoped Baseline => Brain.Get<IMemoryScoped>(IMemory.DefaultKey);

    public Task<MemorySnapshot> Read() => IsBaselineKey ? Memory.Read() : Baseline.Read(Id.Key);
    public Task<MemorySnapshot> Export(CancellationToken ct = default) => IsBaselineKey ? Memory.Export(ct) : Baseline.Export(Id.Key, ct);
    public Task<MemoryNote[]> ListRules(string? scope = null, CancellationToken ct = default) => IsBaselineKey ? Memory.ListRules(scope, ct) : Baseline.ListRules(Id.Key, scope, ct);
    public Task<MemoryFact[]> ListFacts(CancellationToken ct = default) => IsBaselineKey ? Memory.ListFacts(ct) : Baseline.ListFacts(Id.Key, ct);
    public Task<MemoryEpisode> RecordEpisode(string agent, string summary, int importance = 5) => IsBaselineKey ? Memory.RecordEpisode(agent, summary, importance) : Baseline.RecordEpisode(Id.Key, agent, summary, importance);
    public Task<MemoryEpisode> CaptureEpisode(string agent, string summary, int importance = 5) => IsBaselineKey ? Memory.CaptureEpisode(agent, summary, importance) : Baseline.CaptureEpisode(Id.Key, agent, summary, importance);
    public Task<MemoryFact> RememberFact(string subject, string text, int importance = 5) => IsBaselineKey ? Memory.RememberFact(subject, text, importance) : Baseline.RememberFact(Id.Key, subject, text, importance);
    public Task<MemoryNote> RememberRule(string subject, string ruleText, string scope = "owner", int importance = 9) => IsBaselineKey ? Memory.RememberRule(subject, ruleText, scope, importance) : Baseline.RememberRule(Id.Key, subject, ruleText, scope, importance);
    public Task<MemoryNote> RememberPreference(string scope, string subject, string body, int importance = 8) => IsBaselineKey ? Memory.RememberPreference(scope, subject, body, importance) : Baseline.RememberPreference(Id.Key, scope, subject, body, importance);
    public Task<MemoryNote> PromoteNote(string noteId) => IsBaselineKey ? Memory.PromoteNote(noteId) : Baseline.PromoteNote(Id.Key, noteId);
    public Task<bool> Delete(string itemId, CancellationToken ct = default) => IsBaselineKey ? Memory.Delete(itemId, ct) : Baseline.Delete(Id.Key, itemId, ct);
    public Task<MemoryGraphEdge> LinkEntities(string sourceEntity, string relation, string targetEntity, double weight = 1.0) => IsBaselineKey ? Memory.LinkEntities(sourceEntity, relation, targetEntity, weight) : Baseline.LinkEntities(Id.Key, sourceEntity, relation, targetEntity, weight);
    public Task<MemoryRecallHit[]> Recall(string query, int limit = 5) => IsBaselineKey ? Memory.Recall(query, limit) : Baseline.Recall(Id.Key, query, limit);
    public Task<MemoryRecallPack> RecallPack(string query, string? activeScope = null, int limit = 5) => IsBaselineKey ? Memory.RecallPack(query, activeScope, limit) : Baseline.RecallPack(Id.Key, query, activeScope, limit);
    public Task<MemorySearchHit[]> Search(string query, int limit = 8, bool ownScopeOnly = false) => IsBaselineKey ? Memory.Search(query, limit, ownScopeOnly) : Baseline.Search(Id.Key, query, limit, ownScopeOnly);
    public Task<MemoryExpansion> Expand(string hitRef, int neighbors = 4) => IsBaselineKey ? Memory.Expand(hitRef, neighbors) : Baseline.Expand(Id.Key, hitRef, neighbors);
    public Task<MemoryTranscript> ReadTranscript(string conversationId, string turnId, int around = 1) => IsBaselineKey ? Memory.ReadTranscript(conversationId, turnId, around) : Baseline.ReadTranscript(Id.Key, conversationId, turnId, around);

    // --- IMemoryScoped: the baseline instance serves a logical scope of its one aggregate ---

    Task<MemorySnapshot> IMemoryScoped.Read(string scope) => ForScope(scope).Read();
    Task<MemorySnapshot> IMemoryScoped.Export(string scope, CancellationToken ct) => ForScope(scope).Export(ct);
    Task<MemoryNote[]> IMemoryScoped.ListRules(string scope, string? filter, CancellationToken ct) => ForScope(scope).ListRules(filter, ct);
    Task<MemoryFact[]> IMemoryScoped.ListFacts(string scope, CancellationToken ct) => ForScope(scope).ListFacts(ct);
    Task<MemoryEpisode> IMemoryScoped.RecordEpisode(string scope, string agent, string summary, int importance) => ForScope(scope).RecordEpisode(agent, summary, importance);
    Task<MemoryEpisode> IMemoryScoped.CaptureEpisode(string scope, string agent, string summary, int importance) => ForScope(scope).CaptureEpisode(agent, summary, importance);
    Task<MemoryFact> IMemoryScoped.RememberFact(string scope, string subject, string text, int importance) => ForScope(scope).RememberFact(subject, text, importance);
    Task<MemoryNote> IMemoryScoped.RememberPreference(string scope, string methodScope, string subject, string body, int importance) => ForScope(scope).RememberPreference(methodScope, subject, body, importance);
    Task<MemoryNote> IMemoryScoped.RememberRule(string scope, string subject, string ruleText, string methodScope, int importance) => ForScope(scope).RememberRule(subject, ruleText, methodScope, importance);
    Task<MemoryNote> IMemoryScoped.PromoteNote(string scope, string noteId) => ForScope(scope).PromoteNote(noteId);
    Task<bool> IMemoryScoped.Delete(string scope, string itemId, CancellationToken ct) => ForScope(scope).Delete(itemId, ct);
    Task<MemoryGraphEdge> IMemoryScoped.LinkEntities(string scope, string sourceEntity, string relation, string targetEntity, double weight) => ForScope(scope).LinkEntities(sourceEntity, relation, targetEntity, weight);
    Task<MemoryRecallHit[]> IMemoryScoped.Recall(string scope, string query, int limit) => ForScope(scope).Recall(query, limit);
    Task<MemoryRecallPack> IMemoryScoped.RecallPack(string scope, string query, string? activeScope, int limit) => ForScope(scope).RecallPack(query, activeScope, limit);
    Task<MemorySearchHit[]> IMemoryScoped.Search(string scope, string query, int limit, bool ownScopeOnly) => ForScope(scope).Search(query, limit, ownScopeOnly);
    Task<MemoryExpansion> IMemoryScoped.Expand(string scope, string hitRef, int neighbors) => ForScope(scope).Expand(hitRef, neighbors);
    Task<MemoryTranscript> IMemoryScoped.ReadTranscript(string scope, string conversationId, string turnId, int around) => ForScope(scope).ReadTranscript(conversationId, turnId, around);

    private Scoped ForScope(string scopeKey)
    {
        if (!MemoryScope.TryParseKey(scopeKey, out var scope))
        {
            throw new ArgumentException($"'{scopeKey}' is not a memory scope key.", nameof(scopeKey));
        }

        if (!IsBaselineKey)
        {
            throw new InvalidOperationException("A legacy key instance cannot serve another scope; it forwards to the baseline neuron.");
        }

        return new Scoped(this, scope);
    }

    /// <summary>A scope-bound view of the one aggregate. The adapter's <c>IMemory</c> methods forward here.</summary>
    internal sealed class Scoped(MemoryNeuron owner, MemoryScope scope)
    {
        public Task<MemorySnapshot> Read()
            => owner.Tracked(nameof(Read), BrainActivityKind.MemoryRead, async () =>
            {
                await owner.EnsureLegacyMigratedAsync(scope).ConfigureAwait(true);
                return owner._aggregate.Snapshot(scope);
            });

        public Task<MemorySnapshot> Export(CancellationToken ct = default)
        {
            ct.ThrowIfCancellationRequested();
            return owner.Tracked(nameof(Export), BrainActivityKind.MemoryRead, async () =>
            {
                await owner.EnsureLegacyMigratedAsync(scope).ConfigureAwait(true);
                return owner._aggregate.Snapshot(scope);
            });
        }

        public Task<MemoryNote[]> ListRules(string? filter, CancellationToken ct = default)
        {
            ct.ThrowIfCancellationRequested();
            return owner.Tracked(nameof(ListRules), BrainActivityKind.MemoryRead, async () =>
            {
                await owner.EnsureLegacyMigratedAsync(scope).ConfigureAwait(true);
                return owner._aggregate.NotesMatching(scope, filter);
            });
        }

        public Task<MemoryFact[]> ListFacts(CancellationToken ct = default)
        {
            ct.ThrowIfCancellationRequested();
            return owner.Tracked(nameof(ListFacts), BrainActivityKind.MemoryRead, async () =>
            {
                await owner.EnsureLegacyMigratedAsync(scope).ConfigureAwait(true);
                return owner._aggregate.FactsIn(scope);
            });
        }

        public Task<MemoryEpisode> RecordEpisode(string agent, string summary, int importance = 5)
            => CaptureEpisode(agent, summary, importance);

        public Task<MemoryEpisode> CaptureEpisode(string agent, string summary, int importance = 5)
            => owner.Tracked(nameof(CaptureEpisode), BrainActivityKind.MemoryWrite, async () =>
            {
                await owner.EnsureLegacyMigratedAsync(scope).ConfigureAwait(true);
                var before = owner._aggregate.Revision;
                var episode = owner._aggregate.CaptureEpisode(scope, agent, summary, importance, owner.Context.Time.GetUtcNow());
                if (owner._aggregate.Revision == before)
                {
                    // Content-addressed: an already-known episode changed nothing, so no save and no signal.
                    return episode;
                }

                await owner.CommitAsync().ConfigureAwait(true);
                return episode;
            });

        public Task<MemoryFact> RememberFact(string subject, string text, int importance = 5)
            => owner.Tracked(nameof(RememberFact), BrainActivityKind.MemoryWrite, async () =>
            {
                await owner.EnsureLegacyMigratedAsync(scope).ConfigureAwait(true);
                var fact = owner._aggregate.RememberFact(scope, subject, text, importance, owner.Context.Time.GetUtcNow());
                await owner.CommitAsync().ConfigureAwait(true);
                return fact;
            });

        public Task<MemoryNote> RememberRule(string subject, string ruleText, string methodScope = "owner", int importance = 9)
            => RememberNoteCoreAsync(methodScope, subject, ruleText, importance, "rule", nameof(RememberRule));

        public Task<MemoryNote> RememberPreference(string methodScope, string subject, string body, int importance = 8)
            => RememberNoteCoreAsync(methodScope, subject, body, importance, "preference", nameof(RememberPreference));

        private Task<MemoryNote> RememberNoteCoreAsync(string methodScope, string subject, string body, int importance, string kind, string method)
            => owner.Tracked(method, BrainActivityKind.MemoryWrite, async () =>
            {
                ArgumentException.ThrowIfNullOrWhiteSpace(subject);
                ArgumentException.ThrowIfNullOrWhiteSpace(body);
                var embedding = await owner._embedder.EmbedAsync($"{subject.Trim()}: {body.Trim()}").ConfigureAwait(true);
                // Caller-enforced trust: model/agent tool calls record as Agent trust until promoted by a person;
                // direct person/platform calls record as Owner trust.
                var trust = owner.IsAgentCaller() ? MemoryTrust.Agent : MemoryTrust.Owner;
                await owner.EnsureLegacyMigratedAsync(scope).ConfigureAwait(true);
                var note = owner._aggregate.RememberNote(scope, kind, methodScope, trust, subject, body, importance, owner.Context.Time.GetUtcNow(), embedding);
                await owner.CommitAsync().ConfigureAwait(true);
                return note;
            });

        public Task<MemoryNote> PromoteNote(string noteId)
            => owner.Tracked(nameof(PromoteNote), BrainActivityKind.MemoryWrite, async () =>
            {
                ArgumentException.ThrowIfNullOrWhiteSpace(noteId);
                if (owner.IsAgentCaller())
                {
                    throw new DigitalBrain.Rules.RuleViolationException(
                        new DigitalBrain.Rules.Rejected("PromoteNote", ["owner-only"], ["Only a person may promote a memory note to owner rule trust."]));
                }

                await owner.EnsureLegacyMigratedAsync(scope).ConfigureAwait(true);
                var promoted = owner._aggregate.PromoteNote(scope, noteId);
                await owner.CommitAsync().ConfigureAwait(true);
                return promoted;
            });

        public Task<bool> Delete(string itemId, CancellationToken ct = default)
            => owner.Tracked(nameof(Delete), BrainActivityKind.MemoryWrite, async () =>
            {
                ArgumentException.ThrowIfNullOrWhiteSpace(itemId);
                ct.ThrowIfCancellationRequested();
                await owner.EnsureLegacyMigratedAsync(scope).ConfigureAwait(true);
                var id = itemId.Trim();
                var existing = owner._aggregate.NotesIn(scope).FirstOrDefault(note => string.Equals(note.Id, id, StringComparison.Ordinal));
                if (existing is { Trust: MemoryTrust.Owner } && owner.IsAgentCaller())
                {
                    throw new DigitalBrain.Rules.RuleViolationException(
                        new DigitalBrain.Rules.Rejected("Delete", ["owner-only"], ["Only a person may delete an owner-trusted rule."]));
                }

                if (!owner._aggregate.Delete(scope, id))
                {
                    return false;
                }

                await owner.CommitAsync().ConfigureAwait(true);
                return true;
            });

        public Task<MemoryGraphEdge> LinkEntities(string sourceEntity, string relation, string targetEntity, double weight = 1.0)
            => owner.Tracked(nameof(LinkEntities), BrainActivityKind.MemoryWrite, async () =>
            {
                ArgumentException.ThrowIfNullOrWhiteSpace(sourceEntity);
                ArgumentException.ThrowIfNullOrWhiteSpace(relation);
                ArgumentException.ThrowIfNullOrWhiteSpace(targetEntity);
                await owner.EnsureLegacyMigratedAsync(scope).ConfigureAwait(true);
                var edge = new MemoryGraphEdge(sourceEntity, targetEntity, relation, weight);
                var linked = owner._aggregate.LinkEntities(scope, edge);
                await owner.CommitAsync().ConfigureAwait(true);
                return linked;
            });

        public Task<MemoryRecallHit[]> Recall(string query, int limit = 5)
            => owner.Tracked<MemoryRecallHit[]>(nameof(Recall), BrainActivityKind.MemoryRead, async () =>
            {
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
                return [.. hits];
            });

        public Task<MemoryRecallPack> RecallPack(string query, string? activeScope = null, int limit = 5)
            => owner.Tracked(nameof(RecallPack), BrainActivityKind.MemoryRead, async () =>
            {
                var inferredScope = string.IsNullOrWhiteSpace(activeScope) ? MemoryRecall.InferRepoScope(query) : activeScope.Trim();

                // Slot P2: Deterministic Owner-trusted rules matching global / owner / active repo scope.
                var ownerRules = owner._aggregate.NotesVisibleTo(scope)
                    .Where(note => note.Trust == MemoryTrust.Owner && HybridMemoryScorer.ScopeMatches(note.Scope, inferredScope))
                    .OrderByDescending(static note => note.Importance)
                    .ThenByDescending(static note => note.RecordedAt)
                    .Take(12)
                    .ToArray();

                if (string.IsNullOrWhiteSpace(query) || limit <= 0)
                {
                    return new MemoryRecallPack(ownerRules, []);
                }

                var queryEmbedding = await owner._embedder.EmbedAsync(query).ConfigureAwait(true);
                var hits = MemoryRecall.Candidates(owner._aggregate, scope, query, queryEmbedding)
                    .Select(static candidate => new MemoryRecallHit(candidate.Id, candidate.Kind, candidate.Text, candidate.Score))
                    .OrderByDescending(static hit => hit.Score)
                    .ThenBy(static hit => hit.Id, StringComparer.Ordinal)
                    .Take(limit)
                    .ToArray();
                return new MemoryRecallPack(ownerRules, hits);
            });

        public Task<MemorySearchHit[]> Search(string query, int limit = 8, bool ownScopeOnly = false)
            => owner.Tracked<MemorySearchHit[]>(nameof(Search), BrainActivityKind.MemoryRead, async () =>
            {
                _ = ownScopeOnly;
                if (string.IsNullOrWhiteSpace(query) || limit <= 0)
                {
                    return [];
                }

                var now = owner.Context.Time.GetUtcNow();
                var queryEmbedding = await owner._embedder.EmbedAsync(query).ConfigureAwait(true);
                return [.. MemoryRecall.Candidates(owner._aggregate, scope, query, queryEmbedding)
                    .Select(candidate => new MemorySearchHit(
                        MemoryRecall.RefOf(scope.ToString(), candidate.Id),
                        scope.ToString(),
                        candidate.Kind,
                        MemoryRecall.Snippet(candidate.Text),
                        MemoryRecall.Ranked(candidate.Score, candidate.Owner, candidate.RecordedAt, now),
                        candidate.RecordedAt))
                    .OrderByDescending(static hit => hit.Score)
                    .ThenBy(static hit => hit.Ref, StringComparer.Ordinal)
                    .Take(Math.Min(limit, 32))];
            });

        public Task<MemoryExpansion> Expand(string hitRef, int neighbors = 4)
            => owner.Tracked(nameof(Expand), BrainActivityKind.MemoryRead, async () =>
            {
                await owner.EnsureLegacyMigratedAsync(scope).ConfigureAwait(true);
                if (!MemoryRecall.TryParseRef(hitRef, out var refScope, out var itemId))
                {
                    throw new ArgumentException($"'{hitRef}' is not a memory search ref ('{{scope}}#{{id}}').", nameof(hitRef));
                }

                if (!scope.MayRead(refScope))
                {
                    throw new UnauthorizedAccessException($"Memory scope '{scope}' cannot read '{refScope}'.");
                }

                return ExpandInScope(refScope, hitRef, itemId, Math.Clamp(neighbors, 0, 12))
                    ?? throw new KeyNotFoundException($"Memory item '{hitRef}' was not found.");
            });

        private MemoryExpansion? ExpandInScope(MemoryScope target, string hitRef, string itemId, int count)
        {
            var scopeKey = target.ToString();
            var notes = owner._aggregate.NotesIn(target);
            var facts = owner._aggregate.FactsIn(target);
            var edges = owner._aggregate.EdgesIn(target);
            if (owner._aggregate.EpisodesIn(target).FirstOrDefault(episode => episode.Id == itemId) is { } episode)
            {
                // An episode's neighbours are the same agent's episodes nearest to it in time.
                MemorySearchHit[] around = [.. owner._aggregate.EpisodesIn(target)
                    .Where(other => other.Id != episode.Id && string.Equals(other.Agent, episode.Agent, StringComparison.Ordinal))
                    .OrderBy(other => Math.Abs((other.RecordedAt - episode.RecordedAt).Ticks))
                    .Take(count)
                    .Select(other => new MemorySearchHit(MemoryRecall.RefOf(scopeKey, other.Id), scopeKey, "episode", MemoryRecall.Snippet(other.Summary), other.Importance, other.RecordedAt))];
                return new MemoryExpansion(hitRef, scopeKey, "episode", episode.Summary, around);
            }

            if (notes.FirstOrDefault(note => note.Id == itemId) is { } openNote)
            {
                var keys = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { openNote.Subject };
                foreach (var entity in openNote.Entities ?? []) { keys.Add(entity); }
                return new MemoryExpansion(hitRef, scopeKey, openNote.Kind, $"[{openNote.Scope}] {openNote.Subject}: {openNote.Body}", Linked(scopeKey, itemId, keys, count, notes, facts, edges));
            }

            if (facts.FirstOrDefault(fact => fact.Id == itemId) is { } openFact)
            {
                return new MemoryExpansion(hitRef, scopeKey, FactType, $"{openFact.Subject}: {openFact.Text}",
                    Linked(scopeKey, itemId, new HashSet<string>(StringComparer.OrdinalIgnoreCase) { openFact.Subject }, count, notes, facts, edges));
            }

            return null;
        }

        // Items that share a subject or entity with the opened one, or sit one graph edge away from it.
        private static MemorySearchHit[] Linked(string scopeKey, string selfId, HashSet<string> keys, int count, MemoryNote[] notes, MemoryFact[] facts, MemoryGraphEdge[] edges)
        {
            foreach (var edge in edges)
            {
                if (keys.Contains(edge.SourceEntity)) { keys.Add(edge.TargetEntity); }
                else if (keys.Contains(edge.TargetEntity)) { keys.Add(edge.SourceEntity); }
            }

            var linked = new List<MemorySearchHit>();
            foreach (var note in notes)
            {
                if (note.Id != selfId && (keys.Contains(note.Subject) || (note.Entities ?? []).Any(keys.Contains)))
                {
                    linked.Add(new MemorySearchHit(MemoryRecall.RefOf(scopeKey, note.Id), scopeKey, note.Kind, MemoryRecall.Snippet($"[{note.Scope}] {note.Subject}: {note.Body}"), note.Importance, note.RecordedAt));
                }
            }

            foreach (var fact in facts)
            {
                if (fact.Id != selfId && keys.Contains(fact.Subject))
                {
                    linked.Add(new MemorySearchHit(MemoryRecall.RefOf(scopeKey, fact.Id), scopeKey, FactType, MemoryRecall.Snippet($"{fact.Subject}: {fact.Text}"), fact.Importance, fact.RecordedAt));
                }
            }

            return [.. linked.OrderByDescending(static hit => hit.Score).ThenByDescending(static hit => hit.RecordedAt).Take(count)];
        }

        // Rung 3. Only a caller of this brain, only an owner-trusted thread, and only a thread this scope belongs to:
        // an agent overlay reads the threads its agent is seated in, a squad scope its own room, an app scope none.
        public Task<MemoryTranscript> ReadTranscript(string conversationId, string turnId, int around = 1)
            => owner.Tracked(nameof(ReadTranscript), BrainActivityKind.MemoryRead, async () =>
            {
                owner.RequireSameBrain();
                ArgumentException.ThrowIfNullOrWhiteSpace(turnId);
                if (!ConversationId.TryParse(conversationId, out var convId))
                {
                    throw new ArgumentException($"Invalid conversation id '{conversationId}'.", nameof(conversationId));
                }

                if (scope.Kind == MemoryScope.Variant.App)
                {
                    throw new UnauthorizedAccessException($"Memory scope '{scope}' cannot read conversation transcripts.");
                }

                if (scope.Kind == MemoryScope.Variant.Squad && !string.Equals(scope.Owner, convId.Value, StringComparison.Ordinal))
                {
                    throw new UnauthorizedAccessException($"Squad memory '{scope}' reads only its own room.");
                }

                var view = await owner.Get<IConversation>(new NeuronId(owner.Id.Brain, IConversation.Type, IConversation.KeyOf(convId))).Read().ConfigureAwait(true);
                if (view.TrustPosture != ThreadTrustPosture.OwnerTrusted)
                {
                    throw new UnauthorizedAccessException("Transcripts are read only from owner-trusted conversations.");
                }

                if (scope.Kind == MemoryScope.Variant.Agent
                    && !view.SeatedAgents.Any(agent => string.Equals(agent.AgentId, "agent-" + scope.Owner, StringComparison.Ordinal)))
                {
                    throw new UnauthorizedAccessException($"Agent memory '{scope}' reads only conversations its agent is seated in.");
                }

                var turn = turnId.Trim();
                var runs = view.Entries
                    .Select(entry => EntryIds.RunOf(entry.Id))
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
                    .Where(entry => EntryIds.RunOf(entry.Id) is { } run && window.Contains(run))
                    .Select(ToTranscriptEntry)
                    .Where(static entry => entry.Text.Length > 0)
                    .ToList();
                var truncated = entries.Count > MaxTranscriptEntries || entries.Any(static entry => entry.Text.Length > MaxTranscriptEntryCharacters);
                return new MemoryTranscript(
                    convId.Value,
                    turn,
                    [.. entries.Take(MaxTranscriptEntries).Select(static entry => entry.Text.Length > MaxTranscriptEntryCharacters ? entry with { Text = entry.Text[..MaxTranscriptEntryCharacters] } : entry)],
                    truncated);
            });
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

    private bool IsAgentCaller() => Context.Caller?.Actor is DigitalBrain.Access.Actor.Agent;

    /// <summary>
    /// Dual-read of a legacy per-scope <c>MemoryState</c> stored under its old grain key (<c>memory/bots/{id}</c>,
    /// <c>memory/squads/{id}</c>, <c>memory/apps/{id}</c>). The old record is read by its old neuron id once, re-scoped to
    /// <paramref name="scope"/> and merged into this aggregate; the old record is left in place (rollback copy) and the key
    /// is marked migrated. The brain baseline (<c>memory</c>) is the record this grain loads, so it needs no import.
    /// </summary>
    private async Task EnsureLegacyMigratedAsync(MemoryScope scope)
    {
        if (scope == MemoryScope.Brain)
        {
            return;
        }

        var key = scope.ToString();
        if (_aggregate.IsLegacyMigrated(key))
        {
            return;
        }

        var legacyId = new NeuronId(Id.Brain, "ai.memory", key);
        // The host runtime stores this neuron under its frozen State name "memory"; the in-process TestOS journal uses "state".
        var stored = await Context.ReadStoredStateAsync(legacyId, "memory", CancellationToken.None).ConfigureAwait(true)
            ?? await Context.ReadStoredStateAsync(legacyId, "state", CancellationToken.None).ConfigureAwait(true);
        if (stored is not null && !stored.Bytes.IsEmpty)
        {
            var legacy = MemoryAggregate.DeserializeLegacy(stored.Bytes);
            if (legacy is not null && _aggregate.MergeLegacy(key, legacy, scope))
            {
                await CommitAsync().ConfigureAwait(true);
                return;
            }
        }

        // Nothing to fold in: remember the key so an missing legacy record is not read again.
        _aggregate.MarkLegacyMigrated(key);
    }

    private async Task CommitAsync()
    {
        var revision = _aggregate.Revision + 1;
        var state = _aggregate.Materialize(revision);
        var changed = new MemoryChanged(revision, state.Episodes.Length, state.Facts.Length) { NoteCount = state.Notes.Length };
        await Save(state, changed).ConfigureAwait(true);
        _aggregate = MemoryAggregate.Load(state);
    }

    private async Task<T> Tracked<T>(string method, BrainActivityKind kind, Func<Task<T>> operation)
    {
        var start = Stopwatch.GetTimestamp();
        var result = await operation().ConfigureAwait(true);
        RecordActivity(kind, method, start);
        return result;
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
}
