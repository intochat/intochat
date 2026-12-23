using System.Collections.Concurrent;
using IntoChat.Modules.Postgres.Tables;

namespace IntoChat.Modules.Infrastructure.Storage;

internal sealed class InMemoryTableStore : ITableStore
{
    private readonly ConcurrentDictionary<(string Scope, string Table), TableBucket> _tables = new();

    public Task DefineAsync(TablePlacement placement, string table, TableDefinition definition, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        TablePolicy.Identifier(table);
        definition = TablePolicy.Validate(definition);
        var bucket = _tables.GetOrAdd((ScopeKey(placement), table), _ => new TableBucket(definition));
        if (!TablePolicy.Compatible(definition, bucket.Definition))
        {
            throw new IntoChat.Modules.Postgres.PostgresQueryException("Incompatible existing table schema; migrations are not supported.");
        }
        return Task.CompletedTask;
    }

    public Task DropAsync(TablePlacement placement, string table, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        TablePolicy.Identifier(table);
        _ = _tables.TryRemove((ScopeKey(placement), table), out _);
        return Task.CompletedTask;
    }

    public Task<bool> UpsertAsync(TablePlacement placement, string table, TableDefinition definition, TableValue[] key, TableValue[] values, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        TablePolicy.Identifier(table);
        definition = TablePolicy.Validate(definition);
        var bucket = _tables.GetOrAdd((ScopeKey(placement), table), _ => new TableBucket(definition));
        var rowKey = ComposeKey(key);
        var map = new Dictionary<string, TableValue>(StringComparer.Ordinal);
        foreach (var v in key) { map[v.Column] = v; }
        foreach (var v in values) { map[v.Column] = v; }
        var ordered = definition.Columns.Select(c => map.TryGetValue(c.Name, out var found) ? found : new TableValue(c.Name, "null")).ToArray();
        bucket.Rows[rowKey] = ordered;
        return Task.FromResult(true);
    }

    public Task<bool> DeleteAsync(TablePlacement placement, string table, TableDefinition definition, TableValue[] key, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        TablePolicy.Identifier(table);
        _ = TablePolicy.Validate(definition);
        if (!_tables.TryGetValue((ScopeKey(placement), table), out var bucket)) { return Task.FromResult(false); }
        return Task.FromResult(bucket.Rows.TryRemove(ComposeKey(key), out _));
    }

    public Task<TableValue[]?> ReadAsync(TablePlacement placement, string table, TableDefinition definition, TableValue[] key, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        TablePolicy.Identifier(table);
        _ = TablePolicy.Validate(definition);
        if (!_tables.TryGetValue((ScopeKey(placement), table), out var bucket)) { return Task.FromResult<TableValue[]?>(null); }
        return Task.FromResult(bucket.Rows.TryGetValue(ComposeKey(key), out var row) ? row : null);
    }

    public Task<TableValue[][]> PageAsync(TablePlacement placement, string table, TableDefinition definition, int offset, int limit, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        TablePolicy.Identifier(table);
        _ = TablePolicy.Validate(definition);
        if (!_tables.TryGetValue((ScopeKey(placement), table), out var bucket)) { return Task.FromResult(Array.Empty<TableValue[]>()); }
        var page = bucket.Rows.OrderBy(static kv => kv.Key, StringComparer.Ordinal).Skip(Math.Max(0, offset)).Take(Math.Max(0, limit)).Select(static kv => kv.Value).ToArray();
        return Task.FromResult(page);
    }

    private static string ScopeKey(TablePlacement placement) => placement.ToString();

    private static string ComposeKey(TableValue[] key) => string.Join("\u001F", key.Select(static k => $"{k.Column}={k.Json}"));

    private sealed class TableBucket(TableDefinition definition)
    {
        public TableDefinition Definition { get; } = definition;

        public ConcurrentDictionary<string, TableValue[]> Rows { get; } = new(StringComparer.Ordinal);
    }
}
