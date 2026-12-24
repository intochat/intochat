using System.Collections.Concurrent;
using IntoChat.Memory;
using Npgsql;

namespace IntoChat.Data;

public sealed class PostgresMemoryStore(NpgsqlDataSource dataSource) : IMemoryStore
{
    public async Task<string> UpsertAsync(MemoryItem item, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(item);
        var id = string.IsNullOrWhiteSpace(item.Id) ? Guid.NewGuid().ToString("N") : item.Id;

        await using var cmd = dataSource.CreateCommand("""
            INSERT INTO brain_memories (id, brain_id, scope_id, kind, title, content, information_cid, importance, occurred_at, redacted)
            VALUES ($1, $2, $3, $4, $5, $6, $7, $8, $9, $10)
            ON CONFLICT (brain_id, id) DO UPDATE SET
                scope_id = EXCLUDED.scope_id,
                kind = EXCLUDED.kind,
                title = EXCLUDED.title,
                content = EXCLUDED.content,
                information_cid = EXCLUDED.information_cid,
                importance = EXCLUDED.importance,
                occurred_at = EXCLUDED.occurred_at,
                redacted = EXCLUDED.redacted
            """);
        cmd.Parameters.AddWithValue(id);
        cmd.Parameters.AddWithValue(item.BrainId);
        cmd.Parameters.AddWithValue(item.ScopeId);
        cmd.Parameters.AddWithValue((int)item.Kind);
        cmd.Parameters.AddWithValue(item.Title);
        cmd.Parameters.AddWithValue(item.Content);
        cmd.Parameters.AddWithValue((object?)item.InformationCid ?? DBNull.Value);
        cmd.Parameters.AddWithValue(item.Importance);
        cmd.Parameters.AddWithValue(item.OccurredAt);
        cmd.Parameters.AddWithValue(item.Redacted);
        _ = await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
        return id;
    }

    public async Task<bool> DeleteAsync(string brainId, string memoryId, CancellationToken ct = default)
    {
        await using var cmd = dataSource.CreateCommand(
            "DELETE FROM brain_memories WHERE brain_id = $1 AND id = $2");
        cmd.Parameters.AddWithValue(brainId);
        cmd.Parameters.AddWithValue(memoryId);
        return await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false) > 0;
    }

    public async Task<MemoryItem?> GetAsync(string brainId, string memoryId, string[] allowedScopes, CancellationToken ct = default)
    {
        if (allowedScopes is null || allowedScopes.Length == 0)
        {
            return null;
        }

        await using var cmd = dataSource.CreateCommand("""
            SELECT id, brain_id, scope_id, kind, title, content, information_cid, importance, occurred_at, redacted
            FROM brain_memories
            WHERE brain_id = $1 AND id = $2 AND scope_id = ANY($3)
            """);
        cmd.Parameters.AddWithValue(brainId);
        cmd.Parameters.AddWithValue(memoryId);
        cmd.Parameters.AddWithValue(allowedScopes);

        await using var reader = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
        return await reader.ReadAsync(ct).ConfigureAwait(false) ? ReadItem(reader) : null;
    }

    public async Task<MemorySearchResult[]> SearchAsync(MemorySearchQuery query, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(query);
        if (query.AllowedScopes is null || query.AllowedScopes.Length == 0 || query.Limit <= 0)
        {
            return [];
        }

        await using var cmd = dataSource.CreateCommand("""
            SELECT id, brain_id, scope_id, kind, title, content, information_cid, importance, occurred_at, redacted
            FROM brain_memories
            WHERE brain_id = $1
              AND scope_id = ANY($2)
              AND NOT redacted
              AND ($3 = '' OR title ILIKE '%' || $3 || '%' OR content ILIKE '%' || $3 || '%')
              AND ($4::timestamptz IS NULL OR occurred_at >= $4)
              AND ($5::timestamptz IS NULL OR occurred_at <= $5)
            ORDER BY importance DESC, occurred_at DESC
            LIMIT $6
            """);
        cmd.Parameters.AddWithValue(query.BrainId);
        cmd.Parameters.AddWithValue(query.AllowedScopes);
        cmd.Parameters.AddWithValue(query.Text ?? string.Empty);
        cmd.Parameters.AddWithValue((object?)query.FromUtc ?? DBNull.Value);
        cmd.Parameters.AddWithValue((object?)query.ToUtc ?? DBNull.Value);
        cmd.Parameters.AddWithValue(query.Limit);

        var results = new List<MemorySearchResult>();
        await using var reader = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
        while (await reader.ReadAsync(ct).ConfigureAwait(false))
        {
            var item = ReadItem(reader);
            results.Add(new MemorySearchResult(item, Score: 1.0));
        }

        return [.. results];
    }

    public async Task<MemoryItem[]> ListByKindAsync(string brainId, string[] allowedScopes, MemoryKind kind, int limit = 32, CancellationToken ct = default)
    {
        if (allowedScopes is null || allowedScopes.Length == 0 || limit <= 0)
        {
            return [];
        }

        await using var cmd = dataSource.CreateCommand("""
            SELECT id, brain_id, scope_id, kind, title, content, information_cid, importance, occurred_at, redacted
            FROM brain_memories
            WHERE brain_id = $1 AND scope_id = ANY($2) AND kind = $3 AND NOT redacted
            ORDER BY occurred_at DESC
            LIMIT $4
            """);
        cmd.Parameters.AddWithValue(brainId);
        cmd.Parameters.AddWithValue(allowedScopes);
        cmd.Parameters.AddWithValue((int)kind);
        cmd.Parameters.AddWithValue(limit);

        var items = new List<MemoryItem>();
        await using var reader = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
        while (await reader.ReadAsync(ct).ConfigureAwait(false))
        {
            items.Add(ReadItem(reader));
        }

        return [.. items];
    }

    private static MemoryItem ReadItem(NpgsqlDataReader reader) => new(
        Id: reader.GetString(0),
        BrainId: reader.GetString(1),
        ScopeId: reader.GetString(2),
        Kind: (MemoryKind)reader.GetInt32(3),
        Title: reader.GetString(4),
        Content: reader.GetString(5),
        InformationCid: reader.IsDBNull(6) ? null : reader.GetString(6),
        Importance: reader.GetInt32(7),
        OccurredAt: reader.GetFieldValue<DateTimeOffset>(8),
        Embedding: null,
        Redacted: reader.GetBoolean(9));
}

