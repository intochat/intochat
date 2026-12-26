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
    [PersistentState("data-studio", "brain-state")] IPersistentState<DataStudioState> state)
    : Neuron<DataStudioState>(state), IDataStudio
{
    public Task<SqlQueryResult> QuerySqlAsync(string sourceKey, string sql, int maxRows = 200, CancellationToken ct = default)
        => GrainFactory.GetGrain<ISqlDatabase>(sourceKey).QueryReadOnlyAsync(sql, maxRows: maxRows, ct: ct);

    public Task<SqlQueryResult> QuerySqliteFileAsync(StorageRef sqliteFile, string sql, int maxRows = 200, CancellationToken ct = default)
        => GrainFactory.GetGrain<ISqlDatabase>("sqlite").InspectSqliteFileAsync(sqliteFile, sql, maxRows, ct);

    public Task<GraphQueryResult> QueryCypherAsync(string cypher, int maxRows = 500, CancellationToken ct = default)
        => GrainFactory.GetGrain<IGraphDatabase>("default").QueryReadAsync(cypher, maxRows: maxRows, ct: ct);

    public async Task SaveChartAsync(SavedChartDefinition chart, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(chart);
        State.SavedCharts[chart.Id] = chart;
        await Store(State);
    }

    public Task<SavedChartDefinition[]> ListChartsAsync(CancellationToken ct = default)
        => Task.FromResult(State.SavedCharts.Values.ToArray());
}
