using DigitalBrain;
using DigitalBrain.Kernel;
using DigitalBrain.Rules;
using IntoChat.OS.Modules.Flutter.Conversations;

namespace IntoChat.OS.Modules.AI.Memory;

internal sealed class MemoryNeuronScopedOps(MemoryNeuron owner, MemoryScope scope)
{
    public Task<MemorySnapshot> Read()
        => owner.Tracked(nameof(Read), BrainActivityKind.MemoryRead, async () =>
        {
            await owner.EnsureLegacyMigratedAsync(scope);
            return owner.Aggregate.Snapshot(scope);
        });

    public Task<MemorySnapshot> Export(CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        return owner.Tracked(nameof(Export), BrainActivityKind.MemoryRead, async () =>
        {
            await owner.EnsureLegacyMigratedAsync(scope);
            return owner.Aggregate.Snapshot(scope);
        });
    }

    public Task<MemoryNote[]> ListRules(string? filter, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        return owner.Tracked(nameof(ListRules), BrainActivityKind.MemoryRead, async () =>
        {
            await owner.EnsureLegacyMigratedAsync(scope);
            return owner.Aggregate.NotesMatching(scope, filter);
        });
    }

    public Task<MemoryFact[]> ListFacts(CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        return owner.Tracked(nameof(ListFacts), BrainActivityKind.MemoryRead, async () =>
        {
            await owner.EnsureLegacyMigratedAsync(scope);
            return owner.Aggregate.FactsIn(scope);
        });
    }

    public Task<MemoryEpisode> RecordEpisode(string agent, string summary, int importance = 5)
        => CaptureEpisode(agent, summary, importance);

    public Task<MemoryEpisode> CaptureEpisode(string agent, string summary, int importance = 5)
        => owner.Tracked(nameof(CaptureEpisode), BrainActivityKind.MemoryWrite, async () =>
        {
            await owner.EnsureLegacyMigratedAsync(scope);
            var before = owner.Aggregate.Revision;
            var episode = owner.Aggregate.CaptureEpisode(scope, agent, summary, importance, owner.NowUtc);
            if (owner.Aggregate.Revision != before) { await owner.CommitAsync(); }
            return episode;
        });

    public Task<MemoryFact> RememberFact(string subject, string text, int importance = 5)
        => owner.Tracked(nameof(RememberFact), BrainActivityKind.MemoryWrite, async () =>
        {
            await owner.EnsureLegacyMigratedAsync(scope);
            var fact = owner.Aggregate.RememberFact(scope, subject, text, importance, owner.NowUtc);
            await owner.CommitAsync();
            return fact;
        });

    public Task<MemoryNote> RememberRule(string subject, string ruleText, string methodScope = "owner", int importance = 9)
        => RememberNoteCoreAsync(methodScope, subject, ruleText, importance, "rule", nameof(RememberRule));

    public Task<MemoryNote> RememberPreference(string methodScope, string subject, string body, int importance = 8)
        => RememberNoteCoreAsync(methodScope, subject, body, importance, "preference", nameof(RememberPreference));

