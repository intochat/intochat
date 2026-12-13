using System.Diagnostics;
using System.Globalization;
using System.Text.Json;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace IntoChat.OS.Modules.Sqlite;

internal interface ISqliteProvider
{
    Task<SqliteQueryResult> QueryAsync(string databasePath, string sql, int maxRows, SqliteParameter[] parameters, CancellationToken ct);
    Task<SqliteExecuteResult> ExecuteAsync(string databasePath, string sql, SqliteParameter[] parameters, CancellationToken ct);
    Task<SqliteSchema> ReadSchemaAsync(string databasePath, string? table, CancellationToken ct);
    Task<SqliteConnectionInfo> PingAsync(string databasePath, bool allowWrite, CancellationToken ct);
}

internal sealed class SqliteProvider(ILogger<SqliteProvider>? logger = null) : ISqliteProvider
{
    private readonly ILogger _logger = (ILogger?)logger ?? NullLogger<SqliteProvider>.Instance;
    public async Task<SqliteQueryResult> QueryAsync(
        string databasePath,
        string sql,
        int maxRows,
        SqliteParameter[] parameters,
        CancellationToken ct)
    {
        var sw = Stopwatch.StartNew();
        await using var conn = await OpenReadOnlyAsync(databasePath, ct);
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = sql;
        BindParameters(cmd, parameters);

        try
        {
            await using var reader = await cmd.ExecuteReaderAsync(ct);
            var fieldCount = reader.FieldCount;
            var columns = new List<SqliteColumn>(fieldCount);
            for (var i = 0; i < fieldCount; i++)
            {
                columns.Add(new SqliteColumn(reader.GetName(i), reader.GetDataTypeName(i)));
            }

            var rows = new List<IReadOnlyList<string>>();
            var truncated = false;
            while (await reader.ReadAsync(ct))
            {
                if (rows.Count >= maxRows)
                {
                    truncated = true;
                    break;
                }

                var row = new string[fieldCount];
                for (var i = 0; i < fieldCount; i++)
                {
                    row[i] = FormatCellAsJson(reader, i);
                }

                rows.Add(row);
            }

            sw.Stop();
            return new SqliteQueryResult(columns, rows, rows.Count, truncated, Math.Round(sw.Elapsed.TotalMilliseconds, 2));
        }
        catch (SqliteException ex)
        {
            throw new SqliteQueryException($"SQLite query failed (code {ex.SqliteErrorCode}): {ex.Message}");
        }
    }

    public async Task<SqliteExecuteResult> ExecuteAsync(
        string databasePath,
        string sql,
        SqliteParameter[] parameters,
        CancellationToken ct)
    {
        var sw = Stopwatch.StartNew();
        var csb = new SqliteConnectionStringBuilder
        {
            DataSource = databasePath,
            Mode = SqliteOpenMode.ReadWriteCreate,
            Pooling = false
        };

        await using var conn = new SqliteConnection(csb.ToString());
        await conn.OpenAsync(ct);
        await ExecPragmaAsync(conn, "PRAGMA trusted_schema = OFF;", ct);

        await using var cmd = conn.CreateCommand();
        cmd.CommandText = sql;
        BindParameters(cmd, parameters);

        try
        {
            var affected = await cmd.ExecuteNonQueryAsync(ct);
            long? lastRowId = null;
            await using var idCmd = conn.CreateCommand();
            idCmd.CommandText = "SELECT last_insert_rowid();";
            var scalar = await idCmd.ExecuteScalarAsync(ct);
            if (scalar is long id && id > 0)
            {
                lastRowId = id;
            }

            sw.Stop();
            return new SqliteExecuteResult(affected, lastRowId, Math.Round(sw.Elapsed.TotalMilliseconds, 2));
        }
        catch (SqliteException ex)
        {
            throw new SqliteQueryException($"SQLite execute failed (code {ex.SqliteErrorCode}): {ex.Message}");
        }
    }

