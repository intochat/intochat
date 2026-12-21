using System.Collections.Concurrent;
using System.Text.Json;
using System.Text.Json.Serialization;
using IntoChat.OS.Host.Storage;
using IntoChat.OS.Host.Strategies;
using IntoChat.OS.Modules.Postgres.Tables;
using Microsoft.Data.Sqlite;

namespace IntoChat.OS.Modules.Infrastructure.Storage;

[JsonSourceGenerationOptions(JsonSerializerDefaults.Web)]
[JsonSerializable(typeof(TableDefinition))]
[JsonSerializable(typeof(string))]
internal sealed partial class SqliteTableJsonContext : JsonSerializerContext;

internal sealed partial class SqliteTableStore(SovereignHome home) : ITableStore, IDisposable
{
    private readonly SovereignHome _home = home ?? throw new ArgumentNullException(nameof(home));
    private readonly ConcurrentDictionary<string, SqliteConnection> _inMemoryHolders = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, bool> _initializedDbs = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, SemaphoreSlim> _writeGates = new(StringComparer.Ordinal);
    private bool _disposed;

    public async Task DefineAsync(TablePlacement placement, string table, TableDefinition definition, CancellationToken ct)
    {
        TablePolicy.Identifier(table);
        definition = TablePolicy.Validate(definition);
        var connStr = PrepareDatabase(placement);
        _ = await WithImmediateTxAsync(connStr, async conn =>
        {
            var columnsSql = string.Join(",", definition.Columns.Select(static c => $"{Quote(c.Name)} {SqliteType(c.Type)}"));
            var pkSql = string.Join(",", definition.PrimaryKey.Select(Quote));
            _ = await SqliteConnectionHelper.ExecuteNonQueryAsync(
                conn, tx: null, $"CREATE TABLE IF NOT EXISTS {Quote(table)} ({columnsSql}, PRIMARY KEY ({pkSql}));", ct).ConfigureAwait(false);
            await VerifyAndRecordSchemaAsync(conn, table, definition, ct).ConfigureAwait(false);
            return true;
        }, ct).ConfigureAwait(false);
    }

    public async Task DropAsync(TablePlacement placement, string table, CancellationToken ct)
    {
        TablePolicy.Identifier(table);
        var connStr = PrepareDatabase(placement);
        _ = await WithImmediateTxAsync(connStr, async conn =>
        {
            _ = await SqliteConnectionHelper.ExecuteNonQueryAsync(conn, tx: null, $"DROP TABLE IF EXISTS {Quote(table)};", ct).ConfigureAwait(false);
            _ = await SqliteConnectionHelper.ExecuteNonQueryAsync(
                conn, tx: null, "DELETE FROM table_store_schemas WHERE table_name = $name;", ct, ("$name", table)).ConfigureAwait(false);
            return true;
        }, ct).ConfigureAwait(false);
    }

    public Task<bool> UpsertAsync(
        TablePlacement placement, string table, TableDefinition definition, TableValue[] key, TableValue[] values, CancellationToken ct)
    {
        TablePolicy.Identifier(table);
        definition = TablePolicy.Validate(definition);
        var all = key.Concat(values).ToArray();
        var colNames = string.Join(",", all.Select(static v => Quote(v.Column)));
        var paramNames = string.Join(",", all.Select(static (_, i) => $"$p{i}"));
        var conflictCols = string.Join(",", definition.PrimaryKey.Select(Quote));
        var conflictClause = values.Length == 0
            ? "DO NOTHING"
            : $"DO UPDATE SET {string.Join(",", values.Select(static v => $"{Quote(v.Column)} = excluded.{Quote(v.Column)}"))}";
        var sql = $"INSERT INTO {Quote(table)} ({colNames}) VALUES ({paramNames}) ON CONFLICT ({conflictCols}) {conflictClause};";
        return WithImmediateTxAsync(PrepareDatabase(placement), async conn =>
            await SqliteConnectionHelper.ExecuteNonQueryAsync(conn, tx: null, sql, ct, ToParameters(definition, all)).ConfigureAwait(false) > 0, ct);
    }

    public Task<bool> DeleteAsync(
        TablePlacement placement, string table, TableDefinition definition, TableValue[] key, CancellationToken ct)
    {
        TablePolicy.Identifier(table);
        definition = TablePolicy.Validate(definition);
        return WithImmediateTxAsync(PrepareDatabase(placement), async conn =>
            await SqliteConnectionHelper.ExecuteNonQueryAsync(
                conn, tx: null, $"DELETE FROM {Quote(table)} WHERE {BuildPredicate(key)};", ct, ToParameters(definition, key)).ConfigureAwait(false) > 0, ct);
    }

    public async Task<TableValue[]?> ReadAsync(
        TablePlacement placement, string table, TableDefinition definition, TableValue[] key, CancellationToken ct)
    {
        TablePolicy.Identifier(table);
        definition = TablePolicy.Validate(definition);
        var selectCols = string.Join(",", definition.Columns.Select(static c => Quote(c.Name)));
        var sql = $"SELECT {selectCols} FROM {Quote(table)} WHERE {BuildPredicate(key)} LIMIT 1;";
        var rows = await QueryRowsAsync(PrepareDatabase(placement), sql, definition, ToParameters(definition, key), ct).ConfigureAwait(false);
        return rows.Length == 0 ? null : rows[0];
    }

    public Task<TableValue[][]> PageAsync(
        TablePlacement placement, string table, TableDefinition definition, int offset, int limit, CancellationToken ct)
    {
        TablePolicy.Identifier(table);
        definition = TablePolicy.Validate(definition);
        var selectCols = string.Join(",", definition.Columns.Select(static c => Quote(c.Name)));
        var orderBy = string.Join(",", definition.PrimaryKey.Select(Quote));
        var sql = $"SELECT {selectCols} FROM {Quote(table)} ORDER BY {orderBy} LIMIT $limit OFFSET $offset;";
        return QueryRowsAsync(PrepareDatabase(placement), sql, definition, [("$limit", limit), ("$offset", offset)], ct);
    }

    public void Dispose()
    {
        if (_disposed) { return; }
        _disposed = true;
        foreach (var (_, conn) in _inMemoryHolders) { conn.Dispose(); }
        _inMemoryHolders.Clear();
    }
}
