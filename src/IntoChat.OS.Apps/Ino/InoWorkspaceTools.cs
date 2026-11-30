using DigitalBrain;
using DigitalBrain.Contracts;
using DigitalBrain.Neurons;
using IntoChat.OS.Apps.Ino.Contracts;
using IntoChat.OS.Modules.AI.Agents.Context;
using IntoChat.OS.Modules.AI.Memory;
using IntoChat.OS.Modules.Apps;
using Microsoft.Extensions.Logging;

namespace IntoChat.OS.Apps.Ino;

// Table: the card IData.Query answered, which carries the result's chart too.
public sealed record InoQueryDbOutcome(bool Succeeded, InoCard? Table = null, string? ErrorMessage = null);

[Neuron("ino.workspace-tools")]
internal sealed partial class InoWorkspaceTools : Neuron, IInoWorkspaceTools
{
    public const string DefaultKey = "ino/workspace-tools";
    private const string DataKey = "ino/data";

    [Slot(Key = DataKey)] private partial IData Data { get; }
    [Slot(Key = "memory", Required = false)] private partial IMemory? Memory { get; }
    [Slot(Key = "main", Required = false)] private partial IAppStudio? AppStudio { get; }
    [Slot(Key = SecurityPosture.Key, Required = false)] private partial IAgentContext? Posture { get; }

    private ILogger<InoWorkspaceTools>? Logger { get; }

    public InoWorkspaceTools() : this(null) { }

    [Microsoft.Extensions.DependencyInjection.ActivatorUtilitiesConstructor]
    public InoWorkspaceTools(ILogger<InoWorkspaceTools>? logger = null) => Logger = logger;

    // The query runs through the data door (IData), which reads the workspace under the stamped caller.
    public async Task<InoQueryDbOutcome> QueryDbAsync(string sql)
    {
        InoToolResult result;
        try
        {
            result = await Data.Query(sql);
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            if (Logger is { } log) { InoLog.LogDatabaseFailed(log, error, "query-db"); }
            return new InoQueryDbOutcome(false, ErrorMessage: error.Message);
        }

        if (!result.Ok || result.Card is not { } table) { return new InoQueryDbOutcome(false, ErrorMessage: result.Text); }

        if (Memory is { } memory)
        {
            await TryOptionalAsync("memory", () =>
                memory.CaptureEpisode("ino.query", $"SQL: {sql} | Rows: {table.Rows?.Length ?? 0} | Chart: {table.Title}", importance: 6));
        }

        return new InoQueryDbOutcome(true, table);
    }

    public async Task<bool> IsStoppedByOwnerAsync()
        => Posture is { } posture && (await posture.Read()).Entries.Any(SecurityPosture.IsOwnerStop);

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
