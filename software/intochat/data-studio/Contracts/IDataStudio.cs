using IntoChat.Sdk.Data;
using IntoChat.Sdk.Storage;
using IntoChat.Sdk.UI.Screens;
using Orleans.Concurrency;

namespace IntoChat.Software.DataStudio.Contracts;

[GenerateSerializer, Immutable, Alias("data-studio.saved-chart")]
public sealed record SavedChartDefinition(
    [property: Id(0)] string Id,
    [property: Id(1)] string Title,
    [property: Id(2)] string ChartType,
    [property: Id(3)] string Query,
    [property: Id(4)] string SourceKey);

[NeuronAlias(TypeName), DefaultNeuronType(TypeName), DefaultNeuronKey(DefaultKey)]
public interface IDataStudio : INeuron
{
    const string TypeName = "intochat.data-studio";
    const string DefaultKey = "default";

    [ReadOnly]
    Task<SqlQueryResult> QuerySqlAsync(string sourceKey, string sql, int maxRows = 200, CancellationToken ct = default);

    [ReadOnly]
    Task<SqlQueryResult> QuerySqliteFileAsync(StorageRef sqliteFile, string sql, int maxRows = 200, CancellationToken ct = default);

    [ReadOnly]
    Task<GraphQueryResult> QueryCypherAsync(string cypher, int maxRows = 500, CancellationToken ct = default);

    Task SaveChartAsync(SavedChartDefinition chart, CancellationToken ct = default);

    [ReadOnly]
    Task<SavedChartDefinition[]> ListChartsAsync(CancellationToken ct = default);
}

[NeuronAlias("app.data-studio"), DefaultNeuronType("app.data-studio")]
public interface IDataStudioScreen : IScreen;
