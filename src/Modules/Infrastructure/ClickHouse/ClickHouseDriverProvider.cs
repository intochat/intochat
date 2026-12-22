using System.Diagnostics;
using System.Text.Json;
using ClickHouse.Driver;
using ClickHouse.Driver.ADO;
using ClickHouse.Driver.ADO.Parameters;
using IntoChat.OS.Modules.ClickHouse.Query;
using Microsoft.Extensions.Logging;
using QueryConnection = IntoChat.OS.Modules.ClickHouse.Query.ClickHouseConnection;

namespace IntoChat.OS.Modules.ClickHouse;

internal sealed partial class ClickHouseDriverProvider(ClickHouseClient client, string database, ILogger<ClickHouseDriverProvider> logger) : IDisposable
{
    private const int MaxSamplingColumns = 24;
    private const int MaxSamplingValues = 12;
    private static readonly TimeSpan QueryTimeout = TimeSpan.FromSeconds(15);
    private static readonly TimeSpan PingTimeout = TimeSpan.FromSeconds(3);
    private const long MaxRowsToRead = 50_000_000;
    private const long MaxMemoryBytes = 2_000_000_000;

    [LoggerMessage(Level = LogLevel.Warning, Message = "ClickHouse ping failed.")]
    private static partial void WarnPingFailed(ILogger logger, Exception exception);

    public string ProviderName => ClickHouseHosting.DriverProviderName;

    public async Task<ClickHouseQueryResult> QueryAsync(string sql, int maxRows, CancellationToken cancellationToken)
    {
        ClickHouseQueryGuard.Validate(sql);
        var started = Stopwatch.GetTimestamp();
        var parameters = new ClickHouseParameterCollection { Parameter("limit", (ulong)maxRows + 1) };
        var (columns, rows) = await ReadAsync($"SELECT * FROM ({sql}) AS q LIMIT {{limit:UInt64}}", parameters, maxRows + 1, cancellationToken).ConfigureAwait(false);
        var truncated = rows.Count > maxRows;
        var page = truncated ? rows.Take(maxRows).ToArray() : rows.ToArray();
        IReadOnlyList<IReadOnlyList<string>> cells = page.Select(static row => (IReadOnlyList<string>)row.Select(static cell => cell.GetRawText()).ToArray()).ToArray();
        return new(columns, cells, page.Length, truncated, Stopwatch.GetElapsedTime(started).TotalMilliseconds);
    }

    public async Task<IReadOnlyList<ClickHouseColumn>> DescribeAsync(string sql, CancellationToken cancellationToken)
    {
        ClickHouseQueryGuard.Validate(sql);
        var (columns, _) = await ReadAsync($"SELECT * FROM ({sql}) AS q LIMIT 0", null, 1, cancellationToken).ConfigureAwait(false);
        return columns;
    }

    public async Task<ClickHouseSchema> ReadSchemaAsync(string? table, CancellationToken cancellationToken)
    {
        var tableNameFilter = table is null ? string.Empty : " AND name = {t:String}";
        var tableColumnFilter = table is null ? string.Empty : " AND table = {t:String}";
        var (_, tableRows) = await ReadAsync(
            "SELECT name, engine, total_rows FROM system.tables WHERE database = {db:String}" + tableNameFilter + " ORDER BY name",
            SchemaParameters(table), 10_000, cancellationToken).ConfigureAwait(false);
        var (_, columnRows) = await ReadAsync(
            "SELECT table, name, type FROM system.columns WHERE database = {db:String}" + tableColumnFilter + " ORDER BY table, position",
            SchemaParameters(table), 100_000, cancellationToken).ConfigureAwait(false);
        var columnsByTable = await CollectColumnsWithSamplesAsync(columnRows, cancellationToken).ConfigureAwait(false);
        var tables = BuildTableInfos(tableRows, columnsByTable);
        return new(database, tables);
    }

    private async Task<Dictionary<string, List<(ClickHouseColumn Column, Task<IReadOnlyList<string>?>? Samples)>>> CollectColumnsWithSamplesAsync(
        List<JsonElement[]> columnRows,
        CancellationToken cancellationToken)
    {
        var sampled = 0;
        var columnsByTable = new Dictionary<string, List<(ClickHouseColumn Column, Task<IReadOnlyList<string>?>? Samples)>>(StringComparer.Ordinal);
        foreach (var row in columnRows)
        {
            var tableName = row[0].GetString()!;
            var name = row[1].GetString()!;
            var type = row[2].GetString()!;
            Task<IReadOnlyList<string>?>? samples = null;
            if (ClickHouseTypeMap.IsCategorical(type) && sampled < MaxSamplingColumns)
            {
                sampled++;
                samples = SampleValuesAsync(tableName, name, cancellationToken);
            }
            if (!columnsByTable.TryGetValue(tableName, out var columns)) { columnsByTable[tableName] = columns = []; }
            columns.Add((new(name, type, ClickHouseTypeMap.ToTableType(type)), samples));
        }
        await Task.WhenAll(columnsByTable.Values.SelectMany(static c => c).Select(static e => e.Samples).OfType<Task>()).ConfigureAwait(false);
        return columnsByTable;
    }

