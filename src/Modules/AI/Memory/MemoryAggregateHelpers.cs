using DigitalBrain.Invocation;

namespace IntoChat.OS.Modules.AI.Memory;

internal static class MemoryAggregateHelpers
{
    internal static bool MergeLegacy(
        string legacyKey,
        MemoryAggregateState legacy,
        MemoryScope scope,
        HashSet<string> legacyMigratedKeys,
        Dictionary<string, MemoryNoteRecord> notes,
        Dictionary<string, MemoryFactRecord> facts,
        Dictionary<string, MemoryEpisodeRecord> episodes,
        List<MemoryEdgeRecord> edges)
    {
        ArgumentNullException.ThrowIfNull(legacy);
        if (!legacyMigratedKeys.Add(legacyKey.Trim())) { return false; }

        var (kind, owner, rescoping) = (MemoryScopeRecord.KindOf(scope), scope.Owner, scope != MemoryScope.Brain);
        var changed = false;

        foreach (var note in legacy.Notes ?? [])
        {
            var scoped = note.ScopeKind == 0 && string.IsNullOrEmpty(note.ScopeOwner) && rescoping ? note with { ScopeKind = kind, ScopeOwner = owner } : note;
            changed |= notes.TryAdd(MemoryAggregate.EntryKey(scoped.BrainScope, scoped.Id), scoped);
        }
        foreach (var fact in legacy.Facts ?? [])
        {
            var scoped = fact.ScopeKind == 0 && string.IsNullOrEmpty(fact.ScopeOwner) && rescoping ? fact with { ScopeKind = kind, ScopeOwner = owner } : fact;
            changed |= facts.TryAdd(MemoryAggregate.EntryKey(scoped.BrainScope, scoped.Id), scoped);
        }
        foreach (var episode in legacy.Episodes ?? [])
        {
            var scoped = episode.ScopeKind == 0 && string.IsNullOrEmpty(episode.ScopeOwner) && rescoping ? episode with { ScopeKind = kind, ScopeOwner = owner } : episode;
            changed |= episodes.TryAdd(MemoryAggregate.EntryKey(scoped.BrainScope, scoped.Id), scoped);
        }
        foreach (var edge in legacy.Edges ?? [])
        {
            var scoped = edge.ScopeKind == 0 && string.IsNullOrEmpty(edge.ScopeOwner) && rescoping ? edge with { ScopeKind = kind, ScopeOwner = owner } : edge;
            if (!edges.Any(e => e.BrainScope == scoped.BrainScope && string.Equals(e.SourceEntity, scoped.SourceEntity, StringComparison.Ordinal)
                && string.Equals(e.TargetEntity, scoped.TargetEntity, StringComparison.Ordinal) && string.Equals(e.Relation, scoped.Relation, StringComparison.OrdinalIgnoreCase)))
            {
                edges.Add(scoped);
                changed = true;
            }
        }

        return changed;
    }

    internal static MemoryAggregateState? DeserializeLegacy(ReadOnlyMemory<byte> bytes)
    {
        if (bytes.IsEmpty) { return null; }
        try { return RuntimeProtocol.Deserialize(bytes.Span, typeof(MemoryAggregateState)) as MemoryAggregateState; }
        catch (System.Text.Json.JsonException) { return null; }
    }
}