    public async Task<SqliteSchema> ReadSchemaAsync(string databasePath, string? table, CancellationToken ct)
    {
        await using var conn = await OpenReadOnlyAsync(databasePath, ct);
        var tables = new List<(string Name, string Kind)>();

        await using (var cmd = conn.CreateCommand())
        {
            cmd.CommandText = table is null
                ? "SELECT name, type FROM sqlite_schema WHERE type IN ('table', 'view') AND name NOT LIKE 'sqlite_%' ORDER BY name;"
                : "SELECT name, type FROM sqlite_schema WHERE type IN ('table', 'view') AND name = @table;";
            if (table is not null)
            {
                cmd.Parameters.AddWithValue("@table", table);
            }

            await using var reader = await cmd.ExecuteReaderAsync(ct);
            while (await reader.ReadAsync(ct))
            {
                tables.Add((reader.GetString(0), reader.GetString(1)));
            }
        }

        var result = new List<SqliteTableInfo>(tables.Count);
        foreach (var (name, kind) in tables)
        {
            var quotedName = QuoteIdentifier(name);
            var columns = new List<SqliteColumn>();
            await using (var colCmd = conn.CreateCommand())
            {
                colCmd.CommandText = $"PRAGMA table_info({quotedName});";
                await using var reader = await colCmd.ExecuteReaderAsync(ct);
                while (await reader.ReadAsync(ct))
                {
                    var colName = reader.GetString(1);
                    var colType = reader.IsDBNull(2) ? string.Empty : reader.GetString(2);
                    var notNull = reader.GetInt32(3) != 0;
                    var pk = reader.GetInt32(5) != 0;
                    columns.Add(new SqliteColumn(colName, colType, !notNull, pk));
                }
            }

            var foreignKeys = new List<SqliteForeignKey>();
            await using (var fkCmd = conn.CreateCommand())
            {
                fkCmd.CommandText = $"PRAGMA foreign_key_list({quotedName});";
                await using var reader = await fkCmd.ExecuteReaderAsync(ct);
                while (await reader.ReadAsync(ct))
                {
                    var toTable = reader.GetString(2);
                    var fromCol = reader.GetString(3);
                    var toCol = reader.IsDBNull(4) ? string.Empty : reader.GetString(4);
                    foreignKeys.Add(new SqliteForeignKey(fromCol, toTable, toCol));
                }
            }

            var indexes = new List<SqliteIndexInfo>();
            var indexNames = new List<(string Name, bool Unique)>();
            await using (var idxCmd = conn.CreateCommand())
            {
                idxCmd.CommandText = $"PRAGMA index_list({quotedName});";
                await using var reader = await idxCmd.ExecuteReaderAsync(ct);
                while (await reader.ReadAsync(ct))
                {
                    indexNames.Add((reader.GetString(1), reader.GetInt32(2) != 0));
                }
            }

            foreach (var (idxName, unique) in indexNames)
            {
                var idxCols = new List<string>();
                await using var infoCmd = conn.CreateCommand();
                infoCmd.CommandText = $"PRAGMA index_info({QuoteIdentifier(idxName)});";
                await using var reader = await infoCmd.ExecuteReaderAsync(ct);
                while (await reader.ReadAsync(ct))
                {
                    if (!reader.IsDBNull(2))
                    {
                        idxCols.Add(reader.GetString(2));
                    }
                }

                indexes.Add(new SqliteIndexInfo(idxName, unique, idxCols));
            }

            long? approxRows = null;
            if (string.Equals(kind, "table", StringComparison.OrdinalIgnoreCase))
            {
                try
                {
                    await using var cntCmd = conn.CreateCommand();
                    cntCmd.CommandText = $"SELECT COUNT(*) FROM {quotedName};";
                    var countObj = await cntCmd.ExecuteScalarAsync(ct);
                    if (countObj is long count)
                    {
                        approxRows = count;
                    }
                }
                catch (SqliteException ex)
                {
                    _logger.LogWarning(ex, "Ignoring row count failure on SQLite table '{Table}': {Message}", name, ex.Message);
                }
            }

            result.Add(new SqliteTableInfo(name, kind, approxRows, columns, foreignKeys, indexes));
        }

        return new SqliteSchema(Path.GetFileName(databasePath), result);
    }