    public Task<MemoryNote> PromoteNote(string noteId)
        => owner.Tracked(nameof(PromoteNote), BrainActivityKind.MemoryWrite, async () =>
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(noteId);
            if (owner.IsAgentCaller())
            {
                throw new RuleViolationException(new Rejected("PromoteNote", ["owner-only"], ["Only a person may promote a memory note to owner rule trust."]));
            }
            await owner.EnsureLegacyMigratedAsync(scope);
            var promoted = owner.Aggregate.PromoteNote(scope, noteId);
            await owner.CommitAsync();
            return promoted;
        });

    public Task<bool> Delete(string itemId, CancellationToken ct = default)
        => owner.Tracked(nameof(Delete), BrainActivityKind.MemoryWrite, async () =>
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(itemId);
            ct.ThrowIfCancellationRequested();
            await owner.EnsureLegacyMigratedAsync(scope);
            var id = itemId.Trim();
            var existing = owner.Aggregate.NotesIn(scope).FirstOrDefault(n => string.Equals(n.Id, id, StringComparison.Ordinal));
            if (existing is { Trust: MemoryTrust.Owner } && owner.IsAgentCaller())
            {
                throw new RuleViolationException(new Rejected("Delete", ["owner-only"], ["Only a person may delete an owner-trusted rule."]));
            }
            if (!owner.Aggregate.Delete(scope, id)) { return false; }
            await owner.CommitAsync();
            return true;
        });

    public Task<MemoryGraphEdge> LinkEntities(string sourceEntity, string relation, string targetEntity, double weight = 1.0)
        => owner.Tracked(nameof(LinkEntities), BrainActivityKind.MemoryWrite, async () =>
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(sourceEntity);
            ArgumentException.ThrowIfNullOrWhiteSpace(relation);
            ArgumentException.ThrowIfNullOrWhiteSpace(targetEntity);
            await owner.EnsureLegacyMigratedAsync(scope);
            var linked = owner.Aggregate.LinkEntities(scope, new MemoryGraphEdge(sourceEntity, targetEntity, relation, weight));
            await owner.CommitAsync();
            return linked;
        });

    public Task<MemoryRecallHit[]> Recall(string query, int limit = 5)
        => owner.Tracked(nameof(Recall), BrainActivityKind.MemoryRead, async () =>
        {
            var pack = await RecallPack(query, activeScope: null, limit);
            return MemoryScopeExpansion.CombineRecallHits(pack);
        });

    public Task<MemoryRecallPack> RecallPack(string query, string? activeScope = null, int limit = 5)
        => owner.Tracked(nameof(RecallPack), BrainActivityKind.MemoryRead, async () =>
        {
            var inferredScope = string.IsNullOrWhiteSpace(activeScope) ? MemoryRecall.InferRepoScope(query) : activeScope.Trim();
            var ownerRules = owner.Aggregate.NotesVisibleTo(scope)
                .Where(n => n.Trust == MemoryTrust.Owner && HybridMemoryScorer.ScopeMatches(n.Scope, inferredScope))
                .OrderByDescending(static n => n.Importance).ThenByDescending(static n => n.RecordedAt).Take(12).ToArray();
            if (string.IsNullOrWhiteSpace(query) || limit <= 0) { return new MemoryRecallPack(ownerRules, []); }

            var queryEmbedding = await owner.Embedder.EmbedAsync(query);
            var hits = MemoryRecall.Candidates(owner.Aggregate, scope, query, queryEmbedding)
                .Select(static c => new MemoryRecallHit(c.Id, c.Kind, c.Text, c.Score))
                .OrderByDescending(static h => h.Score).ThenBy(static h => h.Id, StringComparer.Ordinal).Take(limit).ToArray();
            return new MemoryRecallPack(ownerRules, hits);
        });

    public Task<MemorySearchHit[]> Search(string query, int limit = 8, bool ownScopeOnly = false)
        => owner.Tracked(nameof(Search), BrainActivityKind.MemoryRead, async () =>
        {
            _ = ownScopeOnly;
            if (string.IsNullOrWhiteSpace(query) || limit <= 0) { return []; }
            var (now, queryEmbedding) = (owner.NowUtc, await owner.Embedder.EmbedAsync(query));
            return MemoryRecall.Candidates(owner.Aggregate, scope, query, queryEmbedding)
                .Select(c => new MemorySearchHit(MemoryRecall.RefOf(scope.ToString(), c.Id), scope.ToString(), c.Kind,
                    MemoryRecall.Snippet(c.Text), MemoryRecall.Ranked(c.Score, c.Owner, c.RecordedAt, now), c.RecordedAt))
                .OrderByDescending(static h => h.Score).ThenBy(static h => h.Ref, StringComparer.Ordinal).Take(Math.Min(limit, 32)).ToArray();
        });

    public Task<MemoryExpansion> Expand(string hitRef, int neighbors = 4)
        => owner.Tracked(nameof(Expand), BrainActivityKind.MemoryRead, async () =>
        {
            await owner.EnsureLegacyMigratedAsync(scope);
            if (!MemoryRecall.TryParseRef(hitRef, out var refScope, out var itemId))
            {
                throw new ArgumentException($"'{hitRef}' is not a memory search ref ('{{scope}}#{{id}}').", nameof(hitRef));
            }
            if (!scope.MayRead(refScope)) { throw new UnauthorizedAccessException($"Memory scope '{scope}' cannot read '{refScope}'."); }
            return MemoryScopeExpansion.ExpandInScope(owner.Aggregate, refScope, hitRef, itemId, Math.Clamp(neighbors, 0, 12))
                ?? throw new KeyNotFoundException($"Memory item '{hitRef}' was not found.");
        });

    public Task<MemoryTranscript> ReadTranscript(string conversationId, string turnId, int around = 1)
        => owner.Tracked(nameof(ReadTranscript), BrainActivityKind.MemoryRead, async () =>
        {
            owner.RequireSameBrainAccess();
            ArgumentException.ThrowIfNullOrWhiteSpace(turnId);
            if (!ConversationId.TryParse(conversationId, out var convId)) { throw new ArgumentException($"Invalid conversation id '{conversationId}'.", nameof(conversationId)); }
            MemoryScopeExpansion.GuardTranscriptScopeAccess(scope, convId);
            var view = await owner.ReadConversationAsync(convId);
            return MemoryScopeExpansion.BuildTranscriptWindow(scope, convId, view, turnId.Trim(), around);
        });

    private Task<MemoryNote> RememberNoteCoreAsync(string methodScope, string subject, string body, int importance, string kind, string method)
        => owner.Tracked(method, BrainActivityKind.MemoryWrite, async () =>
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(subject);
            ArgumentException.ThrowIfNullOrWhiteSpace(body);
            var embedding = await owner.Embedder.EmbedAsync($"{subject.Trim()}: {body.Trim()}");
            var trust = owner.IsAgentCaller() ? MemoryTrust.Agent : MemoryTrust.Owner;
            await owner.EnsureLegacyMigratedAsync(scope);
            var note = owner.Aggregate.RememberNote(scope, kind, methodScope, trust, subject, body, importance, owner.NowUtc, embedding);
            await owner.CommitAsync();
            return note;
        });
}
