using IntoChat.Access;
using IntoChat.Sdk.Identity;
using IntoChat.Sdk.Identity.Access;
using IntoChat.Sdk.Identity.Friends;
using Orleans.Concurrency;

namespace IntoChat.Sdk.Data;

[GenerateSerializer, Immutable, Alias("data.sql.table-def")]
public sealed record SqlTableDefinition(
    [property: Id(0)] SqlColumnInfo[] Columns,
    [property: Id(1)] string[] PrimaryKey);

[GenerateSerializer, Immutable, Alias("data.sql.cell")]
public sealed record SqlCell(
    [property: Id(0)] string Column,
    [property: Id(1)] string JsonValue);

[Signal("data.sql.table-defined")]
public sealed record SqlTableDefined(string Table, long Revision) : Signal;

[Signal("data.sql.row-upserted")]
public sealed record SqlRowUpserted(string Table, SqlCell[] Key) : Signal;

[Signal("data.sql.row-deleted")]
public sealed record SqlRowDeleted(string Table, SqlCell[] Key) : Signal;

[Shareable, NeuronAlias(TypeName), DefaultNeuronType(TypeName)]
public interface ISqlTable : INeuron
{
    public const string TypeName = "data.sql.table";

    Task<long> DefineAsync(SqlTableDefinition definition, CancellationToken ct = default);

    [Shared]
    Task<bool> UpsertAsync(SqlCell[] key, SqlCell[] values, CancellationToken ct = default);

    [Shared, ReadOnly]
    Task<SqlCell[]?> ReadAsync(SqlCell[] key, CancellationToken ct = default);

    [Shared, ReadOnly]
    Task<SqlCell[][]> PageAsync(int offset = 0, int limit = 200, CancellationToken ct = default);

    [Shared]
    Task<bool> DeleteAsync(SqlCell[] key, CancellationToken ct = default);
}
