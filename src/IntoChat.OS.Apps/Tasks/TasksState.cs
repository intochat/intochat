using System.Globalization;
using System.Text.Json.Serialization;
using DigitalBrain.Flows;
using DigitalBrain.Rules;
using IntoChat.OS.Modules.Apps.Flows;
using IntoChat.OS.Modules.Apps.Tasks;
using IntoChat.OS.UI;
using TaskStatus = IntoChat.OS.Modules.Apps.Tasks.TaskStatus;

namespace IntoChat.OS.Apps.Tasks;

/// <summary>
/// One card on the Tasks board, table and lifecycle stepper: a ledger task (<see cref="Status"/> set) or a projected brain flow
/// (<see cref="Status"/> null). It is also the shape of the legacy <see cref="TasksWorkspaceState.LegacyTasks"/> entries.
/// </summary>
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


/// <summary>
/// Draft fields folded from the quick task form and relation lag input.
/// </summary>
public sealed record TasksDraft(string Title = "", string Description = "", string Lag = "");

/// <summary>
/// One projected dependency bar on the workflow timeline.
/// </summary>
public sealed record TimelineBar(string FlowId, string Title, DateTimeOffset Start, DateTimeOffset End);

/// <summary>
/// One Kanban column and the ordered items assigned to it.
/// </summary>
public sealed record BoardColumn(string Id, string Title, TaskWorkItem[] Items);

/// <summary>
/// Tracks a GitHub issue escalated from <see cref="TasksApp"/> into an <c>Engineer</c> studio run.
/// </summary>
public sealed record EscalatedIssueLink(
    string PreviewId,
    string Repository,
    int IssueNumber,
    string FlowId,
    string Title)
{
    public EscalatedIssueLink() : this("", "os", 0, "", "") { }
}


