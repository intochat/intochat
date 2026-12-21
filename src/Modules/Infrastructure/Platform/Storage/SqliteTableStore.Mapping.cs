using System.Globalization;
using System.Text.Json;
using IntoChat.OS.Host.Storage;
using IntoChat.OS.Modules.Postgres;
using IntoChat.OS.Modules.Postgres.Tables;
using Microsoft.Data.Sqlite;

namespace IntoChat.OS.Modules.Infrastructure.Storage;

internal sealed partial class SqliteTableStore
{
    private async Task<TableValue[][]> QueryRowsAsync(
        string connStr, string sql, TableDefinition definition, (string Name, object? Value)[] parameters, CancellationToken ct)
    {
        await using var conn = new SqliteConnection(connStr);
        await conn.OpenAsync(ct).ConfigureAwait(false);
        await using var cmd = SqliteConnectionHelper.CreateCommand(conn, sql, tx: null, parameters);
        await using var reader = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
        var rows = new List<TableValue[]>();
        while (await reader.ReadAsync(ct).ConfigureAwait(false)) { rows.Add(ReadRowValues(reader, definition)); }
        return [.. rows];
    }

    private static TableValue[] ReadRowValues(SqliteDataReader reader, TableDefinition definition)
    {
        var values = new TableValue[definition.Columns.Length];
        for (var i = 0; i < definition.Columns.Length; i++)
        {
            var col = definition.Columns[i];
            values[i] = new TableValue(col.Name, ReadColumnJson(reader, i, col.Type));
        }

        return values;
    }

    private static string ReadColumnJson(SqliteDataReader reader, int ordinal, string columnType)
    {
        if (reader.IsDBNull(ordinal)) { return "null"; }
        return columnType switch
        {
            "boolean" => reader.GetInt64(ordinal) != 0 ? "true" : "false",
            "number" => reader.GetFieldType(ordinal) == typeof(long)
                ? reader.GetInt64(ordinal).ToString(CultureInfo.InvariantCulture)
                : reader.GetDouble(ordinal).ToString("G17", CultureInfo.InvariantCulture),
            "jsonb" => reader.GetString(ordinal),
            _ => JsonSerializer.Serialize(reader.GetString(ordinal), SqliteTableJsonContext.Default.String),
        };
    }

    private static async Task VerifyAndRecordSchemaAsync(SqliteConnection conn, string table, TableDefinition definition, CancellationToken ct)
    {
        var existingJson = await SqliteConnectionHelper.QuerySingleOrDefaultAsync(
            conn, tx: null, "SELECT schema_json FROM table_store_schemas WHERE table_name = $name;",
            static reader => reader.GetString(0), ct, ("$name", table)).ConfigureAwait(false);
        if (existingJson is not null)
        {
            var existing = JsonSerializer.Deserialize(existingJson, SqliteTableJsonContext.Default.TableDefinition);
            if (existing is null || !TablePolicy.Compatible(definition, existing))
            {
                throw new PostgresQueryException("Incompatible existing table schema; migrations are not supported.");
            }

            return;
        }

        var json = JsonSerializer.Serialize(definition, SqliteTableJsonContext.Default.TableDefinition);
        _ = await SqliteConnectionHelper.ExecuteNonQueryAsync(
            conn, tx: null, "INSERT INTO table_store_schemas (table_name, schema_json) VALUES ($name, $schema);",
            ct, ("$name", table), ("$schema", json)).ConfigureAwait(false);
    }

