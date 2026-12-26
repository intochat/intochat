using IntoChat.Sdk.Data;
using IntoChat.Sdk.Storage;
using Orleans.Runtime;

namespace Postgres.Software.Postgres.Internal;

[GenerateSerializer]
internal sealed class PostgresDatabaseState
{
    [Id(0)] public string DatabaseName { get; set; } = "intochat";
}

[GrainType(ISqlDatabase.TypeName)]
internal sealed class PostgresDatabase(
    [PersistentState("state", BrainStorage.Store)] IPersistentState<PostgresDatabaseState> state,
    [PersistentState("synapses", BrainStorage.Store)] IPersistentState<SynapseTable> synapses)
    : Neuron<PostgresDatabaseState>(state, synapses), ISqlDatabase
{
    public Task<SqlQueryResult> QueryReadOnlyAsync(
        string sql,
        IReadOnlyDictionary<string, string?>? parameters = null,
        int maxRows = 200,
        CancellationToken ct = default)
    {
        SqlReadOnlyGuard.EnsureReadOnly(sql);
        _ = parameters;
        _ = maxRows;
        return Task.FromResult(new SqlQueryResult([], [], 0, false, 0));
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

    public Task<SqlQueryResult> InspectSqliteFileAsync(
        StorageRef sqliteFile,
        string sql,
        int maxRows = 200,
        CancellationToken ct = default)
    {
        SqlReadOnlyGuard.EnsureReadOnly(sql);
        _ = sqliteFile;
        _ = maxRows;
        throw new NotSupportedException("Use the SQLite provider (data.sql.sqlite) to inspect .sqlite files.");
    }
}
