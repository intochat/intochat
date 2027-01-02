using System.Diagnostics;
using System.Globalization;
using IntoChat.Sdk.Data;
using IntoChat.Sdk.Storage;
using IntoChat.Telemetry;
using Microsoft.Data.Sqlite;
using Orleans.Runtime;

namespace Sqlite.Software.Sqlite.Internal;

[GenerateSerializer]
internal sealed class SqliteDatabaseState
{
    [Id(0)] public string DatabaseName { get; set; } = "sqlite";
}

[GrainType(TypeName)]
internal sealed class SqliteDatabase(
    [PersistentState("state", BrainStorage.Store)] IPersistentState<SqliteDatabaseState> state,
    [PersistentState("synapses", BrainStorage.Store)] IPersistentState<SynapseTable> synapses)
    : Neuron<SqliteDatabaseState>(state, synapses), ISqlDatabase
{
    public const string TypeName = "data.sql.sqlite";

    public async Task<SqlQueryResult> QueryReadOnlyAsync(
        string sql,
        IReadOnlyDictionary<string, string?>? parameters = null,
        int maxRows = 200,
        CancellationToken ct = default)
    {
        SqlReadOnlyGuard.EnsureReadOnly(sql);
        var start = Stopwatch.GetTimestamp();
        await using var conn = new SqliteConnection("Data Source=:memory:");
        await conn.OpenAsync(ct);
        await using var pragma = conn.CreateCommand();
        pragma.CommandText = "PRAGMA query_only=ON;";
        await pragma.ExecuteNonQueryAsync(ct);

        await using var cmd = conn.CreateCommand();
        cmd.CommandText = sql;
        if (parameters is not null)
        {
            foreach (var (key, val) in parameters)
            {
                cmd.Parameters.AddWithValue(key.StartsWith('@') ? key : "@" + key, (object?)val ?? DBNull.Value);
            }
        }

        await using var reader = await cmd.ExecuteReaderAsync(ct);
        var columns = Enumerable.Range(0, reader.FieldCount).Select(reader.GetName).ToArray();
        var rows = new List<string[]>();
        var limit = Math.Clamp(maxRows, 1, 1000);
        var truncated = false;
        while (await reader.ReadAsync(ct))
        {
            if (rows.Count >= limit)
            {
                truncated = true;
                break;
            }

            var row = new string[reader.FieldCount];
            for (var i = 0; i < reader.FieldCount; i++)
            {
                row[i] = reader.IsDBNull(i)
                    ? string.Empty
                    : Convert.ToString(reader.GetValue(i), CultureInfo.InvariantCulture) ?? string.Empty;
            }

            rows.Add(row);
        }

        var elapsedMs = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
        IntoChatTelemetry.DataQueryDurationMs.Record(elapsedMs, new KeyValuePair<string, object?>("engine", "sqlite"));
        return new SqlQueryResult(columns, [.. rows], rows.Count, truncated, elapsedMs);
    }

    public Task<long> ExecuteAsync(
        string sql,
        IReadOnlyDictionary<string, string?>? parameters = null,
        CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sql);
        _ = parameters;
        return Task.FromResult(0L);
    }

    public Task<SqlSchemaDto> ReadSchemaAsync(string? table = null, CancellationToken ct = default)
    {
        _ = table;
        return Task.FromResult(new SqlSchemaDto(State.DatabaseName, []));
    }

    public async Task<SqlQueryResult> InspectSqliteFileAsync(
        StorageRef sqliteFile,
        string sql,
        int maxRows = 200,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(sqliteFile);
        SqlReadOnlyGuard.EnsureReadOnly(sql);
        var start = Stopwatch.GetTimestamp();
        var path = sqliteFile.Uri.Value;
        if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
        {
            throw new FileNotFoundException($"SQLite file not found: {path}", path);
        }

        var cs = new SqliteConnectionStringBuilder { DataSource = path, Mode = SqliteOpenMode.ReadOnly }.ToString();
        await using var conn = new SqliteConnection(cs);
        await conn.OpenAsync(ct);
        await using var pragma = conn.CreateCommand();
        pragma.CommandText = "PRAGMA query_only=ON;";
        await pragma.ExecuteNonQueryAsync(ct);

        await using var cmd = conn.CreateCommand();
        cmd.CommandText = sql;
        await using var reader = await cmd.ExecuteReaderAsync(ct);
        var columns = Enumerable.Range(0, reader.FieldCount).Select(reader.GetName).ToArray();
        var rows = new List<string[]>();
        var limit = Math.Clamp(maxRows, 1, 1000);
        var truncated = false;
        while (await reader.ReadAsync(ct))
        {
            if (rows.Count >= limit)
            {
                truncated = true;
                break;
            }

            var row = new string[reader.FieldCount];
            for (var i = 0; i < reader.FieldCount; i++)
            {
                row[i] = reader.IsDBNull(i)
                    ? string.Empty
                    : Convert.ToString(reader.GetValue(i), CultureInfo.InvariantCulture) ?? string.Empty;
            }

            rows.Add(row);
        }

        var elapsedMs = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
        IntoChatTelemetry.DataQueryDurationMs.Record(elapsedMs, new KeyValuePair<string, object?>("engine", "sqlite"));
        return new SqlQueryResult(columns, [.. rows], rows.Count, truncated, elapsedMs);
    }
}
