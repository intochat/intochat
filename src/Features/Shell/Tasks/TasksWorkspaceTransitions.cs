using DigitalBrain.Rules;
using IntoChat.OS.Modules.Apps.Tasks;
using IntoChat.OS.UI;
using TaskStatus = IntoChat.OS.Modules.Apps.Tasks.TaskStatus;

namespace IntoChat.OS.Apps.Tasks;

public sealed partial record TasksWorkspaceState
{
    public TasksWorkspaceState SelectTab([Sample("board", "table", "approvals", "list", "details")] string? tab)
    {
        var normalized = NormalizeTab(tab);
        return this with
        {
            ActiveTab = normalized,
            Status = $"Viewing {TabTitle(normalized)}",
        };
    }

    [IgnoreExplore]
    public TasksWorkspaceState SelectTaskOrFlow(string? id)
    {
        var trimmed = string.IsNullOrWhiteSpace(id) ? null : id.Trim();
        return this with
        {
            SelectedTaskId = trimmed,
            Source = null,
        };
    }

    [IgnoreExplore]
    public TasksWorkspaceState ApplyFilter(string? owner, TaskFilterStatus? status, string? type)
        => this with
        {
            Query = Query with
            {
                Owner = string.IsNullOrWhiteSpace(owner) ? null : owner.Trim(),
                Status = status,
                Type = string.IsNullOrWhiteSpace(type) ? null : type.Trim(),
            },
        };

    [IgnoreExplore]
    public TasksWorkspaceState SetRelateKind(string? kind)
        => Enum.TryParse<TaskRelationKind>(kind, ignoreCase: true, out var parsed)
            ? this with { RelateKind = parsed.ToString() }
            : this;

    [IgnoreExplore]
    public TasksWorkspaceState UpdateDraftField(string field, string? rawValue)
    {
        var value = rawValue ?? string.Empty;
        return this with
        {
            Draft = field switch
            {
                "title" => Draft with { Title = value },
                "description" => Draft with { Description = value },
                _ => Draft with { Lag = value },
            },
        };
    }

    [IgnoreExplore]
    public TasksWorkspaceState Started(string flowId, string title)
        => this with
        {
            SelectedTaskId = flowId,
            Source = null,
            Status = $"Started {title}",
            Draft = Draft with { Title = "", Description = "" },
        };

    [IgnoreExplore]
    public TasksWorkspaceState Added(TaskRecord created)
    {
        ArgumentNullException.ThrowIfNull(created);
        return this with
        {
            SelectedTaskId = created.TaskId,
            Source = null,
            Draft = Draft with { Title = "", Description = "" },
            Status = $"Added '{created.Title}' to {StageTitle(TaskBoard.StageOf(created.Status))}.",
        };
    }

    public TaskWorkItem[] LegacyTasksMissingFrom(TaskRecord[] ledger)
    {
        ArgumentNullException.ThrowIfNull(ledger);
        return
        [
            .. LegacyTasks.Where(item => item.FlowId is null
                && !string.IsNullOrWhiteSpace(item.Title)
                && !ledger.Any(t => string.Equals(t.Title, item.Title.Trim(), StringComparison.Ordinal)
                    && (string.Equals(t.Description, item.Description.Trim(), StringComparison.Ordinal)
                        || string.Equals(t.Summary, item.Description.Trim(), StringComparison.Ordinal)))),
        ];
    }

    [IgnoreExplore]
    public TasksWorkspaceState WithSource(string flowId, string? source)
        => this with { SelectedTaskId = flowId, Source = source };

    [IgnoreExplore]
    public TasksWorkspaceState WithStatus(string status)
        => this with { Status = status ?? string.Empty };

    [IgnoreExplore]
    public TasksWorkspaceState ApplyArrival(TasksNavArgs? args)
    {
        if (args is null)
        {
            return this;
        }

        var next = string.IsNullOrWhiteSpace(args.FlowId) ? this : SelectTaskOrFlow(args.FlowId);
        if (!string.IsNullOrWhiteSpace(args.ConfirmationId))
        {
            next = next with { FocusedConfirmationId = args.ConfirmationId.Trim() };
        }

        if (!string.IsNullOrWhiteSpace(args.DraftPreviewId))
        {
            next = next with { FocusedDraftPreviewId = args.DraftPreviewId.Trim() };
        }

        return ApplyArrivalTab(next, args);
    }

