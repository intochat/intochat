using IntoChat.OS.Modules.UI.Controls;
using IntoChat.OS.UI;

namespace IntoChat.OS.Apps.Tasks;

internal static class TasksScreenViewProps
{
    private static readonly KanbanColumnItem[] BoardColumns =
    [
        new("backlog", "Backlog", "list-todo"),
        new("in-progress", "In Progress", "play"),
        new("review", "Review", "eye"),
        new("done", "Done", "circle-check"),
    ];

    private static readonly QueryTableColumn[] TableColumns =
    [
        new("id", "ID"),
        new("title", "Title"),
        new("stage", "Stage"),
        new("owner", "Owner"),
        new("tag", "Kind"),
    ];

    public static TabStripProps TabsOf(TasksWorkspaceState state) => new(
        [new("board", "Board"), new("table", "Table"), new("approvals", "Approvals")],
        AutomationName: "Tasks views",
        SelectedId: TasksWorkspaceState.UiTabId(state.ActiveTab));

    public static KanbanProps BoardOf(TasksWorkspaceState state, TaskWorkItem[] visible)
    {
        KanbanCardItem[] cards =
        [
            .. TasksWorkspaceState.StageIds.SelectMany(stage => visible
                .Where(t => string.Equals(t.Stage, stage, StringComparison.Ordinal))
                .Select(t => new KanbanCardItem(
                    t.Id,
                    stage,
                    t.Title,
                    string.IsNullOrWhiteSpace(t.Description) ? null : t.Description,
                    t.Tag,
                    ActorDisplay.Name(t.Owner)))),
        ];
        var selected = cards.Any(c => string.Equals(c.Id, state.SelectedTaskId, StringComparison.Ordinal))
            ? state.SelectedTaskId
            : cards.FirstOrDefault()?.Id;
        return new KanbanProps("Tasks Board", BoardColumns, cards, SelectedCardId: selected);
    }

    public static StepperProps LifecycleOf(TaskWorkItem? selected)
    {
        var activeStage = selected?.Stage ?? "backlog";
        var activeIdx = Math.Max(0, Array.IndexOf(TasksWorkspaceState.StageIds, activeStage));
        StepperItem[] steps =
        [
            .. TasksWorkspaceState.StageIds.Select((stageId, idx) => new StepperItem(
                stageId,
                TasksWorkspaceState.StageTitle(stageId),
                activeStage == "done" || idx < activeIdx ? StepperStatus.Done
                    : idx == activeIdx ? StepperStatus.Active
                    : StepperStatus.Pending)),
        ];
        var title = selected is { } task ? $"Lifecycle · {task.Title}" : "Task Lifecycle";
        return new StepperProps(steps, title, ActiveStepId: activeStage);
    }

    public static QueryTableProps TableOf(TasksWorkspaceState state, TaskWorkItem[] visible)
    {
        QueryTableRow[] rows =
        [
            .. visible.Select(t => new QueryTableRow(t.Id, [t.Id, t.Title, TasksWorkspaceState.StageTitle(t.Stage), ActorDisplay.Name(t.Owner), t.Tag])),
        ];
        var selected = rows.Any(r => string.Equals(r.Id, state.SelectedTaskId, StringComparison.Ordinal)) ? state.SelectedTaskId : null;
        return new QueryTableProps("Tasks", TableColumns, Rows: rows, SelectedRowId: selected);
    }
}
