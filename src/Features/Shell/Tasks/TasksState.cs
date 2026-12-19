using System.Text.Json.Serialization;
using DigitalBrain.Confirmation;
using DigitalBrain.Rules;
using IntoChat.OS.Modules.Apps.Approvals;
using IntoChat.OS.Modules.Apps.Tasks;
using IntoChat.OS.UI;
using TaskStatus = IntoChat.OS.Modules.Apps.Tasks.TaskStatus;

namespace IntoChat.OS.Apps.Tasks;

public enum TaskFilterStatus
{
    Running = 0,
    Waiting = 1,
    Completed = 2,
    Failed = 3,
    Cancelled = 4,
}

public enum TaskRelationKind
{
    BlockedBy = 0,
    Follows = 1,
}

public sealed record TaskFilterQuery(
    string? Owner = null,
    TaskFilterStatus? Status = null,
    string? Type = null);

public sealed record TaskWorkItem(
    string Id,
    string Title,
    string Stage,
    string Owner = "owner",
    string Description = "",
    string Tag = "Task",
    string? FlowId = null,
    TaskStatus? Status = null)
{
    public TaskWorkItem() : this("task-1", "Task", "backlog") { }
}

public sealed record TasksDraft(string Title = "", string Description = "", string Lag = "");

public sealed record BoardColumn(string Id, string Title, TaskWorkItem[] Items);

public sealed record EscalatedIssueLink(
    string PreviewId,
    string Repository,
    int IssueNumber,
    string FlowId,
    string Title)
{
    public EscalatedIssueLink() : this("", "os", 0, "", "") { }
}

public sealed partial record TasksWorkspaceState(
    string ActiveTab,
    TaskFilterQuery Query,
    string? SelectedTaskId)
{
    public static readonly string[] StageIds = ["backlog", "in-progress", "review", "done"];

    public static readonly string[] TabIds = ["board", "table", "approvals", "list", "details"];

    public TasksWorkspaceState() : this(
        ActiveTab: "board",
        Query: new TaskFilterQuery(),
        SelectedTaskId: null)
    {
    }

    public string Status { get; init; } = "Ready · Plan, move, and advance tasks across Backlog, In Progress, Review, and Done.";

    public string RelateKind { get; init; } = "BlockedBy";

    public string? Source { get; init; }

    public TasksDraft Draft { get; init; } = new();

    public string? FocusedConfirmationId { get; init; }

    public string? FocusedDraftPreviewId { get; init; }

    public EscalatedIssueLink[] EscalatedIssues { get; init; } = [];

    [JsonPropertyName("tasks")]
    public TaskWorkItem[] LegacyTasks { get; init; } = [];

    public bool LegacyTasksImported { get; init; }

    [JsonIgnore]
    public TaskBoard ProjectedBoard { get; init; } = TaskBoard.Empty;

    [JsonIgnore]
    public Approval[] ProjectedApprovals { get; init; } = [];

    [JsonIgnore]
    public ConfirmationRequested[] ProjectedConfirmations { get; init; } = [];

    [JsonIgnore]
    public string View => ActiveTab;

    [JsonIgnore]
    public string? Selected => SelectedTaskId;

    [JsonIgnore]
    public bool HasUnsavedDraft => !string.IsNullOrWhiteSpace(Draft.Title) || !string.IsNullOrWhiteSpace(Draft.Description);

    [Invariant("ActiveTab is always a valid Tasks studio tab."), JsonIgnore]
    public bool ValidActiveTab => TabIds.Contains(ActiveTab, StringComparer.Ordinal);

    [Invariant("RelateKind is always a valid TaskRelationKind."), JsonIgnore]
    public bool ValidRelateKind => Enum.TryParse<TaskRelationKind>(RelateKind, ignoreCase: false, out _);

    public Rule CanDepart(bool force = false) => Decision.Rule(
        "unsaved_task_draft",
        (HasUnsavedDraft, force),
        static x => x.HasUnsavedDraft && !x.force,
        "Finish or clear the unsaved task draft before leaving Tasks.");
}