public sealed class InMemoryMemoryStore : IMemoryStore
{
    private readonly ConcurrentDictionary<(string BrainId, string MemoryId), MemoryItem> _items = new();

    public Task<string> UpsertAsync(MemoryItem item, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(item);
        ct.ThrowIfCancellationRequested();
        var id = string.IsNullOrWhiteSpace(item.Id) ? Guid.NewGuid().ToString("N") : item.Id;
        var stored = item with { Id = id };
        _items[(stored.BrainId, id)] = stored;
        return Task.FromResult(id);
    }

    public Task<bool> DeleteAsync(string brainId, string memoryId, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        return Task.FromResult(_items.TryRemove((brainId, memoryId), out _));
    }

    public Task<MemoryItem?> GetAsync(string brainId, string memoryId, string[] allowedScopes, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        if (allowedScopes is null || allowedScopes.Length == 0)
        {
            return Task.FromResult<MemoryItem?>(null);
        }

        if (_items.TryGetValue((brainId, memoryId), out var item)
            && allowedScopes.Contains(item.ScopeId, StringComparer.Ordinal))
        {
            return Task.FromResult<MemoryItem?>(item);
        }

        return Task.FromResult<MemoryItem?>(null);
    }

    public Task<MemorySearchResult[]> SearchAsync(MemorySearchQuery query, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(query);
        ct.ThrowIfCancellationRequested();
        if (query.AllowedScopes is null || query.AllowedScopes.Length == 0 || query.Limit <= 0)
        {
            return Task.FromResult<MemorySearchResult[]>([]);
        }

        var scopeSet = new HashSet<string>(query.AllowedScopes, StringComparer.Ordinal);
        var needle = query.Text ?? string.Empty;

        var results = _items.Values
            .Where(item => string.Equals(item.BrainId, query.BrainId, StringComparison.Ordinal)
                && !item.Redacted
                && scopeSet.Contains(item.ScopeId)
                && (query.FromUtc is null || item.OccurredAt >= query.FromUtc)
                && (query.ToUtc is null || item.OccurredAt <= query.ToUtc)
                && (string.IsNullOrWhiteSpace(needle)
                    || item.Title.Contains(needle, StringComparison.OrdinalIgnoreCase)
                    || item.Content.Contains(needle, StringComparison.OrdinalIgnoreCase)))
            .OrderByDescending(static item => item.Importance)
            .ThenByDescending(static item => item.OccurredAt)
            .Take(query.Limit)
            .Select(static item => new MemorySearchResult(item, Score: 1.0))
            .ToArray();

        return Task.FromResult(results);
    }

    public Task<MemoryItem[]> ListByKindAsync(string brainId, string[] allowedScopes, MemoryKind kind, int limit = 32, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        if (allowedScopes is null || allowedScopes.Length == 0 || limit <= 0)
        {
            return Task.FromResult<MemoryItem[]>([]);
        }

        var scopeSet = new HashSet<string>(allowedScopes, StringComparer.Ordinal);
        var results = _items.Values
            .Where(item => string.Equals(item.BrainId, brainId, StringComparison.Ordinal)
                && !item.Redacted
                && item.Kind == kind
                && scopeSet.Contains(item.ScopeId))
            .OrderByDescending(static item => item.OccurredAt)
            .Take(limit)
            .ToArray();

        return Task.FromResult(results);
    }
}
