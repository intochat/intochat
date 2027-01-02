using IntoChat.Software.DataStudio.Contracts;
using IntoChat.Software.DataStudio.Internal;
using IntoChat.Sdk.Data;
using IntoChat.Sdk.Storage;
using IntoChat.Sdk.UI;
using IntoChat.Telemetry;
using IntoChat.Testing;
using System.Diagnostics.Metrics;
using Orleans;
using Reqnroll;
using Xunit;

namespace IntoChat.Software.DataStudio.Specs;

[Binding]
public sealed class DataStudioSteps : IAsyncDisposable
{
    private SoftwareTestHarness<DataStudioSoftware>? _harness;
    private SqlQueryResult? _lastSqlResult;
    private StorageRef? _lastSqliteRef;
    private DataStudioScreen? _screen;
    private string _lastScreenJson = string.Empty;
    private int _queryTelemetrySamples;
    private MeterListener? _meterListener;
    private string? _answer;
    private Exception? _refusal;

    private IDataStudio Studio => _harness!.Get<IDataStudio>();

    [Given(@"""(.*)"" boots DataStudioSoftware")]
    public async Task GivenBootsDataStudio(string user)
    {
        _harness = await SoftwareTestHarness<DataStudioSoftware>.StartAsync(
            SoftwareRuntimeMode.OrleansTestCluster,
            defaultBrain: user,
            configureFakes: FakeDatabases.AddTo);
    }

    [When(@"""(.*)"" asks ""(.*)"" with SQL")]
    public async Task WhenAsksWithSql(string person, string source)
        => _refusal = await Record.ExceptionAsync(async () =>
            _answer = (await _harness!.Get<IDataStudio>(brain: person).QuerySqlAsync(source, "SELECT 1")).Rows[0][0]);

    [When(@"""(.*)"" asks the graph")]
    public async Task WhenAsksGraph(string person)
        => _answer = (await _harness!.Get<IDataStudio>(brain: person).QueryCypherAsync("MATCH (n) RETURN n")).Rows[0]["answer"];

    [Then(@"""(.*)"" answers for ""(.*)""")]
    public void ThenAnswersFor(string neuronType, string person)
    {
        Assert.Null(_refusal);
        Assert.Equal($"{neuronType} of {person}", _answer);
    }

    [Then(@"it is refused because ""(.*)""")]
    public void ThenRefused(string reason)
    {
        Assert.NotNull(_refusal);
        Assert.Equal(reason, _refusal.Message);
    }

    [When(@"""(.*)"" queries ""(.*)"" on ""(.*)"" via IDataStudio")]
    public async Task WhenQueriesSqliteFile(string _, string sql, string uri)
    {
        _lastSqliteRef = new StorageRef(new StorageUri(uri));
        _lastSqlResult = await Studio.QuerySqliteFileAsync(_lastSqliteRef, sql);
    }

    [Then(@"SqlQueryResult returns the real SQLite row count and rejects ""(.*)""")]
    public async Task ThenReturnsRowCountAndRejectsMutatingSql(string mutatingSql)
    {
        Assert.NotNull(_lastSqlResult);
        Assert.Equal(1, _lastSqlResult!.RowCount);
        Assert.Equal("42", _lastSqlResult.Rows[0][0]);
        await Assert.ThrowsAsync<InvalidOperationException>(
            () => Studio.QuerySqliteFileAsync(_lastSqliteRef!, mutatingSql));
    }

    [When(@"""(.*)"" saves chart ""(.*)"" and deactivates/reactivates DataStudio")]
    public async Task WhenSavesChartAndDeactivates(string _, string chartId)
    {
        await Studio.SaveChartAsync(new SavedChartDefinition(chartId, "Revenue", "bar", "SELECT * FROM orders", "sqlite"));
        await _harness!.DeactivateGrainAsync<IDataStudio>();
    }

    [Then(@"saved chart ""(.*)"" is preserved")]
    public async Task ThenSavedChartIsPreserved(string chartId)
    {
        var charts = await Studio.ListChartsAsync();
        Assert.Contains(charts, c => c.Id == chartId);
    }

    [Given(@"the owner opens ""(.*)""")]
    public async Task GivenOwnerOpensDataStudio(string screenAlias)
    {
        Assert.Equal("app.data-studio", screenAlias);
        _queryTelemetrySamples = 0;
        _meterListener = new MeterListener
        {
            InstrumentPublished = (instrument, listener) =>
            {
                if (instrument.Meter.Name == IntoChatTelemetry.ServiceName && instrument.Name == "intochat.data.query.duration_ms")
                {
                    listener.EnableMeasurementEvents(instrument);
                }
            },
        };
        _meterListener.SetMeasurementEventCallback<double>((instrument, _, _, _) =>
        {
            if (instrument.Name == "intochat.data.query.duration_ms")
            {
                Interlocked.Increment(ref _queryTelemetrySamples);
            }
        });
        _meterListener.Start();

        _harness = await SoftwareTestHarness<DataStudioSoftware>.StartAsync(
            SoftwareRuntimeMode.InMemory,
            defaultBrain: "owner");
        _screen = (DataStudioScreen)_harness.Get<IDataStudioScreen>("default");
        await _screen.On(new DataStudioOpen("sql"));
        _lastScreenJson = ViewValidation.Serialize(_screen.Render());
    }

    [Then(@"the datasource tree displays official brand icons for all registered IDataSourceContributor engines")]
    public void ThenDatasourceTreeDisplaysOfficialBrandIcons()
    {
        foreach (var asset in new[] { "sqlite.png", "postgresql.png", "clickhouse.png", "qdrant.png", "relatedb.png" })
        {
            Assert.Contains(asset, _lastScreenJson, StringComparison.OrdinalIgnoreCase);
        }
    }

    [When(@"the owner runs ""(.*)"" in the ""(.*)"" tab")]
    public async Task WhenOwnerRunsQueryInTab(string sql, string tab)
    {
        await _screen!.On(new DataStudioSetTab(tab));
        await _screen.On(new DataStudioSetSql(sql));
        await _screen.On(new DataStudioRunQuery());
        _lastScreenJson = ViewValidation.Serialize(_screen.Render());
    }

    [Then(@"DataTable renders column ""(.*)"" with row ""(.*)"" and elapsed ms")]
    public void ThenDataTableRendersColumnAndRow(string column, string value)
    {
        Assert.Contains("\"kind\":\"dataTable\"", _lastScreenJson, StringComparison.Ordinal);
        Assert.Contains(column, _lastScreenJson, StringComparison.Ordinal);
        Assert.Contains(value, _lastScreenJson, StringComparison.Ordinal);
        Assert.Contains("ms", _lastScreenJson, StringComparison.Ordinal);
        Assert.True(Volatile.Read(ref _queryTelemetrySamples) >= 1, "Expected intochat.data.query.duration_ms >= 1.");
        _meterListener?.Dispose();
        _meterListener = null;
    }

    public async ValueTask DisposeAsync()
    {
        if (_harness is not null)
        {
            await _harness.DisposeAsync();
        }
    }
}
