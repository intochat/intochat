using DigitalBrain;
using DigitalBrain.Kernel;
using DigitalBrain.Operations;

namespace IntoChat.OS.Modules.Apps;

internal static class FilesOperationTracker
{
    public static FilesBrowserState? ApplyProgress(FilesBrowserState state, OperationProgress progress)
    {
        if (!state.Operations.Any(item => item.Id == progress.Operation.Value && !item.Done)) { return null; }
        var fraction = Math.Clamp(progress.Fraction, 0, 1);
        return state with { Operations = [.. state.Operations.Select(item => item.Id == progress.Operation.Value ? item with { Fraction = fraction } : item)] };
    }

    public static (FilesBrowserState Next, FilesChanged? Changed)? ApplyDone(FilesBrowserState state, OperationDone done)
    {
        var current = state.Operations.FirstOrDefault(item => item.Id == done.Operation.Value && !item.Done);
        if (current is null) { return null; }

        var failed = done.Result is OperationResult.Failed;
        var status = StatusOf(current, done.Result);
        var updated = state.Operations.Select(item => item.Id == done.Operation.Value
            ? item with { Done = true, Fraction = 1, Failed = failed, Status = status }
            : item).ToArray();
        var signal = done.Result is OperationResult.Succeeded
            ? new FilesChanged(current.Connection, current.FolderId, current.ItemId, current.Action)
            : null;
        return (state with { Operations = updated }, signal);
    }

    public static async Task FollowAsync(
        IOperations? operations,
        ISignalHistory? history,
        BrainId brain,
        string operationId,
        Func<OperationProgress, Task> onProgress,
        Func<OperationDone, Task> onDone,
        CancellationToken ct)
    {
        if (operations is null) { return; }
        var opId = new OperationId(operationId);
        await operations.Reconcile(opId, ct);

        if (operations is IOperationsQuery query && await query.Read(opId, ct) is { Result: { } completedResult })
        {
            await onDone(new OperationDone(opId, completedResult));
            return;
        }
        if (history is null) { return; }

        await ReplayHistoryAsync(history, new NeuronId(brain, "runtime.operation", operationId), operationId, onProgress, onDone, ct);
    }

    public static string StatusOf(FilesTrackedOperation operation, OperationResult result) => result switch
    {
        OperationResult.Succeeded => operation.Action == "trash" ? "Moved to trash" : "Completed",
        OperationResult.Cancelled => "Cancelled",
        OperationResult.Planned => "Dry run complete. No files changed.",
        OperationResult.Failed failed => "Failed: " + failed.Code,
        _ => "Finished",
    };

    private static async Task ReplayHistoryAsync(
        ISignalHistory history,
        NeuronId source,
        string operationId,
        Func<OperationProgress, Task> onProgress,
        Func<OperationDone, Task> onDone,
        CancellationToken ct)
    {
        long since = 0;
        OperationProgress? latest = null;
        while (true)
        {
            var page = await history.Read(source, since, 128, ct);
            foreach (var entry in page.Signals)
            {
                if (entry.Signal is OperationDone done && done.Operation.Value == operationId) { await onDone(done); return; }
                if (entry.Signal is OperationProgress progress && progress.Operation.Value == operationId) { latest = progress; }
                since = entry.Sequence;
            }
            if (page.Signals.Count == 0 || since >= page.Last) { break; }
        }
        if (latest is not null) { await onProgress(latest); }
    }
}
