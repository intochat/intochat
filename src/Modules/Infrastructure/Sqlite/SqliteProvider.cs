using System.Diagnostics;
using IntoChat.OS.Modules.Infrastructure.Common;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Logging;

namespace IntoChat.OS.Modules.Sqlite;

internal sealed partial class SqliteProvider(ILogger<SqliteProvider> logger)
{
    public async Task<SqliteQueryResult> QueryAsync(string databasePath, string sql, int maxRows, SqliteParameter[] parameters, CancellationToken ct)
    {
        var sw = Stopwatch.StartNew();
        await using var conn = await OpenReadOnlyAsync(databasePath, ct).ConfigureAwait(false);
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = sql;
        BindParameters(cmd, parameters);
        try
        {
            await using var reader = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
            return await ReadQueryResultAsync(reader, maxRows, sw, ct).ConfigureAwait(false);
        }
        catch (SqliteException ex) { throw new SqliteQueryException($"SQLite query failed (code {ex.SqliteErrorCode}): {ex.Message}"); }
    }

    private static async Task<SqliteQueryResult> ReadQueryResultAsync(SqliteDataReader reader, int maxRows, Stopwatch sw, CancellationToken ct)
    {
        var columns = Enumerable.Range(0, reader.FieldCount)
            .Select(i => new SqliteColumn(reader.GetName(i), reader.GetDataTypeName(i)))
            .ToList();
        var rows = new List<IReadOnlyList<string>>();
        var truncated = false;
        while (await reader.ReadAsync(ct).ConfigureAwait(false))
        {
            if (rows.Count >= maxRows) { truncated = true; break; }
            var row = new string[columns.Count];
            for (var i = 0; i < columns.Count; i++)
            {
                row[i] = reader.IsDBNull(i) ? "null" : SqlCellFormatter.FormatScalarJson(reader.GetValue(i));
            }
            rows.Add(row);
        }
        sw.Stop();
        return new SqliteQueryResult(columns, rows, rows.Count, truncated, Math.Round(sw.Elapsed.TotalMilliseconds, 2));
    }

    public async Task<SqliteExecuteResult> ExecuteAsync(string databasePath, string sql, SqliteParameter[] parameters, CancellationToken ct)
    {
        var sw = Stopwatch.StartNew();
        var csb = new SqliteConnectionStringBuilder { DataSource = databasePath, Mode = SqliteOpenMode.ReadWriteCreate, Pooling = false };
        await using var conn = new SqliteConnection(csb.ToString());
        await conn.OpenAsync(ct).ConfigureAwait(false);
        await ExecPragmaAsync(conn, "PRAGMA trusted_schema = OFF;", ct).ConfigureAwait(false);
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = sql;
        BindParameters(cmd, parameters);
        try
        {
            var affected = await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
            await using var idCmd = conn.CreateCommand();
            idCmd.CommandText = "SELECT last_insert_rowid();";
            var scalar = await idCmd.ExecuteScalarAsync(ct).ConfigureAwait(false);
            long? lastRowId = scalar is long id && id > 0 ? id : null;
            sw.Stop();
            return new SqliteExecuteResult(affected, lastRowId, Math.Round(sw.Elapsed.TotalMilliseconds, 2));
        }
        catch (SqliteException ex) { throw new SqliteQueryException($"SQLite execute failed (code {ex.SqliteErrorCode}): {ex.Message}"); }
    }

    public async Task<SqliteSchema> ReadSchemaAsync(string databasePath, string? table, CancellationToken ct)
    {
        await using var conn = await OpenReadOnlyAsync(databasePath, ct).ConfigureAwait(false);
        var tables = await ReadTableListAsync(conn, table, ct).ConfigureAwait(false);
        var result = new List<SqliteTableInfo>(tables.Count);
        foreach (var (name, kind) in tables)
        {
            var quotedName = QuoteIdentifier(name);
            var columns = await ReadColumnsAsync(conn, quotedName, ct).ConfigureAwait(false);
            var fks = await ReadForeignKeysAsync(conn, quotedName, ct).ConfigureAwait(false);
            var indexes = await ReadIndexesAsync(conn, quotedName, ct).ConfigureAwait(false);
            var approxRows = string.Equals(kind, "table", StringComparison.OrdinalIgnoreCase)
                ? await TryCountRowsAsync(conn, name, quotedName, ct).ConfigureAwait(false) : null;
            result.Add(new SqliteTableInfo(name, kind, approxRows, columns, fks, indexes));
        }
        return new SqliteSchema(Path.GetFileName(databasePath), result);
    }

    private static async Task<List<(string Name, string Kind)>> ReadTableListAsync(SqliteConnection conn, string? table, CancellationToken ct)
    {
        var tables = new List<(string, string)>();
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = table is null
            ? "SELECT name, type FROM sqlite_schema WHERE type IN ('table', 'view') AND name NOT LIKE 'sqlite_%' ORDER BY name;"
            : "SELECT name, type FROM sqlite_schema WHERE type IN ('table', 'view') AND name = @table;";
        if (table is not null) { cmd.Parameters.AddWithValue("@table", table); }
        await using var reader = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
        while (await reader.ReadAsync(ct).ConfigureAwait(false)) { tables.Add((reader.GetString(0), reader.GetString(1))); }
        return tables;
    }

    private static async Task<List<SqliteColumn>> ReadColumnsAsync(SqliteConnection conn, string quotedName, CancellationToken ct)
    {
        var columns = new List<SqliteColumn>();
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = $"PRAGMA table_info({quotedName});";
        await using var reader = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
        while (await reader.ReadAsync(ct).ConfigureAwait(false))
        {
            columns.Add(new SqliteColumn(reader.GetString(1), reader.IsDBNull(2) ? string.Empty : reader.GetString(2), reader.GetInt32(3) == 0, reader.GetInt32(5) != 0));
        }
        return columns;
    }

