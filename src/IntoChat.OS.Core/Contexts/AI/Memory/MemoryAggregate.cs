using System.Security.Cryptography;
using System.Text;

namespace IntoChat.OS.Modules.AI.Memory;

/// <summary>
/// Pure domain model of one brain's memory: caps, content-addressed facts and episodes, deduplicated notes, entity edges,
/// deletion/forget and scope ownership. A POCO with no Orleans, JSON or framework attributes, so its invariants test
/// without a host. Reads answer one <see cref="MemoryScope"/> and writes return the scope's new aggregate value; the
/// neuron persists it through <see cref="MemoryAggregate.Materialize"/> only after the call succeeds.
/// </summary>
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
        foreach (var key in state.LegacyMigratedKeys ?? []) { _legacyMigratedKeys.Add(NormalizeKey(key)); }
        foreach (var note in state.Notes ?? []) { _notes[EntryKey(note.BrainScope, note.Id)] = note; }
        foreach (var fact in state.Facts ?? []) { _facts[EntryKey(fact.BrainScope, fact.Id)] = fact; }
        foreach (var episode in state.Episodes ?? []) { _episodes[EntryKey(episode.BrainScope, episode.Id)] = episode; }
        foreach (var edge in state.Edges ?? []) { _edges.Add(edge); }
    }

    public long Revision { get; private set; }

    /// <summary>Bumps the in-memory revision after a mutating call so callers know the aggregate changed.</summary>
    private void Touch() => Revision++;

    public static MemoryAggregate Load(MemoryAggregateState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        return new MemoryAggregate(state);
    }

    public static MemoryAggregate Empty() => new(new MemoryAggregateState());

    // --- reads ---

    public MemorySnapshot Snapshot(MemoryScope scope)
        => new(Revision, EpisodesIn(scope), FactsIn(scope))
        {
            Notes = NotesIn(scope),
            Edges = EdgesIn(scope),
        };

    public MemoryNote[] NotesIn(MemoryScope scope)
        => [.. _notes.Values
            .Where(note => note.BrainScope == scope)
            .OrderByDescending(static note => note.Importance)
            .ThenByDescending(static note => note.RecordedAt)
            .Select(ToNote)];

    public MemoryFact[] FactsIn(MemoryScope scope)
        => [.. _facts.Values.Where(fact => fact.BrainScope == scope).OrderByDescending(static fact => fact.RecordedAt).Select(static fact => new MemoryFact(fact.Id, fact.Subject, fact.Text, fact.Importance, fact.RecordedAt))];

    public MemoryEpisode[] EpisodesIn(MemoryScope scope)
        => [.. _episodes.Values.Where(episode => episode.BrainScope == scope).OrderByDescending(static episode => episode.RecordedAt).Select(static episode => new MemoryEpisode(episode.Id, episode.Agent, episode.Summary, episode.Importance, episode.RecordedAt))];

    public MemoryGraphEdge[] EdgesIn(MemoryScope scope)
        => [.. _edges.Where(edge => edge.BrainScope == scope).Select(static edge => new MemoryGraphEdge(edge.SourceEntity, edge.TargetEntity, edge.Relation, edge.Weight))];

    public MemoryNote[] NotesMatching(MemoryScope scope, string? filter)
    {
        var clean = string.IsNullOrWhiteSpace(filter) ? null : filter.Trim();
        return [.. NotesIn(scope).Where(note => clean is null || string.Equals(note.Scope, clean, StringComparison.OrdinalIgnoreCase))];
    }

    public MemoryNote[] NotesVisibleTo(MemoryScope reader)
        => [.. AllScopes().Where(reader.MayRead).SelectMany(NotesIn)];

    public MemoryFact[] FactsVisibleTo(MemoryScope reader)
        => [.. AllScopes().Where(reader.MayRead).SelectMany(FactsIn)];

    public MemoryEpisode[] EpisodesVisibleTo(MemoryScope reader)
        => [.. AllScopes().Where(reader.MayRead).SelectMany(EpisodesIn)];

    public MemoryGraphEdge[] EdgesVisibleTo(MemoryScope reader)
        => [.. AllScopes().Where(reader.MayRead).SelectMany(EdgesIn)];

    public MemoryScope[] AllScopes()
    {
        var scopes = new List<MemoryScope> { MemoryScope.Brain };
        foreach (var note in _notes.Values) { AddScope(scopes, note.BrainScope); }
        foreach (var fact in _facts.Values) { AddScope(scopes, fact.BrainScope); }
        foreach (var episode in _episodes.Values) { AddScope(scopes, episode.BrainScope); }
        foreach (var edge in _edges) { AddScope(scopes, edge.BrainScope); }
        return [.. scopes.OrderByDescending(static scope => scope.ToString(), StringComparer.Ordinal)];
    }

    public bool Contains(MemoryScope scope, string itemId)
        => _notes.ContainsKey(EntryKey(scope, itemId)) || _facts.ContainsKey(EntryKey(scope, itemId)) || _episodes.ContainsKey(EntryKey(scope, itemId));

    // --- writes: callers serialize the aggregate after a successful call; each method mutates nothing before validating ---

    public MemoryEpisode CaptureEpisode(MemoryScope scope, string agent, string summary, int importance, DateTimeOffset at)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(agent);
        ArgumentException.ThrowIfNullOrWhiteSpace(summary);
        var clamped = Math.Clamp(importance, 1, 10);
        var id = ContentId("episode", agent.Trim(), summary.Trim());
        var key = EntryKey(scope, id);
        if (_episodes.TryGetValue(key, out var known))
        {
            return new MemoryEpisode(known.Id, known.Agent, known.Summary, known.Importance, known.RecordedAt);
        }

        var record = new MemoryEpisodeRecord(id, agent.Trim(), summary.Trim(), clamped, at) { ScopeKind = MemoryScopeRecord.KindOf(scope), ScopeOwner = scope.Owner };
        _episodes[key] = record;
        TrimEpisodes(scope);
        Touch();
        return new MemoryEpisode(record.Id, record.Agent, record.Summary, record.Importance, record.RecordedAt);
    }

    public MemoryFact RememberFact(MemoryScope scope, string subject, string text, int importance, DateTimeOffset at)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(subject);
        ArgumentException.ThrowIfNullOrWhiteSpace(text);
        var record = new MemoryFactRecord(
            ContentId("fact", subject.Trim().ToLowerInvariant(), text.Trim().ToLowerInvariant()),
            subject.Trim(),
            text.Trim(),
            Math.Clamp(importance, 1, 10),
            at)
        {
            ScopeKind = MemoryScopeRecord.KindOf(scope),
            ScopeOwner = scope.Owner,
        };
        var key = EntryKey(scope, record.Id);
        _facts.Remove(key);
        _facts[key] = record;
        TrimFacts(scope);
        Touch();
        return new MemoryFact(record.Id, record.Subject, record.Text, record.Importance, record.RecordedAt);
    }

    public MemoryNote RememberNote(MemoryScope scope, string kind, string methodScope, MemoryTrust trust, string subject, string body, int importance, DateTimeOffset at, float[]? embedding)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(subject);
        ArgumentException.ThrowIfNullOrWhiteSpace(body);
        var normalizedScope = string.IsNullOrWhiteSpace(methodScope) ? "owner" : methodScope.Trim();
        var trimmedSubject = subject.Trim();
        var trimmedBody = body.Trim();
        var record = new MemoryNoteRecord(
            Guid.NewGuid().ToString("N"),
            kind,
            normalizedScope,
            trust,
            trimmedSubject,
            trimmedBody,
            Math.Clamp(importance, 1, 10),
            at,
            embedding,
            ExtractEntities(normalizedScope, trimmedSubject))
        {
            ScopeKind = MemoryScopeRecord.KindOf(scope),
            ScopeOwner = scope.Owner,
        };

        var replaced = _notes.Values
            .Where(existing => existing.BrainScope == scope
                && string.Equals(existing.Scope, record.Scope, StringComparison.OrdinalIgnoreCase)
                && string.Equals(existing.Subject, record.Subject, StringComparison.OrdinalIgnoreCase)
                && existing.Trust <= record.Trust)
            .Select(static existing => EntryKey(existing.BrainScope, existing.Id))
            .ToArray();
        foreach (var key in replaced) { _notes.Remove(key); }

        _notes[EntryKey(scope, record.Id)] = record;
        TrimNotes(scope);
        Touch();
        return ToNote(record);
    }

    public MemoryNote PromoteNote(MemoryScope scope, string noteId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(noteId);
        var key = EntryKey(scope, noteId.Trim());
        if (!_notes.TryGetValue(key, out var target))
        {
            throw new KeyNotFoundException($"Memory note '{noteId}' was not found.");
        }

        var updated = target with { Trust = MemoryTrust.Owner };
        _notes[key] = updated;
        Touch();
        return ToNote(updated);
    }

    public bool Delete(MemoryScope scope, string itemId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(itemId);
        var id = itemId.Trim();
        var key = EntryKey(scope, id);
        if (_notes.Remove(key)) { Touch(); return true; }
        if (_episodes.Remove(key)) { Touch(); return true; }
        if (_facts.Remove(key)) { Touch(); return true; }
        return false;
    }

    public MemoryGraphEdge LinkEntities(MemoryScope scope, MemoryGraphEdge edge)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(edge.SourceEntity);
        ArgumentException.ThrowIfNullOrWhiteSpace(edge.Relation);
        ArgumentException.ThrowIfNullOrWhiteSpace(edge.TargetEntity);
        var normalized = new MemoryEdgeRecord(
            edge.SourceEntity.Trim(),
            edge.TargetEntity.Trim(),
            edge.Relation.Trim(),
            Math.Clamp(edge.Weight, 0.1, 2.0))
        {
            ScopeKind = MemoryScopeRecord.KindOf(scope),
            ScopeOwner = scope.Owner,
        };
        _edges.RemoveAll(existing => existing.BrainScope == scope
            && string.Equals(existing.SourceEntity, normalized.SourceEntity, StringComparison.Ordinal)
            && string.Equals(existing.TargetEntity, normalized.TargetEntity, StringComparison.Ordinal)
            && string.Equals(existing.Relation, normalized.Relation, StringComparison.OrdinalIgnoreCase));
        _edges.Add(normalized);
        TrimEdges(scope);
        Touch();
        return new MemoryGraphEdge(normalized.SourceEntity, normalized.TargetEntity, normalized.Relation, normalized.Weight);
    }

    /// <summary>Folds a legacy per-scope state record into this aggregate, re-scoping entries that carry no scope of their own.</summary>
    public bool MergeLegacy(string legacyKey, MemoryAggregateState legacy, MemoryScope scope)
    {
        ArgumentNullException.ThrowIfNull(legacy);
        var key = NormalizeKey(legacyKey);
        if (!_legacyMigratedKeys.Add(key))
        {
            return false;
        }

        var changed = false;
        foreach (var note in legacy.Notes ?? [])
        {
            var scoped = note.ScopeKind == 0 && string.IsNullOrEmpty(note.ScopeOwner) && scope != MemoryScope.Brain
                ? note with { ScopeKind = MemoryScopeRecord.KindOf(scope), ScopeOwner = scope.Owner }
                : note;
            changed |= _notes.TryAdd(EntryKey(scoped.BrainScope, scoped.Id), scoped);
        }
        foreach (var fact in legacy.Facts ?? [])
        {
            var scoped = fact.ScopeKind == 0 && string.IsNullOrEmpty(fact.ScopeOwner) && scope != MemoryScope.Brain
                ? fact with { ScopeKind = MemoryScopeRecord.KindOf(scope), ScopeOwner = scope.Owner }
                : fact;
            changed |= _facts.TryAdd(EntryKey(scoped.BrainScope, scoped.Id), scoped);
        }
        foreach (var episode in legacy.Episodes ?? [])
        {
            var scoped = episode.ScopeKind == 0 && string.IsNullOrEmpty(episode.ScopeOwner) && scope != MemoryScope.Brain
                ? episode with { ScopeKind = MemoryScopeRecord.KindOf(scope), ScopeOwner = scope.Owner }
                : episode;
            changed |= _episodes.TryAdd(EntryKey(scoped.BrainScope, scoped.Id), scoped);
        }
        foreach (var edge in legacy.Edges ?? [])
        {
            var scoped = edge.ScopeKind == 0 && string.IsNullOrEmpty(edge.ScopeOwner) && scope != MemoryScope.Brain
                ? edge with { ScopeKind = MemoryScopeRecord.KindOf(scope), ScopeOwner = scope.Owner }
                : edge;
            if (!_edges.Any(existing => existing.BrainScope == scoped.BrainScope
                && string.Equals(existing.SourceEntity, scoped.SourceEntity, StringComparison.Ordinal)
                && string.Equals(existing.TargetEntity, scoped.TargetEntity, StringComparison.Ordinal)
                && string.Equals(existing.Relation, scoped.Relation, StringComparison.OrdinalIgnoreCase)))
            {
                _edges.Add(scoped);
                changed = true;
            }
        }
        return changed;
    }

    public bool IsLegacyMigrated(string key) => _legacyMigratedKeys.Contains(NormalizeKey(key));

    /// <summary>Records a legacy key whose stored state had nothing to fold in, so it is not read again.</summary>
    public void MarkLegacyMigrated(string key) => _legacyMigratedKeys.Add(NormalizeKey(key));

    /// <summary>
    /// Deserializes a legacy per-scope <c>MemoryState</c> (the pre-aggregate shape: same fields, records without
    /// <c>ScopeKind</c>/<c>ScopeOwner</c>) as an aggregate state. Null when the bytes are not that shape.
    /// </summary>
    public static MemoryAggregateState? DeserializeLegacy(ReadOnlyMemory<byte> bytes)
    {
        if (bytes.IsEmpty) { return null; }
        try
        {
            return DigitalBrain.Invocation.RuntimeProtocol.Deserialize(bytes.Span, typeof(MemoryAggregateState)) as MemoryAggregateState;
        }
        catch (System.Text.Json.JsonException)
        {
            return null;
        }
    }

    /// <summary>The value to persist at <paramref name="revision"/> (the loaded one, or one past it on a write).</summary>
    public MemoryAggregateState Materialize(long revision)
        => new()
        {
            Revision = revision,
            Episodes = [.. _episodes.Values.OrderBy(static episode => episode.RecordedAt).ThenBy(static episode => episode.Id, StringComparer.Ordinal)],
            Facts = [.. _facts.Values.OrderBy(static fact => fact.RecordedAt).ThenBy(static fact => fact.Id, StringComparer.Ordinal)],
            Notes = [.. _notes.Values.OrderBy(static note => note.RecordedAt).ThenBy(static note => note.Id, StringComparer.Ordinal)],
            Edges = [.. _edges.OrderBy(static edge => edge.BrainScope.ToString(), StringComparer.Ordinal).ThenBy(static edge => edge.SourceEntity, StringComparer.Ordinal)],
            LegacyMigratedKeys = [.. _legacyMigratedKeys.OrderBy(static key => key, StringComparer.Ordinal)],
        };

    internal static MemoryNote ToNote(MemoryNoteRecord record)
        => new(record.Id, record.Kind, record.Scope, record.Trust, record.Subject, record.Body, record.Importance, record.RecordedAt, record.Embedding, record.Entities);

    internal static string EntryKey(MemoryScope scope, string id) => scope.ToString() + "\u001f" + id;

    // SHA-256 over the item's identity, so the same fact or episode written twice is one item.
    internal static string ContentId(string kind, params string[] parts)
    {
        var bytes = SHA256.HashData(Encoding.UTF8.GetBytes(kind + "\u001f" + string.Join('\u001f', parts)));
        return Convert.ToHexStringLower(bytes.AsSpan(0, 16));
    }

    private static string NormalizeKey(string key) => key.Trim();

    private static string[] ExtractEntities(string scope, string subject)
    {
        var list = new List<string>();
        if (!string.IsNullOrWhiteSpace(scope)
            && !string.Equals(scope, "owner", StringComparison.OrdinalIgnoreCase)
            && !string.Equals(scope, "global", StringComparison.OrdinalIgnoreCase))
        {
            list.Add(scope);
        }
        if (!string.IsNullOrWhiteSpace(subject))
        {
            list.Add(subject);
        }
        return [.. list.Distinct(StringComparer.OrdinalIgnoreCase)];
    }

    private static void AddScope(List<MemoryScope> scopes, MemoryScope scope)
    {
        if (!scopes.Contains(scope)) { scopes.Add(scope); }
    }

    private void TrimEpisodes(MemoryScope scope)
    {
        foreach (var id in _episodes.Values.Where(episode => episode.BrainScope == scope)
            .OrderByDescending(static episode => episode.RecordedAt).ThenByDescending(static episode => episode.Id, StringComparer.Ordinal)
            .Skip(MaxEpisodes).Select(static episode => EntryKey(episode.BrainScope, episode.Id)).ToArray())
        {
            _episodes.Remove(id);
        }
    }

    private void TrimFacts(MemoryScope scope)
    {
        foreach (var id in _facts.Values.Where(fact => fact.BrainScope == scope)
            .OrderByDescending(static fact => fact.RecordedAt).ThenByDescending(static fact => fact.Id, StringComparer.Ordinal)
            .Skip(MaxFacts).Select(static fact => EntryKey(fact.BrainScope, fact.Id)).ToArray())
        {
            _facts.Remove(id);
        }
    }

    private void TrimNotes(MemoryScope scope)
    {
        foreach (var id in _notes.Values.Where(note => note.BrainScope == scope)
            .OrderByDescending(static note => note.RecordedAt).ThenByDescending(static note => note.Id, StringComparer.Ordinal)
            .Skip(MaxNotes).Select(static note => EntryKey(note.BrainScope, note.Id)).ToArray())
        {
            _notes.Remove(id);
        }
    }

    private void TrimEdges(MemoryScope scope)
    {
        foreach (var edge in _edges.Where(edge => edge.BrainScope == scope)
            .OrderByDescending(static edge => edge.SourceEntity, StringComparer.Ordinal)
            .Skip(MaxEdges).Select(static edge => edge).ToArray())
        {
            _edges.Remove(edge);
        }
    }
}
