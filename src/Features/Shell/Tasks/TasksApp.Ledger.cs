using DigitalBrain;
using DigitalBrain.Confirmation;
using DigitalBrain.Rules;
using DigitalBrain.Units;
using IntoChat.OS.Modules.Apps.Approvals;
using IntoChat.OS.Modules.Apps.Scripts;
using IntoChat.OS.Modules.Apps.Tasks;
using Microsoft.Extensions.Logging;

namespace IntoChat.OS.Apps.Tasks;

public sealed partial class TasksApp
{
    private T? OptionalService<T>(string key) where T : class
    {
        try { return Brain.Get<T>(key); }
        catch (Exception ex) when (ex is InvalidOperationException or DigitalBrain.Invocation.BindingException) { return null; }
    }

    private async Task ImportLegacyTasksAsync()
    {
        if (State.LegacyTasksImported || State.LegacyTasks.Length == 0 || TasksStore is not { } store)
        {
            return;
        }

        try
        {
            foreach (var item in State.LegacyTasksMissingFrom(await store.List()))
            {
                var created = await store.Create(item.Title.Trim(), item.Description.Trim(), item.Tag);
                if (TaskBoard.StatusOfColumn(item.Stage) is var status && status != created.Status)
                {
                    await store.Transition(created.TaskId, status);
                }
            }

            await Store(State with { LegacyTasksImported = true });
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            WarnLegacyImportFailed(_logger, error);
        }
    }

    private static async Task<TaskBoard> ProjectBoardAsync(ITasks store)
        => TaskBoard.Project(await store.List());

    private async Task<bool> RefusedAsync(string operation, params Rule[] rules)
    {
        if (Decision.Check(operation, rules) is not { } refusal)
        {
            return false;
        }

        await ApplyDecisionAsync(Decision.Refuse<TasksWorkspaceState>(refusal.Rejection));
        return true;
    }

    private static string LedgerUnavailable(string action) => $"Could not {action}: the task ledger is unavailable.";

    private async Task RefreshTasksAndSyncAsync()
    {
        await ImportLegacyTasksAsync();
        var nextBoard = await TryReadBoardAsync();
        var nextApprovals = await TryReadApprovalsAsync();
        var nextConfirmations = await TryReadConfirmationsAsync();
        var nextState = State with
        {
            ProjectedBoard = nextBoard,
            ProjectedApprovals = nextApprovals,
            ProjectedConfirmations = nextConfirmations,
        };
        if (nextState.SelectedTaskId is null && nextBoard.Items.FirstOrDefault() is { } first)
        {
            nextState = nextState.SelectTaskOrFlow(first.Id);
        }

        await Show(nextState);
    }

    private async Task<TaskBoard> TryReadBoardAsync()
    {
        if (TasksStore is not { } store)
        {
            return State.ProjectedBoard;
        }

        try { return TaskBoard.Project(await store.List()); }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            WarnBoardReadFailed(_logger, error);
            return State.ProjectedBoard;
        }
    }

    private async Task<Approval[]> TryReadApprovalsAsync()
    {
        if (Approvals is not { } approvals)
        {
            return State.ProjectedApprovals;
        }

        try { return [.. await approvals.Pending()]; }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            WarnApprovalsOptional(_logger, error);
            return State.ProjectedApprovals;
        }
    }

    private async Task<ConfirmationRequested[]> TryReadConfirmationsAsync()
    {
        if (ConfirmationInbox is not { } confirmationInbox)
        {
            return [];
        }

        try
        {
            var inbox = await confirmationInbox.Read();
            var now = CurrentUtcNow(Time ?? _injectedTime);
            return [.. inbox.Pending.Where(p => p.ExpiresAt > now)];
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            _logger.LogDebug(error, "Confirmations inbox is optional in minimal TasksApp hosts.");
            return [];
        }
    }

    private async Task<BehaviorScriptManifest?> UnitOfAsync(string flowId)
    {
        if (BehaviorHost is not { } host)
        {
            return null;
        }

        var key = FlowKey(flowId);
        try { return (await host.ListMounted()).FirstOrDefault(m => string.Equals(m.ScriptId, key, StringComparison.Ordinal)); }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            WarnBehaviorHostOptional(_logger, error);
            return null;
        }
    }

    private static string FormatUnitSource(BehaviorScriptManifest manifest)
    {
        var signals = manifest.SubscribedSignals.Length == 0 ? "none" : string.Join(", ", manifest.SubscribedSignals);
        var contracts = manifest.ScopedContracts.Length == 0 ? "none" : string.Join(", ", manifest.ScopedContracts);
        return $"{manifest.ScriptId} · {manifest.Status} · sha256 {manifest.Sha256}\nSignals: {signals}\nContracts: {contracts}";
    }

    private static string FlowKey(string flowId) => flowId[(flowId.LastIndexOf('/') + 1)..];
    private static string? Blank(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    [LoggerMessage(Level = LogLevel.Warning, Message = "The cancel was refused; the status line reports why.")]
    private static partial void WarnCancelRefused(ILogger logger, Exception exception);
    [LoggerMessage(Level = LogLevel.Warning, Message = "The task ledger refused Clear Done; the status line reports why.")]
    private static partial void WarnClearDoneRefused(ILogger logger, Exception exception);
    [LoggerMessage(Level = LogLevel.Warning, Message = "The task ledger refused the new task; the status line reports why.")]
    private static partial void WarnNewTaskRefused(ILogger logger, Exception exception);
    [LoggerMessage(Level = LogLevel.Warning, Message = "The task ledger refused the move; the card stays where the ledger has it.")]
    private static partial void WarnMoveRefused(ILogger logger, Exception exception);
    [LoggerMessage(Level = LogLevel.Warning, Message = "Importing the legacy Tasks list into the task ledger failed; the next refresh tries again.")]
    private static partial void WarnLegacyImportFailed(ILogger logger, Exception exception);
    [LoggerMessage(Level = LogLevel.Warning, Message = "The task ledger could not be read; the board keeps the tasks it last read.")]
    private static partial void WarnBoardReadFailed(ILogger logger, Exception exception);
    [LoggerMessage(Level = LogLevel.Warning, Message = "Approvals are optional when the inbox is not reachable.")]
    private static partial void WarnApprovalsOptional(ILogger logger, Exception exception);
    [LoggerMessage(Level = LogLevel.Warning, Message = "The behavior host is optional.")]
    private static partial void WarnBehaviorHostOptional(ILogger logger, Exception exception);
}