    private static TasksWorkspaceState ApplyArrivalTab(TasksWorkspaceState state, TasksNavArgs args)
    {
        if (!string.IsNullOrWhiteSpace(args.Tab))
        {
            return state.SelectTab(args.Tab);
        }

        return !string.IsNullOrWhiteSpace(args.ConfirmationId) || !string.IsNullOrWhiteSpace(args.DraftPreviewId)
            ? state.SelectTab("approvals")
            : state;
    }

    [IgnoreExplore]
    public TasksWorkspaceState ApplyOpen(string? input, string? flowId, string? view)
    {
        var next = !string.IsNullOrWhiteSpace(flowId)
            ? SelectTaskOrFlow(flowId)
            : ApplyOpenInput(this, input);

        return !string.IsNullOrWhiteSpace(view) ? next.SelectTab(view) : next;
    }

    private static TasksWorkspaceState ApplyOpenInput(TasksWorkspaceState state, string? input)
    {
        if (string.IsNullOrWhiteSpace(input))
        {
            return state;
        }

        var trimmed = input.Trim();
        var lower = trimmed.ToLowerInvariant();
        if (lower is "board" or "kanban" or "table" or "list" or "approvals" or "confirmations" or "details")
        {
            return state.SelectTab(lower);
        }

        if (trimmed.StartsWith("confirm:", StringComparison.OrdinalIgnoreCase)
            || trimmed.StartsWith("confirmation:", StringComparison.OrdinalIgnoreCase))
        {
            var id = trimmed[(trimmed.IndexOf(':', StringComparison.Ordinal) + 1)..].Trim();
            return (state with { FocusedConfirmationId = id.Length > 0 ? id : null }).SelectTab("approvals");
        }

        if (trimmed.StartsWith("draft:", StringComparison.OrdinalIgnoreCase))
        {
            var id = trimmed["draft:".Length..].Trim();
            return (state with { FocusedDraftPreviewId = id.Length > 0 ? id : null }).SelectTab("approvals");
        }

        return state.SelectTaskOrFlow(trimmed);
    }

    public static string NormalizeTab(string? tab) => (tab ?? "board").Trim().ToLowerInvariant() switch
    {
        "table" => "table",
        "list" => "list",
        "approvals" or "approval" or "confirmations" => "approvals",
        "details" or "detail" or "workflow" or "timeline" or "inspector" => "details",
        _ => "board",
    };

    public static string UiTabId(string? tab) => NormalizeTab(tab) switch
    {
        "table" or "list" => "table",
        "approvals" or "details" => "approvals",
        _ => "board",
    };

    public static string TabTitle(string tab) => NormalizeTab(tab) switch
    {
        "table" or "list" => "Task Table",
        "approvals" => "Approvals & Triage Drafts",
        "details" => "Workflow & Details",
        _ => "Kanban Board",
    };

    public static string? TryNormalizeStage(string? stage) => stage?.Trim().ToLowerInvariant() switch
    {
        "backlog" or "todo" or "pending" or "blocked" => "backlog",
        "in-progress" or "in_progress" or "inprogress" or "active" or "running" => "in-progress",
        "review" or "waiting" or "qa" or "verify" => "review",
        "done" or "completed" or "complete" or "closed" => "done",
        _ => null,
    };

    public static string NormalizeStage(string? stage) => TryNormalizeStage(stage) ?? "backlog";

    public static string NextStageOf(string stage) => NormalizeStage(stage) switch
    {
        "backlog" => "in-progress",
        "in-progress" => "review",
        _ => "done",
    };

    public static string StageTitle(string stage) => NormalizeStage(stage) switch
    {
        "in-progress" => "In Progress",
        "review" => "Review",
        "done" => "Done",
        _ => "Backlog",
    };

    public static string StageForFilterStatus(TaskFilterStatus status) => status switch
    {
        TaskFilterStatus.Running => "in-progress",
        TaskFilterStatus.Waiting => "review",
        TaskFilterStatus.Completed or TaskFilterStatus.Failed or TaskFilterStatus.Cancelled => "done",
        _ => "backlog",
    };
}
