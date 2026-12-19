using System.Globalization;
using DigitalBrain;
using DigitalBrain.Confirmation;
using DigitalBrain.Rules;
using DigitalBrain.UI;
using DigitalBrain.Units;
using IntoChat.OS.Modules.Apps.Approvals;
using IntoChat.OS.Modules.Apps.Tasks;
using Microsoft.Extensions.Logging;
using CardMoved = DigitalBrain.UI.Commands.CardMoved;
using RowSelected = DigitalBrain.UI.Commands.RowSelected;
using SelectionChanged = DigitalBrain.UI.Commands.SelectionChanged;
using TaskStatus = IntoChat.OS.Modules.Apps.Tasks.TaskStatus;

namespace IntoChat.OS.Apps.Tasks;

public sealed partial class TasksApp
{
    [On]
    public async Task ClearDone(TasksClearDone request)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (await RefusedAsync("clear-done", Board.HasCompletedTasks()))
        {
            return;
        }

        if (TasksStore is not { } store)
        {
            await Show(State.WithStatus(LedgerUnavailable("clear Done tasks")));
            return;
        }

        try
        {
            var cleared = await store.ClearCompleted();
            var nextBoard = await ProjectBoardAsync(store);
            var selected = nextBoard.Find(State.SelectedTaskId) is null ? nextBoard.Items.FirstOrDefault()?.Id : State.SelectedTaskId;
            await Show((State with { ProjectedBoard = nextBoard, SelectedTaskId = selected, Source = null })
                .WithStatus(string.Create(CultureInfo.InvariantCulture, $"Cleared {cleared} completed task(s).")));
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            WarnClearDoneRefused(_logger, error);
            await Show(State.WithStatus($"Could not clear Done tasks: {error.Message}"));
        }
    }

    [On]
    public Task AddTask(TasksAddTask request)
    {
        ArgumentNullException.ThrowIfNull(request);
        var title = Blank(State.Draft.Title) ?? string.Create(CultureInfo.InvariantCulture, $"Task #{Board.Items.Length + 1}");
        return CreateTaskAsync(title, State.Draft.Description.Trim(), stage: null);
    }

    [On]
    public Task ToggleStatusFilter(TasksToggleStatusFilter request)
    {
        ArgumentNullException.ThrowIfNull(request);
        var nextStatus = string.Equals(State.Query.Status?.ToString(), request.Status, StringComparison.OrdinalIgnoreCase) ? null : request.Status;
        return Filter(new TasksFilter(Owner: State.Query.Owner, Status: nextStatus, Type: State.Query.Type));
    }

    [On]
    public Task ToggleOwnerFilter(TasksToggleOwnerFilter request)
    {
        ArgumentNullException.ThrowIfNull(request);
        var nextOwner = string.Equals(State.Query.Owner, request.Owner, StringComparison.Ordinal) ? null : request.Owner;
        return Filter(new TasksFilter(Owner: nextOwner, Status: State.Query.Status?.ToString(), Type: State.Query.Type));
    }

    [On]
    public Task EditDraft(TasksEditDraft request)
    {
        ArgumentNullException.ThrowIfNull(request);
        return Blank(request.Field) is { } field
            ? Store(State.UpdateDraftField(field, request.Value))
            : Task.CompletedTask;
    }

    [On]
    public Task OnCardMoved(CardMoved moved)
    {
        ArgumentNullException.ThrowIfNull(moved);
        return SignalChild == KanbanKey ? MoveTaskAsync("move-task", moved.CardId, moved.ColumnId) : Task.CompletedTask;
    }

    [On]
    public Task OnSelectionChanged(SelectionChanged changed)
    {
        ArgumentNullException.ThrowIfNull(changed);
        return SignalChild switch
        {
            KanbanKey => Show(State.SelectTaskOrFlow(changed.Id)),
            StepperKey => MoveSelectedTaskAsync(changed.Id),
            TabsKey => Show(State.SelectTab(changed.Id)),
            _ => Task.CompletedTask,
        };
    }

    [On]
    public Task OnRowSelected(RowSelected selected)
    {
        ArgumentNullException.ThrowIfNull(selected);
        return SignalChild == TableKey ? Show(State.SelectTaskOrFlow(selected.RowId)) : Task.CompletedTask;
    }

    [On]
    public Task OnTasksChanged(TasksChanged? changed) => changed is null ? Task.CompletedTask : RefreshTasksAndSyncAsync();

    [On]
    public Task OnTaskAsked(TaskAsked? asked) => asked is null ? Task.CompletedTask : RefreshTasksAndSyncAsync();

    private Task MoveSelectedTaskAsync(string stepId)
        => TasksWorkspaceState.TryNormalizeStage(stepId) is { } stage
            && SelectedTask is { } selected
            && !string.Equals(selected.Stage, stage, StringComparison.Ordinal)
            ? MoveTaskAsync("move-task", selected.Id, stage)
            : Task.CompletedTask;

    private async Task CancelTaskAsync(string taskId)
    {
        if (TasksStore is not { } store)
        {
            await Show(State.WithStatus("Could not cancel: task store unavailable."));
            return;
        }

        try
        {
            await store.Transition(taskId, TaskStatus.Failed);
            await Show(State.WithStatus($"Cancelled {taskId}"));
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            WarnCancelRefused(_logger, error);
            await Show(State.WithStatus($"Could not cancel: {error.Message}"));
        }
    }

    private async Task PointFocusToInoAsync(string alias)
    {
        if (Focus is not { } focus)
        {
            return;
        }

        try { await focus.Point("window:ino", FocusTone.Info, $"Change unit {alias}", new FocusAction("open", "ino")); }
        catch (Exception error) when (error is not OperationCanceledException) { _logger.LogDebug(error, "Focus pointer is optional."); }
    }

    private async Task CreateTaskAsync(string title, string description, string? stage)
    {
        if (TasksStore is not { } store)
        {
            await Show(State.WithStatus(LedgerUnavailable("add the task")));
            return;
        }

        try
        {
            var created = await store.Create(title, description);
            if (TaskBoard.StatusOfColumn(stage) is var status && status != created.Status)
            {
                created = await store.Transition(created.TaskId, status);
            }

            await Show((State with { ProjectedBoard = await ProjectBoardAsync(store) }).Added(created));
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            WarnNewTaskRefused(_logger, error);
            await Show(State.WithStatus($"Could not add the task: {error.Message}"));
        }
    }

    private async Task MoveTaskAsync(string operation, string taskId, string? stage)
    {
        if (await RefusedAsync(operation, Board.TaskExists(taskId), TaskBoard.ValidStageColumn(stage), Board.IsLedgerTask(taskId)))
        {
            return;
        }

        var card = Board.Find(taskId)!;
        var normalized = TasksWorkspaceState.NormalizeStage(stage);
        var selected = State.SelectTaskOrFlow(card.Id);
        if (TaskBoard.StatusForMove(card, normalized) is not { } status)
        {
            await Show(selected.WithStatus($"'{card.Title}' is already in {TasksWorkspaceState.StageTitle(normalized)}."));
            return;
        }

        if (TasksStore is not { } store)
        {
            await Show(selected.WithStatus(LedgerUnavailable("move the task")));
            return;
        }

        await TransitionCardAsync(store, card, normalized, status, selected);
    }

    private async Task TransitionCardAsync(ITasks store, TaskWorkItem card, string normalized, TaskStatus status, TasksWorkspaceState selected)
    {
        try
        {
            await store.Transition(card.Id, status);
            var nextBoard = await ProjectBoardAsync(store);
            await Show((selected with { ProjectedBoard = nextBoard }).WithStatus($"Moved '{card.Title}' to {TasksWorkspaceState.StageTitle(normalized)}."));
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            WarnMoveRefused(_logger, error);
            await Show(selected.WithStatus($"Could not move '{card.Title}': {error.Message}"));
        }
    }
}
