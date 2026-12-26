using IntoChat.Sdk.Storage;
using Orleans.Concurrency;

namespace IntoChat.Sdk.Data;

[GenerateSerializer, Immutable, Alias("data.sql.column")]
public sealed record SqlColumnInfo(
    [property: Id(0)] string Name,
    [property: Id(1)] string DataType);

[GenerateSerializer, Immutable, Alias("data.sql.table-info")]
public sealed record SqlTableInfo(
    [property: Id(0)] string Name,
    [property: Id(1)] string Kind,
    [property: Id(2)] SqlColumnInfo[] Columns);

[GenerateSerializer, Immutable, Alias("data.sql.schema")]
public sealed record SqlSchemaDto(
    [property: Id(0)] string Database,
    [property: Id(1)] SqlTableInfo[] Tables);

[GenerateSerializer, Immutable, Alias("data.sql.query-result")]
public sealed record SqlQueryResult(
    [property: Id(0)] string[] Columns,
    [property: Id(1)] string[][] Rows,
    [property: Id(2)] long RowCount,
    [property: Id(3)] bool Truncated,
    [property: Id(4)] double ElapsedMs);

[NeuronAlias(TypeName), DefaultNeuronType(TypeName)]
public interface ISqlDatabase : INeuron
{
    public const string TypeName = "data.sql";

    [ReadOnly]
    Task<SqlQueryResult> QueryReadOnlyAsync(
        string sql,
        IReadOnlyDictionary<string, string?>? parameters = null,
        int maxRows = 200,
        CancellationToken ct = default);

    Task<long> ExecuteAsync(
        string sql,
        IReadOnlyDictionary<string, string?>? parameters = null,
        CancellationToken ct = default);

    [ReadOnly]
    Task<SqlSchemaDto> ReadSchemaAsync(
        string? table = null,
        CancellationToken ct = default);

    [ReadOnly]
    Task<SqlQueryResult> InspectSqliteFileAsync(
        StorageRef sqliteFile,
        string sql,
        int maxRows = 200,
        CancellationToken ct = default);
}
