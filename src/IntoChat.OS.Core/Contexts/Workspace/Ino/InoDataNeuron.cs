using DigitalBrain.Capabilities;
using DigitalBrain.Operations;
using Microsoft.Extensions.Logging;

namespace IntoChat.OS.Modules.Apps;

// The one door to the query engine (Ino's tool, Ino's query-db and Data Studio all call it): it reads the brain's workspace
// files through the broker, under the caller of each call. Datasets are workspace files only; a stored ConnectedDatabase
// from the retired connect-db is never read.
[DigitalBrain.Neurons.Neuron("ino.data")]
internal sealed partial class InoDataNeuron(ILogger<InoDataNeuron> logger, ICapabilityBroker? broker = null) : DigitalBrain.Neurons.Neuron<InoDataState>, IData
{
    private const string Database = "workspace-files";

    private long _revision;

    private BrainWorkspaceFiles? Workspace => broker is null ? null : new BrainWorkspaceFiles(broker, Id.Brain);

    public Task<InoDataState> Read() => Task.FromResult(State);

    public async Task<InoToolResult> Query(string sql)
    {
        var statement = string.IsNullOrWhiteSpace(sql) ? InoDataCards.DefaultSql : sql.Trim();
        DataQueryResult result;
        InoCard table;
        try
        {
            result = await DataAnalyticsEngine.ExecuteOnWorkspaceAsync(statement, Database, Workspace, Id.Brain);
            if (result.Columns.Length == 0 && result.Rows.Length == 0)
            {
                return new InoToolResult(result.Summary, Ok: false);
            }

            var index = State.Charts.Length + 1;
            var cards = InoDataCards.Build(result, Database, $"table-{index}", $"chart-{index}", Id.Brain);
            table = cards.Table;
            await Save(State with { Charts = [.. State.Charts, cards.Chart] }, new InoDataChanged(++_revision));
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            await Faulted("ino.data.query", error).ConfigureAwait(true);
            return new InoToolResult($"Could not run the query: {error.Message}", Ok: false);
        }

        var preview = string.Join("\n", result.Rows.Take(5).Select(row => "- " + string.Join(" | ", row)));
        return new InoToolResult($"{result.Summary}\n{result.Columns.Length} column(s), {result.Rows.Length} row(s):\n{string.Join(" | ", result.Columns)}\n{preview}", table);
    }

    public async Task<InoToolResult> Chart(string spec)
    {
        DataQueryResult result;
        try
        {
            result = await DataAnalyticsEngine.ExecuteOnWorkspaceAsync(string.IsNullOrWhiteSpace(spec) ? "chart" : spec.Trim(), Database, Workspace, Id.Brain);
            if (result.Columns.Length == 0 && result.ChartPoints.Length == 0)
            {
                return new InoToolResult(result.Summary, Ok: false);
            }

            var index = State.Charts.Length + 1;
            var chart = InoDataCards.Build(result, Database, $"table-{index}", $"chart-{index}", Id.Brain).Chart;
            await Save(State with { Charts = [.. State.Charts, chart] }, new InoDataChanged(++_revision));
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            await Faulted("ino.data.chart", error).ConfigureAwait(true);
            return new InoToolResult($"Could not build the chart: {error.Message}", Ok: false);
        }

        return new InoToolResult($"Rendered a {result.ChartKind} chart '{result.ChartTitle}' with {result.ChartPoints.Length} point(s).", State.Charts[^1]);
    }

    // A failure the query engine contained surfaces as an observable fault on this brain's signal log; the caller
    // still gets its refusal text, and a fault that cannot publish is logged instead of masking the refusal.
    private async Task Faulted(string operation, Exception error)
    {
        var detail = error.Message.Length > 500 ? error.Message[..500] : error.Message;
        try
        {
            await Publish(new OperationFaulted(operation, "ino.data.execute", Retryable: false, detail)).ConfigureAwait(true);
        }
        catch (Exception publishError) when (publishError is not OperationCanceledException and not OutOfMemoryException)
        {
            Warn_publishing_fault(logger, publishError, operation);
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "publishing {operation} fault")]
    private static partial void Warn_publishing_fault(ILogger logger, Exception exception, string operation);
}