    private static async Task<List<SqliteForeignKey>> ReadForeignKeysAsync(SqliteConnection conn, string quotedName, CancellationToken ct)
    {
        var fks = new List<SqliteForeignKey>();
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = $"PRAGMA foreign_key_list({quotedName});";
        await using var reader = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
        while (await reader.ReadAsync(ct).ConfigureAwait(false))
        {
            fks.Add(new SqliteForeignKey(reader.GetString(3), reader.GetString(2), reader.IsDBNull(4) ? string.Empty : reader.GetString(4)));
        }
        return fks;
    }

    private static async Task<List<SqliteIndexInfo>> ReadIndexesAsync(SqliteConnection conn, string quotedName, CancellationToken ct)
    {
        var names = new List<(string Name, bool Unique)>();
        await using (var cmd = conn.CreateCommand())
        {
            cmd.CommandText = $"PRAGMA index_list({quotedName});";
            await using var reader = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
            while (await reader.ReadAsync(ct).ConfigureAwait(false)) { names.Add((reader.GetString(1), reader.GetInt32(2) != 0)); }
        }
        var indexes = new List<SqliteIndexInfo>(names.Count);
        foreach (var (idxName, unique) in names)
        {
            var cols = new List<string>();
            await using var infoCmd = conn.CreateCommand();
            infoCmd.CommandText = $"PRAGMA index_info({QuoteIdentifier(idxName)});";
            await using var reader = await infoCmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
            while (await reader.ReadAsync(ct).ConfigureAwait(false)) { if (!reader.IsDBNull(2)) { cols.Add(reader.GetString(2)); } }
            indexes.Add(new SqliteIndexInfo(idxName, unique, cols));
        }
        return indexes;
    }

    private async Task<long?> TryCountRowsAsync(SqliteConnection conn, string tableName, string quotedName, CancellationToken ct)
    {
        try
        {
            await using var cntCmd = conn.CreateCommand();
            cntCmd.CommandText = $"SELECT COUNT(*) FROM {quotedName};";
            return await cntCmd.ExecuteScalarAsync(ct).ConfigureAwait(false) is long count ? count : null;
        }
        catch (SqliteException ex) { WarnRowCountFailed(logger, tableName, ex.Message, ex); return null; }
    }

    public async Task<SqliteConnectionInfo> PingAsync(string databasePath, bool allowWrite, CancellationToken ct)
    {
        var dbName = Path.GetFileName(databasePath);
        try
        {
            await using var conn = await OpenReadOnlyAsync(databasePath, ct).ConfigureAwait(false);
            await using var verCmd = conn.CreateCommand();
            verCmd.CommandText = "SELECT sqlite_version();";
            var version = (await verCmd.ExecuteScalarAsync(ct).ConfigureAwait(false))?.ToString();
            await using var walCmd = conn.CreateCommand();
            walCmd.CommandText = "PRAGMA journal_mode;";
            var walMode = string.Equals((await walCmd.ExecuteScalarAsync(ct).ConfigureAwait(false))?.ToString(), "wal", StringComparison.OrdinalIgnoreCase);
            long? fileSize = File.Exists(databasePath) ? new FileInfo(databasePath).Length : null;
            return new SqliteConnectionInfo(true, dbName, version, !allowWrite, fileSize, walMode);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            WarnPingFailed(logger, dbName, ex.Message, ex);
            return new SqliteConnectionInfo(false, dbName, null, !allowWrite, null, false);
        }
    }

    private static async Task<SqliteConnection> OpenReadOnlyAsync(string databasePath, CancellationToken ct)
    {
        var csb = new SqliteConnectionStringBuilder { DataSource = databasePath, Mode = SqliteOpenMode.ReadOnly, Pooling = false };
        var conn = new SqliteConnection(csb.ToString());
        try
        {
            await conn.OpenAsync(ct).ConfigureAwait(false);
            await ExecPragmaAsync(conn, "PRAGMA query_only = ON;", ct).ConfigureAwait(false);
            await ExecPragmaAsync(conn, "PRAGMA trusted_schema = OFF;", ct).ConfigureAwait(false);
            return conn;
        }
        catch { await conn.DisposeAsync().ConfigureAwait(false); throw; }
    }

    private static async Task ExecPragmaAsync(SqliteConnection conn, string pragma, CancellationToken ct)
    {
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = pragma;
        await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
    }

    private static void BindParameters(SqliteCommand cmd, SqliteParameter[] parameters)
    {
        foreach (var p in parameters)
        {
            var name = p.Name.StartsWith('@') || p.Name.StartsWith('$') || p.Name.StartsWith(':') ? p.Name : "@" + p.Name;
            cmd.Parameters.AddWithValue(name, (object?)p.Value ?? DBNull.Value);
        }
    }

    private static string QuoteIdentifier(string identifier) => "\"" + identifier.Replace("\"", "\"\"", StringComparison.Ordinal) + "\"";

    [LoggerMessage(Level = LogLevel.Warning, Message = "Ignoring row count failure on SQLite table '{Table}': {Message}")]
    private static partial void WarnRowCountFailed(ILogger logger, string table, string message, Exception exception);

    [LoggerMessage(Level = LogLevel.Warning, Message = "SQLite ping failed for '{Database}': {Message}")]
    private static partial void WarnPingFailed(ILogger logger, string database, string message, Exception exception);
}
