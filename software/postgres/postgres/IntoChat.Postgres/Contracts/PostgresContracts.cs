using IntoChat.Contracts;
using IntoChat.Errors;

namespace IntoChat.Modules.Postgres;

[NeuronAlias("postgres"), DefaultNeuronType("postgres")]
public interface IPostgresServer
{
    [global::Orleans.Concurrency.ReadOnly]
    Task<PostgresQueryResult> Query(PostgresQuery query);

    [global::Orleans.Concurrency.ReadOnly]
    Task<PostgresSchema> ReadSchema(ReadPostgresSchema query);

    [global::Orleans.Concurrency.ReadOnly]
    Task<PostgresConnection> ReadConnection();
}

public sealed record PostgresColumn(
    string Name,
    string PostgreSqlType,
    string TableType);

public sealed record PostgresConnection(
    bool Connected,
    string Database,
    string? ServerVersion,
    string Provider);

public sealed record PostgresParameter(string Name, string? Value);

public sealed record PostgresQuery(
    string Sql,
    int MaxRows = PostgresQuery.DefaultMaxRows,
    PostgresParameter[]? Parameters = null)
{
    public const int DefaultMaxRows = 200;
    public const int MaxRowsLimit = 1000;
    public const int MaxParameters = 16;
}

public sealed class PostgresQueryException(string message) : InvalidOperationException(message);

public sealed class PostgresUnavailableException(string message) : ServiceUnavailableException(message);

public sealed record PostgresQueryResult(
    IReadOnlyList<PostgresColumn> Columns,
    IReadOnlyList<IReadOnlyList<string>> Rows,
    long RowCount,
    bool Truncated,
    double ElapsedMs);

public sealed record PostgresTableInfo(
    string Name,
    string Kind,
    long? TotalRows,
    IReadOnlyList<PostgresColumn> Columns);

public sealed record PostgresSchema(
    string Database,
    IReadOnlyList<PostgresTableInfo> Tables);

public sealed record ReadPostgresSchema(string? Table = null);
