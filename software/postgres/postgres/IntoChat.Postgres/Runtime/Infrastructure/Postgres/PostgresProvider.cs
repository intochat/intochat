using System.Diagnostics;
using System.Globalization;
using System.Text.Json;
using IntoChat.Modules.Infrastructure.Common;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Npgsql;

namespace IntoChat.Modules.Postgres;

internal interface IPostgresProvider
{
    Task<PostgresQueryResult> QueryAsync(string sql, int maxRows, IReadOnlyList<PostgresParameter> parameters, CancellationToken cancellationToken);
    Task<PostgresSchema> ReadSchemaAsync(string? table, CancellationToken cancellationToken);
    Task<PostgresConnection> PingAsync(CancellationToken cancellationToken);
}

internal static class PostgresCells
{
    public static string ToCell(string? value, string tableType)
    {
        if (value is null) { return "null"; }
        if (tableType == PostgresTypeMap.Boolean && value is "t" or "f") { return value == "t" ? "true" : "false"; }
        if (tableType == PostgresTypeMap.Number
            && decimal.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out var number)
            && Math.Abs(number) <= SqlCellFormatter.MaxSafeJsonInteger
            && SignificantDigits(value) <= 15
            && (number != 0 || SignificantDigits(value) == 0)
            && double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out var original)
            && original == (double)number)
        {
            return JsonSerializer.SerializeToElement(number, InfrastructureJsonContext.Default.Decimal).GetRawText();
        }
        return JsonSerializer.SerializeToElement(value.Length > 4000 ? value[..4000] : value, InfrastructureJsonContext.Default.String).GetRawText();
    }

    private static int SignificantDigits(string value)
    {
        var exponent = value.IndexOfAny(['e', 'E']);
        var mantissa = exponent < 0 ? value : value[..exponent];
        return mantissa.Replace(".", string.Empty, StringComparison.Ordinal).TrimStart('-', '+', '0').TrimEnd('0').Length;
    }
}