/// <summary>
/// Immutable view state of <see cref="TasksApp"/> (<c>app.tasks</c>): tab, filter, selection, draft and status line. Tasks themselves
/// live only in <see cref="ITasks"/>; the board is projected from it (<see cref="TaskBoard"/>).
/// </summary>
public sealed record TasksWorkspaceState(
    string ActiveTab,
    FlowQuery Query,
    string? SelectedTaskId)
{
    public const int MaxEscalatedIssues = 16;

    public static readonly string[] StageIds = ["backlog", "in-progress", "review", "done"];

    public static readonly string[] TabIds = ["board", "table", "approvals", "list", "details"];

    private static readonly TimeSpan MaxProjection = TimeSpan.FromDays(30);

    public TasksWorkspaceState() : this(
        ActiveTab: "board",
        Query: new FlowQuery(),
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

    /// <summary>
    /// Legacy: the task list this app kept beside <see cref="ITasks"/> before the ledger became the one home of tasks. It is read once
    /// by <see cref="TasksApp"/>'s import and never written; see OWED.md.
    /// </summary>
    [JsonPropertyName("tasks")]
    public TaskWorkItem[] LegacyTasks { get; init; } = [];

    /// <summary>Set once <see cref="LegacyTasks"/> has been copied into <see cref="ITasks"/>.</summary>
    public bool LegacyTasksImported { get; init; }

    [JsonIgnore]
    public string View => ActiveTab;

    [JsonIgnore]
    public string? Selected => SelectedTaskId;

    [JsonIgnore]
    public bool HasUnsavedDraft => !string.IsNullOrWhiteSpace(Draft.Title) || !string.IsNullOrWhiteSpace(Draft.Description);

    // ── Domain Invariants ────────────────────────────────────────────────────

    [Invariant("ActiveTab is always a valid Tasks studio tab."), JsonIgnore]
    public bool ValidActiveTab => TabIds.Contains(ActiveTab, StringComparer.Ordinal);

    [Invariant("RelateKind is always a valid RelationKind."), JsonIgnore]
    public bool ValidRelateKind => Enum.TryParse<RelationKind>(RelateKind, ignoreCase: false, out _);

    // ── Declarative Domain Rules ─────────────────────────────────────────────

    public Rule CanDepart(bool force = false) => Decision.Rule(
        "unsaved_task_draft",
        (HasUnsavedDraft, force),
        static x => x.HasUnsavedDraft && !x.force,
        "Finish or clear the unsaved task draft before leaving Tasks.");

    // ── Aggregate Commands & Transitions ─────────────────────────────────────

    public TasksWorkspaceState SelectTab([Sample("board", "table", "approvals", "list", "details")] string? tab)
    {
        var normalized = NormalizeTab(tab);
        return this with
        {
            ActiveTab = normalized,
            Status = $"Viewing {TabTitle(normalized)}",
        };
    }

    // ── Screen & Live-Flow Helpers ───────────────────────────────────────────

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
    public TasksWorkspaceState ApplyFilter(string? owner, FlowStatus? status, string? type)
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
        => Enum.TryParse<RelationKind>(kind, ignoreCase: true, out var parsed)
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

    /// <summary>
    /// The <see cref="LegacyTasks"/> the ledger does not hold yet: tasks of this app's own (no flow), whose title and text no ledger
    /// task carries. Projected flows and copies of ledger tasks are skipped, so running the import again adds nothing.
    /// </summary>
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
    public string? FindEscalatedFlowId(string? previewId, string? repository, int issueNumber)
    {
        if (!string.IsNullOrWhiteSpace(previewId)
            && EscalatedIssues.FirstOrDefault(e => string.Equals(e.PreviewId, previewId.Trim(), StringComparison.Ordinal)) is { } byPreview)
        {
            return byPreview.FlowId;
        }

        if (issueNumber > 0
            && EscalatedIssues.FirstOrDefault(e =>
                e.IssueNumber == issueNumber
                && (string.IsNullOrWhiteSpace(repository) || string.Equals(e.Repository, repository.Trim(), StringComparison.OrdinalIgnoreCase))) is { } byIssue)
        {
            return byIssue.FlowId;
        }

        return null;
    }

    [IgnoreExplore]
    public TasksWorkspaceState RecordEscalatedIssue(
        string previewId,
        string repository,
        int issueNumber,
        string flowId,
        string title)
    {
        var started = Started(flowId, title);
        var normalizedPreview = string.IsNullOrWhiteSpace(previewId)
            ? string.Create(CultureInfo.InvariantCulture, $"issue-{issueNumber}")
            : previewId.Trim();
        var normalizedRepo = string.IsNullOrWhiteSpace(repository) ? "os" : repository.Trim();
        var retained = EscalatedIssues
            .Where(e => !string.Equals(e.PreviewId, normalizedPreview, StringComparison.Ordinal)
                && !(e.IssueNumber == issueNumber && string.Equals(e.Repository, normalizedRepo, StringComparison.OrdinalIgnoreCase)))
            .ToArray();
        var link = new EscalatedIssueLink(normalizedPreview, normalizedRepo, issueNumber, flowId, title);
        var nextLinks = retained.Append(link).TakeLast(MaxEscalatedIssues).ToArray();
        var nextFocused = string.Equals(started.FocusedDraftPreviewId, normalizedPreview, StringComparison.Ordinal)
            ? null
            : started.FocusedDraftPreviewId;

        return started with
        {
            EscalatedIssues = nextLinks,
            FocusedDraftPreviewId = nextFocused,
            Status = string.Create(CultureInfo.InvariantCulture, $"Escalated {normalizedRepo} #{issueNumber} to Engineer Studio ({flowId})."),
        };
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

        var next = this;
        if (!string.IsNullOrWhiteSpace(args.FlowId))
        {
            next = next.SelectTaskOrFlow(args.FlowId);
        }

        if (!string.IsNullOrWhiteSpace(args.ConfirmationId))
        {
            next = next with { FocusedConfirmationId = args.ConfirmationId.Trim() };
        }

        if (!string.IsNullOrWhiteSpace(args.DraftPreviewId))
        {
            next = next with { FocusedDraftPreviewId = args.DraftPreviewId.Trim() };
        }

        if (!string.IsNullOrWhiteSpace(args.Tab))
        {
            next = next.SelectTab(args.Tab);
        }
        else if (!string.IsNullOrWhiteSpace(args.ConfirmationId) || !string.IsNullOrWhiteSpace(args.DraftPreviewId))
        {
            next = next.SelectTab("approvals");
        }

        return next;
    }

    [IgnoreExplore]
    public TasksWorkspaceState ApplyOpen(string? input, string? flowId, string? view)
    {
        var next = this;
        if (!string.IsNullOrWhiteSpace(flowId))
        {
            next = next.SelectTaskOrFlow(flowId);
        }
        else if (!string.IsNullOrWhiteSpace(input))
        {
            var trimmed = input.Trim();
            var lower = trimmed.ToLowerInvariant();
            if (lower is "board" or "kanban" or "table" or "list" or "approvals" or "confirmations" or "details")
            {
                next = next.SelectTab(lower);
            }
            else if (trimmed.StartsWith("confirm:", StringComparison.OrdinalIgnoreCase)
                || trimmed.StartsWith("confirmation:", StringComparison.OrdinalIgnoreCase))
            {
                var id = trimmed[(trimmed.IndexOf(':', StringComparison.Ordinal) + 1)..].Trim();
                next = (next with { FocusedConfirmationId = id.Length > 0 ? id : null }).SelectTab("approvals");
            }
            else if (trimmed.StartsWith("draft:", StringComparison.OrdinalIgnoreCase))
            {
                var id = trimmed["draft:".Length..].Trim();
                next = (next with { FocusedDraftPreviewId = id.Length > 0 ? id : null }).SelectTab("approvals");
            }
            else
            {
                next = next.SelectTaskOrFlow(trimmed);
            }
        }

        if (!string.IsNullOrWhiteSpace(view))
        {
            next = next.SelectTab(view);
        }

        return next;
    }

    // ── Normalization & Projection Utilities ─────────────────────────────────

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

    public static string StageForFlowStatus(FlowStatus status) => status switch
    {
        FlowStatus.Running => "in-progress",
        FlowStatus.Waiting => "review",
        FlowStatus.Completed or FlowStatus.Failed or FlowStatus.Cancelled => "done",
        _ => "backlog",
    };

    public static TimeSpan? ParseLag(string? text)
    {
        var value = text?.Trim().TrimEnd('d', 'D');
        return double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out var days) && days >= 0
            ? TimeSpan.FromDays(days)
            : null;
    }

    public static TimelineBar[] Bars(FlowView[] flows, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(flows);
        var byId = flows.ToDictionary(f => f.FlowId, StringComparer.Ordinal);
        var laid = new Dictionary<string, TimelineBar>(StringComparer.Ordinal);
        var laying = new HashSet<string>(StringComparer.Ordinal);

        TimelineBar Lay(FlowView flow)
        {
            if (laid.TryGetValue(flow.FlowId, out var done)) { return done; }
            laying.Add(flow.FlowId);
            var start = flow.Started;
            var end = flow.Ended ?? Projected(flow, now);
            foreach (var follows in flow.Relations.Where(r => r.Kind == RelationKind.Follows))
            {
                if (!byId.TryGetValue(follows.TargetFlowId, out var target) || laying.Contains(target.FlowId)) { continue; }
                var after = Lay(target).End + (follows.Lag ?? TimeSpan.Zero);
                if (after > start)
                {
                    end += after - start;
                    start = after;
                }
            }

            laying.Remove(flow.FlowId);
            return laid[flow.FlowId] = new TimelineBar(flow.FlowId, flow.Title, start, end);
        }

        return [.. flows.Select(Lay)];
    }

    public static string FirstLines(string text, int count)
    {
        ArgumentNullException.ThrowIfNull(text);
        var lines = text.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        return lines.Length <= count
            ? string.Join('\n', lines)
            : string.Join('\n', lines.Take(count)) + string.Create(CultureInfo.InvariantCulture, $"\n(+{lines.Length - count} more)");
    }

    private static DateTimeOffset Projected(FlowView flow, DateTimeOffset now)
    {
        var elapsed = now > flow.Started ? now - flow.Started : TimeSpan.Zero;
        var span = TimeSpan.FromTicks((long)Math.Min(MaxProjection.Ticks, 2 * elapsed.Ticks / Math.Max(flow.Fraction, 0.05)));
        return flow.Started + span;
    }
}
