using ClickHouse.Software.ClickHouse.Contracts;
using IntoChat.Sdk.Data;
using IntoChat.Sdk.Storage;
using Orleans.Runtime;

namespace ClickHouse.Software.ClickHouse.Internal;

[GenerateSerializer]
internal sealed class ClickHouseState
{
    [Id(0)] public long QueriesExecuted { get; set; }
}

[GrainType(IClickHouseDatabase.TypeName)]
internal sealed class ClickHouseDatabase(
    [PersistentState("clickhouse-db", "brain-state")] IPersistentState<ClickHouseState> state,
    ClickHouseHttpClient client)
    : Neuron<ClickHouseState>(state), IClickHouseDatabase
{
    public async Task<SqlQueryResult> QueryReadOnlyAsync(
        string sql,
        IReadOnlyDictionary<string, string?>? parameters = null,
        int maxRows = 200,
        CancellationToken ct = default)
    {
        SqlReadOnlyGuard.EnsureReadOnly(sql);
        var result = await client.QueryJsonCompactAsync(Id.Key, sql, maxRows, ct);
        State.QueriesExecuted++;
        await Store(State);
        return result;
    }

    public Task<long> ExecuteAsync(
        string sql,
        IReadOnlyDictionary<string, string?>? parameters = null,
        CancellationToken ct = default)
        => throw new NotSupportedException("ClickHouse connector is read-only by default.");

    public Task<SqlSchemaDto> ReadSchemaAsync(string? table = null, CancellationToken ct = default)
        => Task.FromResult(new SqlSchemaDto(Id.Key, []));

    public Task<SqlQueryResult> InspectSqliteFileAsync(StorageRef sqliteFile, string sql, int maxRows = 200, CancellationToken ct = default)
        => throw new NotSupportedException("SQLite file inspection is not supported by ClickHouse.");
}
