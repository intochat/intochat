using System.Security.Cryptography;
using System.Text;

namespace IntoChat.OS.Modules.AI.Memory;

internal sealed class MemoryAggregate
{
    internal const int MaxEpisodes = 1024;
    internal const int MaxFacts = 4096;
    internal const int MaxEdges = 4096;
    internal const int MaxNotes = 2048;

    private readonly Dictionary<string, MemoryNoteRecord> _notes = new(StringComparer.Ordinal);
    private readonly Dictionary<string, MemoryFactRecord> _facts = new(StringComparer.Ordinal);
    private readonly Dictionary<string, MemoryEpisodeRecord> _episodes = new(StringComparer.Ordinal);
    private readonly List<MemoryEdgeRecord> _edges = [];
    private readonly HashSet<string> _legacyMigratedKeys = new(StringComparer.Ordinal);

    private MemoryAggregate(MemoryAggregateState state)
    {
        Revision = state.Revision;
        foreach (var key in state.LegacyMigratedKeys ?? []) { _legacyMigratedKeys.Add(key.Trim()); }
        foreach (var note in state.Notes ?? []) { _notes[EntryKey(note.BrainScope, note.Id)] = note; }
        foreach (var fact in state.Facts ?? []) { _facts[EntryKey(fact.BrainScope, fact.Id)] = fact; }
        foreach (var episode in state.Episodes ?? []) { _episodes[EntryKey(episode.BrainScope, episode.Id)] = episode; }
        foreach (var edge in state.Edges ?? []) { _edges.Add(edge); }
    }

    public long Revision { get; private set; }
    private void Touch() => Revision++;

    public static MemoryAggregate Load(MemoryAggregateState state) { ArgumentNullException.ThrowIfNull(state); return new(state); }
    public static MemoryAggregate Empty() => new(new MemoryAggregateState());

    public MemorySnapshot Snapshot(MemoryScope scope) => new(Revision, EpisodesIn(scope), FactsIn(scope)) { Notes = NotesIn(scope), Edges = EdgesIn(scope) };

    public MemoryNote[] NotesIn(MemoryScope scope)
        => [.. _notes.Values.Where(n => n.BrainScope == scope).OrderByDescending(static n => n.Importance).ThenByDescending(static n => n.RecordedAt).Select(ToNote)];

    public MemoryFact[] FactsIn(MemoryScope scope)
        => [.. _facts.Values.Where(f => f.BrainScope == scope).OrderByDescending(static f => f.RecordedAt).Select(static f => new MemoryFact(f.Id, f.Subject, f.Text, f.Importance, f.RecordedAt))];

    public MemoryEpisode[] EpisodesIn(MemoryScope scope)
        => [.. _episodes.Values.Where(e => e.BrainScope == scope).OrderByDescending(static e => e.RecordedAt).Select(static e => new MemoryEpisode(e.Id, e.Agent, e.Summary, e.Importance, e.RecordedAt))];

    public MemoryGraphEdge[] EdgesIn(MemoryScope scope)
        => [.. _edges.Where(e => e.BrainScope == scope).Select(static e => new MemoryGraphEdge(e.SourceEntity, e.TargetEntity, e.Relation, e.Weight))];

    public MemoryNote[] NotesMatching(MemoryScope scope, string? filter)
    {
        var clean = string.IsNullOrWhiteSpace(filter) ? null : filter.Trim();
        return [.. NotesIn(scope).Where(n => clean is null || string.Equals(n.Scope, clean, StringComparison.OrdinalIgnoreCase))];
    }

    public MemoryNote[] NotesVisibleTo(MemoryScope reader) => [.. AllScopes().Where(reader.MayRead).SelectMany(NotesIn)];
    public MemoryFact[] FactsVisibleTo(MemoryScope reader) => [.. AllScopes().Where(reader.MayRead).SelectMany(FactsIn)];
    public MemoryEpisode[] EpisodesVisibleTo(MemoryScope reader) => [.. AllScopes().Where(reader.MayRead).SelectMany(EpisodesIn)];
    public MemoryGraphEdge[] EdgesVisibleTo(MemoryScope reader) => [.. AllScopes().Where(reader.MayRead).SelectMany(EdgesIn)];

    public MemoryScope[] AllScopes()
    {
        var scopes = new List<MemoryScope> { MemoryScope.Brain };
        foreach (var note in _notes.Values) { AddScope(scopes, note.BrainScope); }
        foreach (var fact in _facts.Values) { AddScope(scopes, fact.BrainScope); }
        foreach (var episode in _episodes.Values) { AddScope(scopes, episode.BrainScope); }
        foreach (var edge in _edges) { AddScope(scopes, edge.BrainScope); }
        return [.. scopes.OrderByDescending(static s => s.ToString(), StringComparer.Ordinal)];
    }

