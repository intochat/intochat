using IntoChat.OS.Modules.Flutter.Conversations;

namespace IntoChat.OS.Modules.AI.Memory;

internal static class MemoryScopeExpansion
{
    private const int MaxTranscriptEntries = 48;
    private const int MaxTranscriptEntryCharacters = 2_000;
    private const string FactType = "fact";

    internal static MemoryRecallHit[] CombineRecallHits(MemoryRecallPack pack)
    {
        var hits = new List<MemoryRecallHit>(pack.RecalledItems.Length + pack.OwnerRules.Length);
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var item in pack.RecalledItems) { if (seen.Add(item.Id)) { hits.Add(item); } }
        foreach (var rule in pack.OwnerRules)
        {
            if (seen.Add(rule.Id)) { hits.Add(new MemoryRecallHit(rule.Id, rule.Kind, $"[{rule.Scope}] {rule.Subject}: {rule.Body}", 1.0)); }
        }
        return [.. hits];
    }

    internal static MemoryExpansion? ExpandInScope(MemoryAggregate aggregate, MemoryScope target, string hitRef, string itemId, int count)
    {
        var scopeKey = target.ToString();
        var (notes, facts, edges) = (aggregate.NotesIn(target), aggregate.FactsIn(target), aggregate.EdgesIn(target));
        if (aggregate.EpisodesIn(target).FirstOrDefault(ep => ep.Id == itemId) is { } episode)
        {
            MemorySearchHit[] around = [.. aggregate.EpisodesIn(target)
                .Where(o => o.Id != episode.Id && string.Equals(o.Agent, episode.Agent, StringComparison.Ordinal))
                .OrderBy(o => Math.Abs((o.RecordedAt - episode.RecordedAt).Ticks)).Take(count)
                .Select(o => new MemorySearchHit(MemoryRecall.RefOf(scopeKey, o.Id), scopeKey, "episode", MemoryRecall.Snippet(o.Summary), o.Importance, o.RecordedAt))];
            return new MemoryExpansion(hitRef, scopeKey, "episode", episode.Summary, around);
        }

        if (notes.FirstOrDefault(n => n.Id == itemId) is { } openNote)
        {
            var keys = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { openNote.Subject };
            foreach (var entity in openNote.Entities ?? []) { keys.Add(entity); }
            return new MemoryExpansion(hitRef, scopeKey, openNote.Kind, $"[{openNote.Scope}] {openNote.Subject}: {openNote.Body}", Linked(scopeKey, itemId, keys, count, notes, facts, edges));
        }

        if (facts.FirstOrDefault(f => f.Id == itemId) is { } openFact)
        {
            return new MemoryExpansion(hitRef, scopeKey, FactType, $"{openFact.Subject}: {openFact.Text}",
                Linked(scopeKey, itemId, new HashSet<string>(StringComparer.OrdinalIgnoreCase) { openFact.Subject }, count, notes, facts, edges));
        }

        return null;
    }

    internal static void GuardTranscriptScopeAccess(MemoryScope scope, ConversationId convId)
    {
        if (scope.Kind == MemoryScope.Variant.App) { throw new UnauthorizedAccessException($"Memory scope '{scope}' cannot read conversation transcripts."); }
        if (scope.Kind == MemoryScope.Variant.Squad && !string.Equals(scope.Owner, convId.Value, StringComparison.Ordinal))
        {
            throw new UnauthorizedAccessException($"Squad memory '{scope}' reads only its own room.");
        }
    }

    internal static MemoryTranscript BuildTranscriptWindow(MemoryScope scope, ConversationId convId, ConversationView view, string turn, int around)
    {
        if (view.TrustPosture != ThreadTrustPosture.OwnerTrusted) { throw new UnauthorizedAccessException("Transcripts are read only from owner-trusted conversations."); }
        if (scope.Kind == MemoryScope.Variant.Agent && !view.SeatedAgents.Any(agent => string.Equals(agent.AgentId, "agent-" + scope.Owner, StringComparison.Ordinal)))
        {
            throw new UnauthorizedAccessException($"Agent memory '{scope}' reads only conversations its agent is seated in.");
        }

        var runs = view.Entries.Select(entry => EntryIds.RunOf(entry.Id)).OfType<string>().Distinct(StringComparer.Ordinal).ToList();
        var index = runs.IndexOf(turn);
        if (index < 0) { throw new KeyNotFoundException($"Turn '{turn}' was not found in conversation '{convId.Value}'."); }

        var span = Math.Clamp(around, 0, 3);
        var window = runs.Skip(Math.Max(0, index - span)).Take(index - Math.Max(0, index - span) + span + 1).ToHashSet(StringComparer.Ordinal);
        var entries = view.Entries.Where(e => EntryIds.RunOf(e.Id) is { } r && window.Contains(r)).Select(ToTranscriptEntry).Where(static e => e.Text.Length > 0).ToList();
        var truncated = entries.Count > MaxTranscriptEntries || entries.Any(static e => e.Text.Length > MaxTranscriptEntryCharacters);
        return new MemoryTranscript(convId.Value, turn, [.. entries.Take(MaxTranscriptEntries).Select(static e => e.Text.Length > MaxTranscriptEntryCharacters ? e with { Text = e.Text[..MaxTranscriptEntryCharacters] } : e)], truncated);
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
        var speaker = entry.By switch { Participant.Human human => human.Account.Value, Participant.Assistant assistant => assistant.AgentId, _ => "unknown" };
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
