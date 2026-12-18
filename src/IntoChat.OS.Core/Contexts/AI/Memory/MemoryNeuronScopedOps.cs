using DigitalBrain;
using DigitalBrain.Kernel;
using IntoChat.OS.Modules.Flutter.Conversations;

namespace IntoChat.OS.Modules.AI.Memory;

/// <summary>
/// Scope-bound operations for <see cref="MemoryNeuron"/> extracted so the <c>[Neuron]</c> shell stays under 250 LOC.
/// </summary>
internal sealed class MemoryNeuronScopedOps(MemoryNeuron owner, MemoryScope scope)
{
    private const int MaxTranscriptEntries = 48;
    private const int MaxTranscriptEntryCharacters = 2_000;
    private const string FactType = "fact";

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
            if (owner.Aggregate.Revision == before)
            {
                return episode;
            }

            await owner.CommitAsync();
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

    public Task<MemoryNote> PromoteNote(string noteId)
        => owner.Tracked(nameof(PromoteNote), BrainActivityKind.MemoryWrite, async () =>
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(noteId);
            if (owner.IsAgentCaller())
            {
                throw new DigitalBrain.Rules.RuleViolationException(
                    new DigitalBrain.Rules.Rejected("PromoteNote", ["owner-only"], ["Only a person may promote a memory note to owner rule trust."]));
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
            var existing = owner.Aggregate.NotesIn(scope).FirstOrDefault(note => string.Equals(note.Id, id, StringComparison.Ordinal));
            if (existing is { Trust: MemoryTrust.Owner } && owner.IsAgentCaller())
            {
                throw new DigitalBrain.Rules.RuleViolationException(
                    new DigitalBrain.Rules.Rejected("Delete", ["owner-only"], ["Only a person may delete an owner-trusted rule."]));
            }

            if (!owner.Aggregate.Delete(scope, id))
            {
                return false;
            }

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
            var edge = new MemoryGraphEdge(sourceEntity, targetEntity, relation, weight);
            var linked = owner.Aggregate.LinkEntities(scope, edge);
            await owner.CommitAsync();
            return linked;
        });

    public Task<MemoryRecallHit[]> Recall(string query, int limit = 5)
        => owner.Tracked<MemoryRecallHit[]>(nameof(Recall), BrainActivityKind.MemoryRead, async () =>
        {
            var pack = await RecallPack(query, activeScope: null, limit);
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
            var ownerRules = owner.Aggregate.NotesVisibleTo(scope)
                .Where(note => note.Trust == MemoryTrust.Owner && HybridMemoryScorer.ScopeMatches(note.Scope, inferredScope))
                .OrderByDescending(static note => note.Importance)
                .ThenByDescending(static note => note.RecordedAt)
                .Take(12)
                .ToArray();

            if (string.IsNullOrWhiteSpace(query) || limit <= 0)
            {
                return new MemoryRecallPack(ownerRules, []);
            }

            var queryEmbedding = await owner.Embedder.EmbedAsync(query);
            var hits = MemoryRecall.Candidates(owner.Aggregate, scope, query, queryEmbedding)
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

            var now = owner.NowUtc;
            var queryEmbedding = await owner.Embedder.EmbedAsync(query);
            return [.. MemoryRecall.Candidates(owner.Aggregate, scope, query, queryEmbedding)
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
            await owner.EnsureLegacyMigratedAsync(scope);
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

    public Task<MemoryTranscript> ReadTranscript(string conversationId, string turnId, int around = 1)
        => owner.Tracked(nameof(ReadTranscript), BrainActivityKind.MemoryRead, async () =>
        {
            owner.RequireSameBrainAccess();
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

            var view = await owner.ReadConversationAsync(convId);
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

    private MemoryExpansion? ExpandInScope(MemoryScope target, string hitRef, string itemId, int count)
    {
        var scopeKey = target.ToString();
        var notes = owner.Aggregate.NotesIn(target);
        var facts = owner.Aggregate.FactsIn(target);
        var edges = owner.Aggregate.EdgesIn(target);
        if (owner.Aggregate.EpisodesIn(target).FirstOrDefault(episode => episode.Id == itemId) is { } episode)
        {
            MemorySearchHit[] around = [.. owner.Aggregate.EpisodesIn(target)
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
}
