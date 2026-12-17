using DigitalBrain.Rules;
using IntoChat.OS.Modules.Apps.Tasks;
using IntoChat.OS.UI;
using TaskStatus = IntoChat.OS.Modules.Apps.Tasks.TaskStatus;

namespace IntoChat.OS.Apps.Tasks;

public sealed record TaskBoard(TaskWorkItem[] Items)
{
    public static readonly TaskBoard Empty = new([]);

    public static TaskBoard Project(TaskRecord[] tasks)
    {
        ArgumentNullException.ThrowIfNull(tasks);
        return new(
        [
            .. tasks.Select(static t => new TaskWorkItem(
                Id: t.TaskId,
                Title: t.Title,
                Stage: StageOf(t.Status),
                Owner: t.Owner,
                Description: string.IsNullOrWhiteSpace(t.Summary) ? t.Description : t.Summary,
                Tag: t.Tag,
                FlowId: t.FlowId,
                Status: t.Status)),
        ]);
    }

    public static string StageOf(TaskStatus status) => status switch
    {
        TaskStatus.Queued => "backlog",
        TaskStatus.InProgress => "in-progress",
        TaskStatus.NeedsYou or TaskStatus.Waiting => "review",
        TaskStatus.Completed or TaskStatus.Failed => "done",
        _ => throw new ArgumentOutOfRangeException(nameof(status), status, "Unknown task status."),
    };

    public static TaskStatus? StatusForMove(TaskWorkItem item, string stage)
    {
        ArgumentNullException.ThrowIfNull(item);
        var normalized = TasksWorkspaceState.NormalizeStage(stage);
        return string.Equals(item.Stage, normalized, StringComparison.Ordinal) ? null : StatusOfColumn(normalized);
    }

    public static TaskStatus StatusOfColumn(string? stage) => TasksWorkspaceState.NormalizeStage(stage) switch
    {
        "in-progress" => TaskStatus.InProgress,
        "review" => TaskStatus.Waiting,
        "done" => TaskStatus.Completed,
        _ => TaskStatus.Queued,
    };

    public static string StatusTitle(TaskWorkItem item)
    {
        ArgumentNullException.ThrowIfNull(item);
        return item.Status switch
        {
            TaskStatus.Failed => "Failed",
            TaskStatus.NeedsYou => "Needs you",
            _ => TasksWorkspaceState.StageTitle(item.Stage),
        };
    }

    public TaskWorkItem? Find(string? id) => id is { Length: > 0 }
        ? Items.FirstOrDefault(t => string.Equals(t.Id, id.Trim(), StringComparison.Ordinal))
        : null;

    public string? FlowIdOf(string? selectedId) => Find(selectedId)?.FlowId ?? selectedId;

    public TaskWorkItem[] Visible(TaskFilterQuery query)
    {
        ArgumentNullException.ThrowIfNull(query);
        return Items.Where(t =>
        {
            if (query.Owner is { } owner && !string.Equals(t.Owner, owner, StringComparison.Ordinal))
            {
                return false;
            }

            if (query.Type is { } type && !string.Equals(t.Tag, type, StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }

            if (query.Status is { } status && !string.Equals(t.Stage, TasksWorkspaceState.StageForFilterStatus(status), StringComparison.Ordinal))
            {
                return false;
            }

            return true;
        }).ToArray();
    }

    public BoardColumn[] Columns(TaskFilterQuery query)
    {
        var visible = Visible(query);
        return
        [
            .. TasksWorkspaceState.StageIds.Select(stage => new BoardColumn(
                stage,
                TasksWorkspaceState.StageTitle(stage),
                [.. visible.Where(t => string.Equals(t.Stage, stage, StringComparison.Ordinal))])),
        ];
    }


    public static Rule ValidStageColumn(string? stage) => Decision.Rule(
        "invalid_stage",
        stage,
        static s => TasksWorkspaceState.TryNormalizeStage(s) is null,
        "Stage column must be backlog, in-progress, review, or done.");

    public Rule TaskExists(string? taskId) => Decision.Rule(
        "task_not_found",
        Find(taskId),
        static found => found is null,
        "Select an existing task on the board.");

    public Rule IsLedgerTask(string? taskId) => Decision.Rule(
        "flow_card",
        Find(taskId),
        static found => found is { Status: null },
        "A flow card cannot be moved directly on the task board.");

    public Rule CanAdvance(string? selectedId) => Decision.Rule(
        "cannot_advance_task",
        Find(selectedId),
        static selected => selected is not { Status: not null } || string.Equals(selected.Stage, "done", StringComparison.Ordinal),
        static selected => selected is not { Status: not null } ? "Select a task to advance its stage." : "Selected task is already in Done.");

    public Rule CanComplete(string? selectedId) => Decision.Rule(
        "already_completed",
        Find(selectedId),
        static selected => selected is not { Status: not null } || string.Equals(selected.Stage, "done", StringComparison.Ordinal),
        static selected => selected switch
        {
            not { Status: not null } => "Select a task to mark Done.",
            { Status: TaskStatus.Failed } => "Selected task failed; move it back to Backlog to retry it.",
            _ => "Selected task is already Done.",
        });

    public Rule HasCompletedTasks() => Decision.Rule(
        "no_completed_tasks",
        Items,
        static items => !items.Any(static t => t.Status == TaskStatus.Completed),
        "There are no Done tasks to clear.");
}
