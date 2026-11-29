using DigitalBrain;
using DigitalBrain.Contracts;
using DigitalBrain.Neurons;
using IntoChat.OS.Apps.Ino.Contracts;
using IntoChat.OS.Modules.AI.Memory;
using IntoChat.OS.Modules.Apps;
using Microsoft.Extensions.Logging;

namespace IntoChat.OS.Apps.Ino;

public sealed record InoConnectDbOutcome(bool Succeeded, string? ConnectedDatabase = null, string? ResultText = null, InoCard? Card = null, string? ErrorMessage = null);

public sealed record InoQueryDbOutcome(bool Succeeded, DataQueryResult? Result = null, string? ErrorMessage = null);

[Neuron("ino.workspace-tools")]
internal sealed partial class InoWorkspaceTools : Neuron, IInoWorkspaceTools
{
    public const string DefaultKey = "ino/workspace-tools";
    private const string DataKey = "ino/data";

    [Slot(Key = DataKey)] private partial IData Data { get; }
    [Slot(Key = WorkspaceFilesDefaults.Key, Required = false)] private partial IWorkspaceFiles? WorkspaceFiles { get; }
    [Slot(Key = "memory", Required = false)] private partial IMemory? Memory { get; }
    [Slot(Key = "main", Required = false)] private partial IAppStudio? AppStudio { get; }

    private ILogger<InoWorkspaceTools>? Logger { get; }

    public InoWorkspaceTools() : this(null) { }

    [Microsoft.Extensions.DependencyInjection.ActivatorUtilitiesConstructor]
    public InoWorkspaceTools(ILogger<InoWorkspaceTools>? logger = null) => Logger = logger;

    public async Task<InoConnectDbOutcome> ConnectDbAsync(string connectionString)
    {
        try
        {
            var result = await Data.Connect(connectionString);
            var connectedDb = (await Data.Read()).ConnectedDatabase;
            return new InoConnectDbOutcome(true, connectedDb, result.Text, result.Card);
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            if (Logger is { } log) { InoLog.LogDatabaseFailed(log, error, "connect-db"); }
            return new InoConnectDbOutcome(false, ErrorMessage: error.Message);
        }
    }

    public async Task<InoQueryDbOutcome> QueryDbAsync(string sql, string database)
    {
        // The brain the query runs for is the kernel-stamped caller's, never an argument.
        var callerBrain = Context.Caller?.Brain ?? throw new UnauthorizedAccessException("A query runs only for a stamped caller.");
        DataQueryResult result;
        try
        {
            result = await IntoChat.OS.Apps.Data.WorkspaceDataset.Read(WorkspaceFiles, sql) is { } dataset
                ? DataAnalyticsEngine.ExecuteInMemory(sql, database, dataset.Text, dataset.Path, callerBrain)
                : await DataAnalyticsEngine.ExecuteAsync(sql, database, brain: callerBrain);
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            if (Logger is { } log) { InoLog.LogDatabaseFailed(log, error, "query-db"); }
            return new InoQueryDbOutcome(false, ErrorMessage: error.Message);
        }

        if (Memory is { } memory)
        {
            await TryOptionalAsync("memory", () =>
                memory.CaptureEpisode("ino.query", $"SQL: {sql} | Rows: {result.Rows.Length} | Chart: {result.ChartTitle}", importance: 6));
        }

        return new InoQueryDbOutcome(true, Result: result);
    }

    public async Task<string> MakeAsync(string sentence, string defaultTarget)
    {
        var target = defaultTarget;
        if (AppStudio is { } studio)
        {
            target = await ReadOptionalAsync("app-studio", target, async () => (await studio.Build(sentence)).Name);
        }

        if (Memory is { } memory)
        {
            await TryOptionalAsync("memory", () =>
                memory.CaptureEpisode("ino.make", $"Target: {target} | Sentence: {sentence}", importance: 6));
        }

        return target;
    }

    private async Task TryOptionalAsync(string target, Func<Task> action)
    {
        try { await action(); }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            if (Logger is { } log) { InoLog.LogOptionalUnavailable(log, error, target); }
        }
    }

    private async Task<T> ReadOptionalAsync<T>(string target, T fallback, Func<Task<T>> action)
    {
        try { return await action(); }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            if (Logger is { } log) { InoLog.LogOptionalUnavailable(log, error, target); }
            return fallback;
        }
    }
}
