using static IntoChat.UI.Kit;

namespace IntoChat.Apps.Tasks;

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

    public static Node TabsOf(TasksWorkspaceState state) => new Tabs(
        TasksApp.TabsKey,
        TasksWorkspaceState.UiTabId(state.ActiveTab),
        [new("board", "Board"), new("table", "Table"), new("approvals", "Approvals")],
        Sends(new TasksView()));

    public static Node BoardOf(TasksWorkspaceState state, TaskWorkItem[] visible)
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
        return new KanbanBoard(TasksApp.KanbanKey, BoardColumns, cards, Sends(new TasksMove()), SelectedCardId: selected);
    }

    public static Node LifecycleOf(TaskWorkItem? selected)
    {
        var activeStage = selected?.Stage ?? "backlog";
        var activeIdx = Math.Max(0, Array.IndexOf(TasksWorkspaceState.StageIds, activeStage));
        var buttons = TasksWorkspaceState.StageIds.Select((stageId, idx) =>
        {
            var variant = activeStage == "done" || idx < activeIdx
                ? ButtonVariant.Soft
                : idx == activeIdx ? ButtonVariant.Primary : ButtonVariant.Ghost;
            var btn = Kit.Button(
                TasksWorkspaceState.StageTitle(stageId),
                new TasksMove(selected?.Id, stageId),
                variant,
                key: $"tasks:step:{stageId}",
                small: true);
            return selected is null ? btn with { Enabled = false } : btn;
        }).ToArray();
        var title = selected is { } task ? $"Lifecycle · {task.Title}" : "Task Lifecycle";
        return new SettingsSectionNode(TasksApp.StepperKey, title, [Kit.HStack(Space.Xs, buttons)], Flat: true);
    }

    public static Node TableOf(TasksWorkspaceState state, TaskWorkItem[] visible)
    {
        IReadOnlyList<string>[] rows =
        [
            .. visible.Select(t => (IReadOnlyList<string>)[t.Id, t.Title, TasksWorkspaceState.StageTitle(t.Stage), ActorDisplay.Name(t.Owner), t.Tag]),
        ];
        var selected = visible.Any(t => string.Equals(t.Id, state.SelectedTaskId, StringComparison.Ordinal)) ? state.SelectedTaskId : null;
        return new PagedTable(TasksApp.TableKey, TableColumns, rows, 0, rows.Length, Sends(new TasksSelect()), SelectedRowId: selected);
    }
}