    private static ClickHouseTableInfo[] BuildTableInfos(
        List<JsonElement[]> tableRows,
        Dictionary<string, List<(ClickHouseColumn Column, Task<IReadOnlyList<string>?>? Samples)>> columnsByTable)
        => tableRows.Select(row =>
        {
            var name = row[0].GetString()!;
            var columns = columnsByTable.GetValueOrDefault(name) ?? [];
            return new ClickHouseTableInfo(
                name,
                row[1].GetString()!,
                row[2].ValueKind == JsonValueKind.Number ? row[2].GetInt64() : null,
                columns.Select(static entry => entry.Samples is { } samples ? entry.Column with { SampleValues = samples.Result } : entry.Column).ToArray());
        }).ToArray();

    public async Task<QueryConnection> PingAsync(CancellationToken cancellationToken)
    {
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        deadline.CancelAfter(PingTimeout);
        try
        {
            var (_, rows) = await ReadAsync("SELECT version()", null, 1, deadline.Token).ConfigureAwait(false);
            return new(true, database, rows.Count == 1 ? rows[0][0].GetString() : null, ProviderName);
        }
        catch (Exception error) when (error is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
        {
            WarnPingFailed(logger, error);
            return new(false, database, null, ProviderName);
        }
    }

    private async Task<IReadOnlyList<string>?> SampleValuesAsync(string table, string column, CancellationToken cancellationToken)
    {
        var parameters = new ClickHouseParameterCollection
        {
            Parameter("db", database),
            Parameter("t", table),
            Parameter("c", column),
            Parameter("n", (ulong)MaxSamplingValues),
        };
        try
        {
            var (_, rows) = await ReadAsync(
                "SELECT DISTINCT toString({c:Identifier}) AS v FROM {db:Identifier}.{t:Identifier} ORDER BY v LIMIT {n:UInt64}",
                parameters, MaxSamplingValues, cancellationToken).ConfigureAwait(false);
            return rows.Select(static row => row[0].GetString() ?? string.Empty).ToArray();
        }
        catch (ClickHouseQueryException) { return null; }
    }

    private ClickHouseParameterCollection SchemaParameters(string? table)
    {
        var parameters = new ClickHouseParameterCollection { Parameter("db", database) };
        if (table is not null) { parameters.Add(Parameter("t", table)); }
        return parameters;
    }

    private async Task<(ClickHouseColumn[] Columns, List<JsonElement[]> Rows)> ReadAsync(
        string sql, ClickHouseParameterCollection? parameters, int maxResultRows, CancellationToken cancellationToken)
    {
        try
        {
            using var reader = await client.ExecuteReaderAsync(sql, parameters, Options(maxResultRows), cancellationToken).ConfigureAwait(false);
            var columns = Enumerable.Range(0, reader.FieldCount)
                .Select(i => { var t = reader.GetDataTypeName(i); return new ClickHouseColumn(reader.GetName(i), t, ClickHouseTypeMap.ToTableType(t)); })
                .ToArray();
            var rows = new List<JsonElement[]>();
            while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                var cells = new JsonElement[columns.Length];
                for (var i = 0; i < cells.Length; i++)
                {
                    cells[i] = ClickHouseCells.ToCell(reader.IsDBNull(i) ? null : reader.GetValue(i), columns[i].TableType, columns[i].ClickHouseType);
                }
                rows.Add(cells);
            }
            return (columns, rows);
        }
        catch (ClickHouseServerException error) { throw new ClickHouseQueryException(error.Message); }
        catch (HttpRequestException error) { throw new ClickHouseUnavailableException($"ClickHouse is unreachable: {error.Message}"); }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            throw new ClickHouseQueryException($"The query did not finish within {QueryTimeout.TotalSeconds:0} seconds. Narrow it with WHERE or LIMIT.");
        }
    }

    private static ClickHouseDbParameter Parameter(string name, object value) => new() { ParameterName = name, Value = value };

    private static QueryOptions Options(int maxResultRows) => new()
    {
        QueryId = $"intochat-os-{Guid.NewGuid():N}",
        MaxExecutionTime = QueryTimeout,
        CustomSettings = new Dictionary<string, object>
        {
            ["readonly"] = 2,
            ["max_result_rows"] = maxResultRows,
            ["result_overflow_mode"] = "break",
            ["max_rows_to_read"] = MaxRowsToRead,
            ["max_memory_usage"] = MaxMemoryBytes,
        },
    };

    internal static string DatabaseOf(string connectionString)
    {
        var settings = new ClickHouseConnectionStringBuilder(connectionString);
        return string.IsNullOrWhiteSpace(settings.Database) ? "default" : settings.Database;
    }

    public void Dispose() => client.Dispose();
}
