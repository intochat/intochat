using IntoChat.Software.DataStudio.Contracts;
using IntoChat.Sdk.Data;
using IntoChat.Sdk.Storage;
using Orleans.Runtime;

namespace IntoChat.Software.DataStudio.Internal;

[GenerateSerializer]
internal sealed class DataStudioState
{
    [Id(0)] public Dictionary<string, SavedChartDefinition> SavedCharts { get; set; } = new(StringComparer.Ordinal);
}

[GrainType(IDataStudio.TypeName)]
internal sealed class DataStudio(
    [PersistentState("data-studio", "brain-state")] IPersistentState<DataStudioState> state,
    INeuronProxies neurons,
    IDataSourceRegistry sources)
    : Neuron<DataStudioState>(state), IDataStudio
{
    private const string SqliteSource = "sqlite";

    public async Task<SqlQueryResult> QuerySqlAsync(string sourceKey, string sql, int maxRows = 200, CancellationToken ct = default)
        => await (await SqlSource(sourceKey, ct)).QueryReadOnlyAsync(sql, maxRows: maxRows, ct: ct);

    public async Task<SqlQueryResult> QuerySqliteFileAsync(StorageRef sqliteFile, string sql, int maxRows = 200, CancellationToken ct = default)
        => await (await SqlSource(SqliteSource, ct)).InspectSqliteFileAsync(sqliteFile, sql, maxRows, ct);

    public Task<GraphQueryResult> QueryCypherAsync(string cypher, int maxRows = 500, CancellationToken ct = default)
        => neurons.Get<IGraphDatabase>(Id.Brain).QueryReadAsync(cypher, maxRows: maxRows, ct: ct);

    public async Task SaveChartAsync(SavedChartDefinition chart, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(chart);
        State.SavedCharts[chart.Id] = chart;
        await Store(State);
    }

    public Task<SavedChartDefinition[]> ListChartsAsync(CancellationToken ct = default)
        => Task.FromResult(State.SavedCharts.Values.ToArray());

    // Several engines answer ISqlDatabase, so the contract alone never says which one is meant.
    private async Task<ISqlDatabase> SqlSource(string sourceKey, CancellationToken ct)
    {
        var sql = (await sources.ListAsync(ct)).Where(static source => source.SqlNeuronType is not null).ToArray();
        var type = sql.FirstOrDefault(source => string.Equals(source.Id, sourceKey, StringComparison.OrdinalIgnoreCase))?.SqlNeuronType
            ?? throw new ArgumentException($"'{sourceKey}' cannot be queried with SQL. Use one of: {string.Join(", ", sql.Select(static source => source.Id))}.");
        return neurons.Get<ISqlDatabase>(new NeuronId(Id.Brain, type, "default"));
    }
}
