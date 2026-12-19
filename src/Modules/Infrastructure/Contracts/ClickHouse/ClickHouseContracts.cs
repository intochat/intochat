namespace IntoChat.OS.Modules.ClickHouse.Query;

public static class ClickHouseNames
{
    public const string NeuronType = "clickhouse";
    public const string DefaultKey = "default";
}

[DigitalBrain.Contracts.NeuronAlias("clickhouse"), DigitalBrain.Contracts.DefaultNeuronType(ClickHouseNames.NeuronType)]
public interface IClickHouse
{
    [DigitalBrain.Contracts.ReadOnlyCall]
    Task<ClickHouseQueryResult> Query(ClickHouseQuery query, CancellationToken cancellationToken = default);

    [DigitalBrain.Contracts.ReadOnlyCall]
    Task<ClickHouseSchema> ReadSchema(ReadClickHouseSchema query, CancellationToken cancellationToken = default);

    [DigitalBrain.Contracts.ReadOnlyCall]
    Task<ClickHouseConnection> ReadConnection(CancellationToken cancellationToken = default);
}

public sealed record ClickHouseColumn(
    string Name,
    string ClickHouseType,
    string TableType,
    IReadOnlyList<string>? SampleValues = null);

public sealed record ClickHouseConnection(
    bool Connected,
    string Database,
    string? ServerVersion,
    string Provider);

public sealed record ClickHouseQuery(
    string Sql,
    int MaxRows = ClickHouseQuery.DefaultMaxRows)
{
    public const int DefaultMaxRows = 200;
    public const int MaxRowsLimit = 1000;
}

public sealed class ClickHouseQueryException(string message) : InvalidOperationException(message);

public sealed class ClickHouseUnavailableException(string message) : InvalidOperationException(message);

public sealed record ClickHouseQueryResult(
    IReadOnlyList<ClickHouseColumn> Columns,
    IReadOnlyList<IReadOnlyList<string>> Rows,
    long RowCount,
    bool Truncated,
    double ElapsedMs);

public sealed record ClickHouseTableInfo(
    string Name,
    string Engine,
    long? TotalRows,
    IReadOnlyList<ClickHouseColumn> Columns);

public sealed record ClickHouseSchema(
    string Database,
    IReadOnlyList<ClickHouseTableInfo> Tables);

public sealed record ReadClickHouseSchema(string? Table = null);
