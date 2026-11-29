using DigitalBrain.Flows;
using DigitalBrain.Rules;
using IntoChat.OS.Modules.Apps.Flows;
using IntoChat.OS.Modules.Apps.Tasks;
using IntoChat.OS.UI;
using TaskStatus = IntoChat.OS.Modules.Apps.Tasks.TaskStatus;

namespace IntoChat.OS.Apps.Tasks;

/// <summary>
/// The Tasks board: a projection of the one task ledger (<see cref="ITasks"/>) and the live brain flows (<see cref="IFlows"/>).
/// Nothing here is stored; a change goes to the ledger and the board is projected again from what the ledger then holds.
/// </summary>
public sealed record TaskBoard(TaskWorkItem[] Items)
{
    public static readonly TaskBoard Empty = new([]);

    /// <summary>Projects ledger tasks first, then each live flow no task is bound to.</summary>
    public static TaskBoard Project(TaskRecord[] tasks, FlowView[] flows)
    {
        ArgumentNullException.ThrowIfNull(tasks);
        ArgumentNullException.ThrowIfNull(flows);
        var bound = tasks.Select(static t => t.FlowId).OfType<string>().ToHashSet(StringComparer.Ordinal);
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
            .. flows.Where(f => !bound.Contains(f.FlowId)).Select(static f => new TaskWorkItem(
                Id: f.FlowId,
                Title: f.Title,
                Stage: TasksWorkspaceState.StageForFlowStatus(f.Status),
                Owner: f.Owner,
                Description: f.Detail ?? string.Empty,
                Tag: ShortFlowType(f.Type),
                FlowId: f.FlowId)),
        ]);
    }

    /// <summary>The column each ledger status sits in. Every status has one, and a column never rewrites the status.</summary>
    public static string StageOf(TaskStatus status) => status switch
    {
        TaskStatus.Queued => "backlog",
        TaskStatus.InProgress => "in-progress",
        TaskStatus.NeedsYou or TaskStatus.Waiting => "review",
        TaskStatus.Completed or TaskStatus.Failed => "done",
        _ => throw new ArgumentOutOfRangeException(nameof(status), status, "Unknown task status."),
    };

    /// <summary>
    /// The status a move of <paramref name="item"/> to <paramref name="stage"/> asks the ledger for, or null when the card is already in
    /// that column: a NeedsYou card stays NeedsYou in Review and a Failed card stays Failed in Done.
    /// </summary>
    public static TaskStatus? StatusForMove(TaskWorkItem item, string stage)
    {
        ArgumentNullException.ThrowIfNull(item);
        var normalized = TasksWorkspaceState.NormalizeStage(stage);
        return string.Equals(item.Stage, normalized, StringComparison.Ordinal) ? null : StatusOfColumn(normalized);
    }

    /// <summary>The status a task takes when it is put into <paramref name="stage"/> from another column.</summary>
    public static TaskStatus StatusOfColumn(string? stage) => TasksWorkspaceState.NormalizeStage(stage) switch
    {
        "in-progress" => TaskStatus.InProgress,
        "review" => TaskStatus.Waiting,
        "done" => TaskStatus.Completed,
        _ => TaskStatus.Queued,
    };

    /// <summary>What a card's pill says: its ledger status where the column alone would hide it, otherwise the column.</summary>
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

    /// <summary>The flow a selection points at: a task's bound flow, otherwise the selected id itself.</summary>
    public string? FlowIdOf(string? selectedId) => Find(selectedId)?.FlowId ?? selectedId;

    public TaskWorkItem[] Visible(FlowQuery query, FlowView[] liveFlows)
    {
        ArgumentNullException.ThrowIfNull(query);
        var flowById = liveFlows.ToDictionary(f => f.FlowId, StringComparer.Ordinal);
        return Items.Where(t =>
        {
            if (query.Owner is { } owner && !string.Equals(t.Owner, owner, StringComparison.Ordinal))
            {
                return false;
            }

            if (query.Type is { } type)
            {
                if (t.FlowId is { } fid && flowById.TryGetValue(fid, out var fv))
                {
                    if (!string.Equals(fv.Type, type, StringComparison.Ordinal)) { return false; }
                }
                else if (!string.Equals(t.Tag, type, StringComparison.OrdinalIgnoreCase))
                {
                    return false;
                }
            }

            if (query.Status is { } status)
            {
                if (t.FlowId is { } fid && flowById.TryGetValue(fid, out var fv))
                {
                    if (fv.Status != status) { return false; }
                }
                else if (!string.Equals(t.Stage, TasksWorkspaceState.StageForFlowStatus(status), StringComparison.Ordinal))
                {
                    return false;
                }
            }

            return true;
        }).ToArray();
    }

    public BoardColumn[] Columns(FlowQuery query, FlowView[] liveFlows)
    {
        var visible = Visible(query, liveFlows);
        return
        [
            .. TasksWorkspaceState.StageIds.Select(stage => new BoardColumn(
                stage,
                TasksWorkspaceState.StageTitle(stage),
                [.. visible.Where(t => string.Equals(t.Stage, stage, StringComparison.Ordinal))])),
        ];
    }

    // ── Rules a board action is judged by before it reaches the ledger ──────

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
        "A flow card follows its flow; cancel or relate the flow instead of moving it.");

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

    private static string ShortFlowType(string type)
    {
        if (string.IsNullOrWhiteSpace(type)) { return "Flow"; }
        var dot = type.LastIndexOf('.');
        var raw = dot >= 0 && dot + 1 < type.Length ? type[(dot + 1)..] : type;
        return char.ToUpperInvariant(raw[0]) + raw[1..];
    }
}