internal sealed partial class PostgresProvider(
    [FromKeyedServices(IntoChat.Postgres.PostgresSoftware.DataSourceKey)] NpgsqlDataSource source,
    ILogger<PostgresProvider> logger) : IPostgresProvider
{
    private const string SchemaSql = """
        WITH requested AS (SELECT parse_ident($1::text) AS parts)
        SELECT format('%I.%I', c.table_schema, c.table_name), c.column_name, c.udt_name, t.table_type
        FROM information_schema.columns c
        JOIN information_schema.tables t ON t.table_schema = c.table_schema AND t.table_name = c.table_name
        CROSS JOIN requested r
        WHERE c.table_schema <> 'information_schema'
            AND left(c.table_schema, 3) <> 'pg_'
            AND has_schema_privilege(c.table_schema, 'USAGE')
            AND ($1::text IS NULL OR CASE cardinality(r.parts)
                WHEN 1 THEN c.table_name = r.parts[1]
                WHEN 2 THEN c.table_schema = r.parts[1] AND c.table_name = r.parts[2]
                WHEN 3 THEN current_database() = r.parts[1] AND c.table_schema = r.parts[2] AND c.table_name = r.parts[3]
                ELSE false END)
        ORDER BY c.table_schema, c.table_name, c.ordinal_position
        LIMIT 10001
        """;

    public async Task<PostgresQueryResult> QueryAsync(string sql, int maxRows, IReadOnlyList<PostgresParameter> parameters, CancellationToken cancellationToken)
    {
        sql = PostgresQueryGuard.Normalize(sql);
        ArgumentOutOfRangeException.ThrowIfLessThan(maxRows, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(maxRows, PostgresQuery.MaxRowsLimit);
        var started = Stopwatch.GetTimestamp();
        var bound = parameters.Select(static p => p.Value is null ? DBNull.Value : (object)p.Value).Append(maxRows + 1).ToArray();
        var (columns, rows, _) = await ReadAsync($"SELECT * FROM ({sql}) AS q LIMIT ${bound.Length}", bound, maxRows + 1, cancellationToken).ConfigureAwait(false);
        var truncated = rows.Count > maxRows;
        var page = rows.Take(maxRows).ToArray();
        return new(columns, page, page.Length, truncated, Stopwatch.GetElapsedTime(started).TotalMilliseconds);
    }

    public async Task<PostgresSchema> ReadSchemaAsync(string? table, CancellationToken cancellationToken)
    {
        var (_, rows, database) = await ReadAsync(SchemaSql, [table is null ? DBNull.Value : table], 10001, cancellationToken).ConfigureAwait(false);
        if (rows.Count > 10000) { throw new PostgresQueryException("Schema exceeds 10000 columns. Request a specific table."); }
        var metadata = rows.Select(static row => row.Select(static cell => JsonSerializer.Deserialize(cell, InfrastructureJsonContext.Default.String)!).ToArray());
        var tables = metadata.GroupBy(static row => row[0], StringComparer.Ordinal)
            .Select(static group => new PostgresTableInfo(group.Key, group.First()[3], null,
                group.Select(static row => new PostgresColumn(row[1], row[2], PostgresTypeMap.ToTableType(row[2]))).ToArray()))
            .ToArray();
        return new(database, tables);
    }

    public async Task<PostgresConnection> PingAsync(CancellationToken cancellationToken)
    {
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        deadline.CancelAfter(TimeSpan.FromSeconds(3));
        try
        {
            var (_, rows, database) = await ReadAsync("SELECT version()", [], 1, deadline.Token).ConfigureAwait(false);
            return new(true, database, JsonSerializer.Deserialize(rows[0][0], InfrastructureJsonContext.Default.String), IntoChat.Postgres.PostgresSoftware.ProviderName);
        }
        catch (Exception error) when (error is PostgresUnavailableException or PostgresQueryException ||
            (error is OperationCanceledException && !cancellationToken.IsCancellationRequested))
        {
            WarnPingFailed(logger, error);
            var database = new NpgsqlConnectionStringBuilder(source.ConnectionString).Database ?? string.Empty;
            return new(false, database, null, IntoChat.Postgres.PostgresSoftware.ProviderName);
        }
    }

    private async Task<(PostgresColumn[] Columns, List<string[]> Rows, string Database)> ReadAsync(
        string sql, IReadOnlyList<object> parameters, int maxRows, CancellationToken cancellationToken)
    {
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        deadline.CancelAfter(TimeSpan.FromSeconds(20));
        try
        {
            await using var connection = await source.OpenConnectionAsync(deadline.Token).ConfigureAwait(false);
            await using var transaction = await connection.BeginTransactionAsync(deadline.Token).ConfigureAwait(false);
            await ConfigureReadOnlyTransactionAsync(connection, transaction, deadline.Token).ConfigureAwait(false);
            await using var command = new NpgsqlCommand(sql, connection, transaction) { CommandTimeout = 15, AllResultTypesAreUnknown = true };
            foreach (var value in parameters) { command.Parameters.Add(new NpgsqlParameter { Value = value }); }
            await using var reader = await command.ExecuteReaderAsync(deadline.Token).ConfigureAwait(false);
            var columns = Enumerable.Range(0, reader.FieldCount)
                .Select(i => new PostgresColumn(reader.GetName(i), reader.GetDataTypeName(i), PostgresTypeMap.ToTableType(reader.GetDataTypeName(i))))
                .ToArray();
            var rows = await ReadRowsAsync(reader, columns, maxRows, deadline.Token).ConfigureAwait(false);
            return (columns, rows, connection.Database);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            throw new PostgresQueryException("The query timed out. Narrow it with WHERE or LIMIT.");
        }
        catch (Exception error) when (error is NpgsqlException && !cancellationToken.IsCancellationRequested)
        {
            throw PostgresExceptionClassifier.Classify(error);
        }
    }

    private static async Task ConfigureReadOnlyTransactionAsync(NpgsqlConnection connection, NpgsqlTransaction transaction, CancellationToken ct)
    {
        await using var setup = new NpgsqlCommand(
            "SET TRANSACTION READ ONLY; SET LOCAL statement_timeout = '15s'; SET LOCAL lock_timeout = '3s'; SET LOCAL standard_conforming_strings = on; SET LOCAL timezone = 'UTC'; SET LOCAL datestyle = 'ISO, YMD'",
            connection, transaction);
        await setup.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
    }

    private static async Task<List<string[]>> ReadRowsAsync(NpgsqlDataReader reader, PostgresColumn[] columns, int maxRows, CancellationToken ct)
    {
        var rows = new List<string[]>();
        while (rows.Count < maxRows && await reader.ReadAsync(ct).ConfigureAwait(false))
        {
            var cells = new string[columns.Length];
            for (var i = 0; i < cells.Length; i++)
            {
                cells[i] = PostgresCells.ToCell(reader.IsDBNull(i) ? null : reader.GetString(i), columns[i].TableType);
            }
            rows.Add(cells);
        }
        return rows;
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Postgres ping failed.")]
    private static partial void WarnPingFailed(ILogger logger, Exception exception);
}
