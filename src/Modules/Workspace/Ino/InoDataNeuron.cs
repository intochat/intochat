using DigitalBrain.Capabilities;
using DigitalBrain.Operations;
using Microsoft.Extensions.Logging;

namespace IntoChat.OS.Modules.Apps;

[DigitalBrain.Neurons.Neuron("ino.data")]
internal sealed partial class InoDataNeuron(ILogger<InoDataNeuron> logger, ICapabilityBroker? broker = null)
    : DigitalBrain.Neurons.Neuron<InoDataState>, IData
{
    private const string Database = "workspace-files";
    private long _revision;

    private BrainWorkspaceFiles? Workspace => broker is null ? null : new BrainWorkspaceFiles(broker, Id.Brain);

    public Task<InoDataState> Read() => Task.FromResult(State);

    public async Task<InoToolResult> Query(string sql)
    {
        var statement = string.IsNullOrWhiteSpace(sql) ? InoDataCards.DefaultSql : sql.Trim();
        try
        {
            var result = await DataAnalyticsEngine.ExecuteOnWorkspaceAsync(statement, Database, Workspace, Id.Brain);
            if (result.Columns.Length == 0 && result.Rows.Length == 0) { return new InoToolResult(result.Summary, Ok: false); }

            var index = State.Charts.Length + 1;
            var cards = InoDataCards.Build(result, Database, $"table-{index}", $"chart-{index}", Id.Brain);
            await Save(State with { Charts = [.. State.Charts, cards.Chart] }, new InoDataChanged(++_revision));
            var preview = string.Join("\n", result.Rows.Take(5).Select(row => "- " + string.Join(" | ", row)));
            return new InoToolResult($"{result.Summary}\n{result.Columns.Length} column(s), {result.Rows.Length} row(s):\n{string.Join(" | ", result.Columns)}\n{preview}", cards.Table);
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            await Faulted("ino.data.query", error).ConfigureAwait(true);
            return new InoToolResult($"Could not run the query: {error.Message}", Ok: false);
        }
    }

    public async Task<InoToolResult> Chart(string spec)
    {
        try
        {
            var result = await DataAnalyticsEngine.ExecuteOnWorkspaceAsync(string.IsNullOrWhiteSpace(spec) ? "chart" : spec.Trim(), Database, Workspace, Id.Brain);
            if (result.Columns.Length == 0 && result.ChartPoints.Length == 0) { return new InoToolResult(result.Summary, Ok: false); }

            var index = State.Charts.Length + 1;
            var chart = InoDataCards.Build(result, Database, $"table-{index}", $"chart-{index}", Id.Brain).Chart;
            await Save(State with { Charts = [.. State.Charts, chart] }, new InoDataChanged(++_revision));
            return new InoToolResult($"Rendered a {result.ChartKind} chart '{result.ChartTitle}' with {result.ChartPoints.Length} point(s).", State.Charts[^1]);
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            await Faulted("ino.data.chart", error).ConfigureAwait(true);
            return new InoToolResult($"Could not build the chart: {error.Message}", Ok: false);
        }
    }

    private async Task Faulted(string operation, Exception error)
    {
        var detail = error.Message.Length > 500 ? error.Message[..500] : error.Message;
        try
        {
            await Publish(new OperationFaulted(operation, "ino.data.execute", Retryable: false, detail)).ConfigureAwait(true);
        }
        catch (Exception publishError) when (publishError is not OperationCanceledException and not OutOfMemoryException)
        {
            WarnPublishingFault(logger, publishError, operation);
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "publishing {Operation} fault")]
    private static partial void WarnPublishingFault(ILogger logger, Exception exception, string operation);
}