    public bool Contains(MemoryScope scope, string itemId)
        => _notes.ContainsKey(EntryKey(scope, itemId)) || _facts.ContainsKey(EntryKey(scope, itemId)) || _episodes.ContainsKey(EntryKey(scope, itemId));

    public MemoryEpisode CaptureEpisode(MemoryScope scope, string agent, string summary, int importance, DateTimeOffset at)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(agent);
        ArgumentException.ThrowIfNullOrWhiteSpace(summary);
        var id = ContentId("episode", agent.Trim(), summary.Trim());
        var key = EntryKey(scope, id);
        if (_episodes.TryGetValue(key, out var known)) { return new MemoryEpisode(known.Id, known.Agent, known.Summary, known.Importance, known.RecordedAt); }

        var record = new MemoryEpisodeRecord(id, agent.Trim(), summary.Trim(), Math.Clamp(importance, 1, 10), at) { ScopeKind = MemoryScopeRecord.KindOf(scope), ScopeOwner = scope.Owner };
        _episodes[key] = record;
        TrimCollection(_episodes, scope, MaxEpisodes, static e => e.BrainScope, static e => e.RecordedAt, static e => e.Id);
        Touch();
        return new MemoryEpisode(record.Id, record.Agent, record.Summary, record.Importance, record.RecordedAt);
    }

    public MemoryFact RememberFact(MemoryScope scope, string subject, string text, int importance, DateTimeOffset at)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(subject);
        ArgumentException.ThrowIfNullOrWhiteSpace(text);
        var record = new MemoryFactRecord(ContentId("fact", subject.Trim().ToLowerInvariant(), text.Trim().ToLowerInvariant()), subject.Trim(), text.Trim(), Math.Clamp(importance, 1, 10), at)
        { ScopeKind = MemoryScopeRecord.KindOf(scope), ScopeOwner = scope.Owner };
        var key = EntryKey(scope, record.Id);
        _facts.Remove(key);
        _facts[key] = record;
        TrimCollection(_facts, scope, MaxFacts, static f => f.BrainScope, static f => f.RecordedAt, static f => f.Id);
        Touch();
        return new MemoryFact(record.Id, record.Subject, record.Text, record.Importance, record.RecordedAt);
    }

    public MemoryNote RememberNote(MemoryScope scope, string kind, string methodScope, MemoryTrust trust, string subject, string body, int importance, DateTimeOffset at, float[]? embedding)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(subject);
        ArgumentException.ThrowIfNullOrWhiteSpace(body);
        var (normalizedScope, trimmedSubject) = (string.IsNullOrWhiteSpace(methodScope) ? "owner" : methodScope.Trim(), subject.Trim());
        var record = new MemoryNoteRecord(Guid.NewGuid().ToString("N"), kind, normalizedScope, trust, trimmedSubject, body.Trim(), Math.Clamp(importance, 1, 10), at, embedding, ExtractEntities(normalizedScope, trimmedSubject))
        { ScopeKind = MemoryScopeRecord.KindOf(scope), ScopeOwner = scope.Owner };

        foreach (var k in _notes.Values.Where(e => e.BrainScope == scope && string.Equals(e.Scope, record.Scope, StringComparison.OrdinalIgnoreCase) && string.Equals(e.Subject, record.Subject, StringComparison.OrdinalIgnoreCase) && e.Trust <= record.Trust)
            .Select(static e => EntryKey(e.BrainScope, e.Id)).ToArray()) { _notes.Remove(k); }

        _notes[EntryKey(scope, record.Id)] = record;
        TrimCollection(_notes, scope, MaxNotes, static n => n.BrainScope, static n => n.RecordedAt, static n => n.Id);
        Touch();
        return ToNote(record);
    }

    public MemoryNote PromoteNote(MemoryScope scope, string noteId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(noteId);
        var key = EntryKey(scope, noteId.Trim());
        if (!_notes.TryGetValue(key, out var target)) { throw new KeyNotFoundException($"Memory note '{noteId}' was not found."); }
        var updated = target with { Trust = MemoryTrust.Owner };
        _notes[key] = updated;
        Touch();
        return ToNote(updated);
    }

    public bool Delete(MemoryScope scope, string itemId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(itemId);
        var key = EntryKey(scope, itemId.Trim());
        if (_notes.Remove(key) || _episodes.Remove(key) || _facts.Remove(key)) { Touch(); return true; }
        return false;
    }

    public MemoryGraphEdge LinkEntities(MemoryScope scope, MemoryGraphEdge edge)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(edge.SourceEntity);
        ArgumentException.ThrowIfNullOrWhiteSpace(edge.Relation);
        ArgumentException.ThrowIfNullOrWhiteSpace(edge.TargetEntity);
        var normalized = new MemoryEdgeRecord(edge.SourceEntity.Trim(), edge.TargetEntity.Trim(), edge.Relation.Trim(), Math.Clamp(edge.Weight, 0.1, 2.0))
        { ScopeKind = MemoryScopeRecord.KindOf(scope), ScopeOwner = scope.Owner };
        _edges.RemoveAll(e => e.BrainScope == scope && string.Equals(e.SourceEntity, normalized.SourceEntity, StringComparison.Ordinal)
            && string.Equals(e.TargetEntity, normalized.TargetEntity, StringComparison.Ordinal) && string.Equals(e.Relation, normalized.Relation, StringComparison.OrdinalIgnoreCase));
        _edges.Add(normalized);
        foreach (var edgeItem in _edges.Where(e => e.BrainScope == scope).OrderByDescending(static e => e.SourceEntity, StringComparer.Ordinal).Skip(MaxEdges).ToArray()) { _edges.Remove(edgeItem); }
        Touch();
        return new MemoryGraphEdge(normalized.SourceEntity, normalized.TargetEntity, normalized.Relation, normalized.Weight);
    }

    public bool MergeLegacy(string legacyKey, MemoryAggregateState legacy, MemoryScope scope)
    {
        var changed = MemoryAggregateHelpers.MergeLegacy(legacyKey, legacy, scope, _legacyMigratedKeys, _notes, _facts, _episodes, _edges);
        if (changed) { Revision = Math.Max(Revision + 1, legacy.Revision); }
        return changed;
    }

    public bool IsLegacyMigrated(string key) => _legacyMigratedKeys.Contains(key.Trim());
    public void MarkLegacyMigrated(string key) => _legacyMigratedKeys.Add(key.Trim());

    public static MemoryAggregateState? DeserializeLegacy(ReadOnlyMemory<byte> bytes)
        => MemoryAggregateHelpers.DeserializeLegacy(bytes);

    public MemoryAggregateState Materialize(long revision) => new()
    {
        Revision = revision,
        Episodes = [.. _episodes.Values.OrderBy(static e => e.RecordedAt).ThenBy(static e => e.Id, StringComparer.Ordinal)],
        Facts = [.. _facts.Values.OrderBy(static f => f.RecordedAt).ThenBy(static f => f.Id, StringComparer.Ordinal)],
        Notes = [.. _notes.Values.OrderBy(static n => n.RecordedAt).ThenBy(static n => n.Id, StringComparer.Ordinal)],
        Edges = [.. _edges.OrderBy(static e => e.BrainScope.ToString(), StringComparer.Ordinal).ThenBy(static e => e.SourceEntity, StringComparer.Ordinal)],
        LegacyMigratedKeys = [.. _legacyMigratedKeys.OrderBy(static k => k, StringComparer.Ordinal)],
    };

    internal static MemoryNote ToNote(MemoryNoteRecord r) => new(r.Id, r.Kind, r.Scope, r.Trust, r.Subject, r.Body, r.Importance, r.RecordedAt, r.Embedding, r.Entities);
    internal static string EntryKey(MemoryScope scope, string id) => scope.ToString() + "\u001f" + id;
    internal static string ContentId(string kind, params string[] parts) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(kind + "\u001f" + string.Join('\u001f', parts))).AsSpan(0, 16));

    private static string[] ExtractEntities(string scope, string subject)
    {
        var list = new List<string>();
        if (!string.IsNullOrWhiteSpace(scope) && !string.Equals(scope, "owner", StringComparison.OrdinalIgnoreCase) && !string.Equals(scope, "global", StringComparison.OrdinalIgnoreCase)) { list.Add(scope); }
        if (!string.IsNullOrWhiteSpace(subject)) { list.Add(subject); }
        return [.. list.Distinct(StringComparer.OrdinalIgnoreCase)];
    }

    private static void AddScope(List<MemoryScope> scopes, MemoryScope scope) { if (!scopes.Contains(scope)) { scopes.Add(scope); } }

    private static void TrimCollection<TRec>(
        Dictionary<string, TRec> map, MemoryScope scope, int max, Func<TRec, MemoryScope> scopeOf, Func<TRec, DateTimeOffset> recordedOf, Func<TRec, string> idOf)
    {
        foreach (var key in map.Values.Where(v => scopeOf(v) == scope).OrderByDescending(recordedOf).ThenByDescending(idOf, StringComparer.Ordinal)
            .Skip(max).Select(v => EntryKey(scopeOf(v), idOf(v))).ToArray())
        {
            map.Remove(key);
        }
    }
}