    public async Task<SqliteConnectionInfo> PingAsync(string databasePath, bool allowWrite, CancellationToken ct)
    {
        var dbName = Path.GetFileName(databasePath);
        try
        {
            await using var conn = await OpenReadOnlyAsync(databasePath, ct);
            await using var verCmd = conn.CreateCommand();
            verCmd.CommandText = "SELECT sqlite_version();";
            var version = (await verCmd.ExecuteScalarAsync(ct))?.ToString();

            await using var walCmd = conn.CreateCommand();
            walCmd.CommandText = "PRAGMA journal_mode;";
            var journalMode = (await walCmd.ExecuteScalarAsync(ct))?.ToString();
            var walMode = string.Equals(journalMode, "wal", StringComparison.OrdinalIgnoreCase);

            long? fileSize = File.Exists(databasePath) ? new FileInfo(databasePath).Length : null;
            return new SqliteConnectionInfo(true, dbName, version, !allowWrite, fileSize, walMode);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger.LogWarning(ex, "SQLite ping failed for '{Database}': {Message}", dbName, ex.Message);
            return new SqliteConnectionInfo(false, dbName, null, !allowWrite, null, false);
        }
    }

    private static async Task<SqliteConnection> OpenReadOnlyAsync(string databasePath, CancellationToken ct)
    {
        var csb = new SqliteConnectionStringBuilder
        {
            DataSource = databasePath,
            Mode = SqliteOpenMode.ReadOnly,
            Pooling = false
        };

        var conn = new SqliteConnection(csb.ToString());
        try
        {
            await conn.OpenAsync(ct);
            await ExecPragmaAsync(conn, "PRAGMA query_only = ON;", ct);
            await ExecPragmaAsync(conn, "PRAGMA trusted_schema = OFF;", ct);
            return conn;
        }
        catch
        {
            await conn.DisposeAsync();
            throw;
        }
    }

    private static async Task ExecPragmaAsync(SqliteConnection conn, string pragma, CancellationToken ct)
    {
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = pragma;
        await cmd.ExecuteNonQueryAsync(ct);
    }

    private static void BindParameters(SqliteCommand cmd, SqliteParameter[] parameters)
    {
        foreach (var p in parameters)
        {
            var name = p.Name.StartsWith('@') || p.Name.StartsWith('$') || p.Name.StartsWith(':')
                ? p.Name
                : "@" + p.Name;
            cmd.Parameters.AddWithValue(name, (object?)p.Value ?? DBNull.Value);
        }
    }

    private static string QuoteIdentifier(string identifier)
        => "\"" + identifier.Replace("\"", "\"\"", StringComparison.Ordinal) + "\"";

    private static string FormatCellAsJson(SqliteDataReader reader, int ordinal)
    {
        if (reader.IsDBNull(ordinal))
        {
            return "null";
        }

        var value = reader.GetValue(ordinal);
        return value switch
        {
            long l => l.ToString(CultureInfo.InvariantCulture),
            int i => i.ToString(CultureInfo.InvariantCulture),
            double d when double.IsFinite(d) => d.ToString("R", CultureInfo.InvariantCulture),
            byte[] bytes => JsonSerializer.Serialize(Convert.ToBase64String(bytes), InfrastructureJsonContext.Default.String),
            string s => JsonSerializer.Serialize(s, InfrastructureJsonContext.Default.String),
            _ => JsonSerializer.Serialize(value.ToString(), InfrastructureJsonContext.Default.String)
        };
    }
}