    private async Task<T> WithImmediateTxAsync<T>(string connStr, Func<SqliteConnection, ValueTask<T>> action, CancellationToken ct)
    {
        var gate = _writeGates.GetOrAdd(connStr, static _ => new SemaphoreSlim(1, 1));
        await gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            await using var conn = new SqliteConnection(connStr);
            await conn.OpenAsync(ct).ConfigureAwait(false);
            _ = await SqliteConnectionHelper.ExecuteNonQueryAsync(conn, tx: null, "BEGIN IMMEDIATE;", ct).ConfigureAwait(false);
            try
            {
                var result = await action(conn).ConfigureAwait(false);
                _ = await SqliteConnectionHelper.ExecuteNonQueryAsync(conn, tx: null, "COMMIT;", ct).ConfigureAwait(false);
                return result;
            }
            catch
            {
                _ = await SqliteConnectionHelper.ExecuteNonQueryAsync(conn, tx: null, "ROLLBACK;", CancellationToken.None).ConfigureAwait(false);
                throw;
            }
        }
        finally { _ = gate.Release(); }
    }

    private string PrepareDatabase(TablePlacement placement)
    {
        var connStr = ResolveConnectionString(placement);
        if (_initializedDbs.ContainsKey(connStr)) { return connStr; }
        var gate = _writeGates.GetOrAdd(connStr, static _ => new SemaphoreSlim(1, 1));
        gate.Wait();
        try { if (!_initializedDbs.ContainsKey(connStr)) { InitializeSchema(connStr); _initializedDbs[connStr] = true; } }
        finally { _ = gate.Release(); }
        return connStr;
    }

    private string ResolveConnectionString(TablePlacement placement)
        => placement.Kind == TablePlacementKind.BrainDatabase && !string.IsNullOrWhiteSpace(placement.Name)
            ? _home.BrainSqliteConnectionString(SanitizeIdentifier(placement.Name))
            : _home.SystemSqliteConnectionString;

    private void InitializeSchema(string connStr)
    {
        if (_home.IsInMemory) { _ = _inMemoryHolders.GetOrAdd(connStr, static cs => { var c = new SqliteConnection(cs); c.Open(); return c; }); }
        else if (Path.GetDirectoryName(new SqliteConnectionStringBuilder(connStr).DataSource) is { Length: > 0 } dir) { _ = Directory.CreateDirectory(dir); }

        using var conn = new SqliteConnection(connStr);
        conn.Open();
        ExecuteSql(conn, $"PRAGMA journal_mode = {(_home.IsInMemory ? "MEMORY" : "WAL")};");
        ExecuteSql(conn, "PRAGMA synchronous = NORMAL; PRAGMA busy_timeout = 5000;");
        ExecuteSql(conn, "CREATE TABLE IF NOT EXISTS table_store_schemas (table_name TEXT PRIMARY KEY, schema_json TEXT NOT NULL);");
    }

    private static void ExecuteSql(SqliteConnection conn, string sql)
    {
        using var cmd = conn.CreateCommand();
        cmd.CommandText = sql;
        _ = cmd.ExecuteNonQuery();
    }

    private static string Quote(string identifier) { TablePolicy.Identifier(identifier); return $"\"{identifier}\""; }

    private static string BuildPredicate(TableValue[] key)
        => string.Join(" AND ", key.Select(static (v, i) => $"{Quote(v.Column)} = $p{i}"));

    private static (string Name, object? Value)[] ToParameters(TableDefinition definition, TableValue[] values)
    {
        var result = new (string Name, object? Value)[values.Length];
        for (var i = 0; i < values.Length; i++)
        {
            var colType = definition.Columns.Single(c => c.Name == values[i].Column).Type;
            result[i] = ($"$p{i}", ExtractTypedValue(values[i].Json, colType));
        }

        return result;
    }

    private static object? ExtractTypedValue(string json, string columnType)
    {
        using var doc = JsonDocument.Parse(json);
        var el = doc.RootElement;
        if (el.ValueKind == JsonValueKind.Null) { return DBNull.Value; }
        return columnType switch
        {
            "boolean" => el.GetBoolean() ? 1L : 0L,
            "number" => el.TryGetInt64(out var l) ? l : el.GetDouble(),
            "jsonb" => el.GetRawText(),
            _ => el.GetString(),
        };
    }

    private static string SqliteType(string columnType) => columnType switch { "number" => "NUMERIC", "boolean" => "INTEGER", _ => "TEXT" };
    private static string SanitizeIdentifier(string raw) => new([.. raw.Select(static c => char.IsLetterOrDigit(c) || c is '-' or '_' ? c : '_')]);
}
