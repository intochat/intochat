/*
# Tasks
Role: Default
Shipped: true
Operations: open, view, filter, select, new, cancel, relate-kind, relate, show-source, ask-ino, move, advance, complete, clear-done, approve-issue-draft, dismiss-issue-draft, escalate-issue

Workspace task planning (`app.tasks`) built on `AggregateScreen<TasksWorkspaceState>`
and `control.*` children (`IKanbanControl`, `IStepperControl`, `ITabStripControl`, `IQueryTableControl`).
*/
using System.Globalization;
using System.Text.RegularExpressions;
using DigitalBrain.Confirmation;
using DigitalBrain.Rules;
using DigitalBrain.UI;
using IntoChat.OS.Host.Visuals;
using IntoChat.OS.Modules.Apps;
using IntoChat.OS.Modules.Apps.Approvals;
using IntoChat.OS.Modules.UI.Controls;
using IntoChat.OS.UI;
using static IntoChat.OS.UI.Kit;
using TaskStatus = IntoChat.OS.Modules.Apps.Tasks.TaskStatus;

namespace IntoChat.OS.Apps.Tasks;

internal static partial class TasksScreenView
{
    // ── Declarative View Composition (AppShellNode + control children) ───────

    internal sealed record TasksChildren(
        Func<string, TabStripProps, Node> Tabs,
        Func<string, KanbanProps, Node> Kanban,
        Func<string, StepperProps, Node> Stepper,
        Func<string, QueryTableProps, Node> Table);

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

    private static TabStripProps TabsOf(TasksWorkspaceState state) => new(
        [new("board", "Board"), new("table", "Table"), new("approvals", "Approvals")],
        AutomationName: "Tasks views",
        SelectedId: TasksWorkspaceState.UiTabId(state.ActiveTab));

    private static KanbanProps BoardOf(TasksWorkspaceState state, TaskWorkItem[] visible)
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

    private static StepperProps LifecycleOf(TaskWorkItem? selected)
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

    private static QueryTableProps TableOf(TasksWorkspaceState state, TaskWorkItem[] visible)
    {
        QueryTableRow[] rows =
        [
            .. visible.Select(t => new QueryTableRow(t.Id, [t.Id, t.Title, TasksWorkspaceState.StageTitle(t.Stage), ActorDisplay.Name(t.Owner), t.Tag])),
        ];
        var selected = rows.Any(r => string.Equals(r.Id, state.SelectedTaskId, StringComparison.Ordinal)) ? state.SelectedTaskId : null;
        return new QueryTableProps("Tasks", TableColumns, Rows: rows, SelectedRowId: selected);
    }

    internal static Node RenderRootCore(
        TasksChildren controls,
        TasksWorkspaceState state,
        TaskBoard board,
        Rejected? lastRejection,
        Approval[] approvals,
        ConfirmationRequested[] confirmations,
        string transition = "")
    {
        var visible = board.Visible(state.Query);
        var activeTab = TasksWorkspaceState.NormalizeTab(state.ActiveTab);

        var toolbar = RenderTopBar(controls, state, board, approvals);
        var sidebar = RenderSidebar(state, visible, approvals);
        var hasSelection = state.SelectedTaskId is { Length: > 0 };
        Node? inspector = hasSelection || confirmations.Length > 0 || approvals.Length > 0
            ? RenderRightInspector(controls, state, board, approvals, confirmations)
            : null;

        var body = activeTab switch
        {
            "table" or "list" => RenderFullBleedStage(controls.Table(TasksApp.TableKey, TableOf(state, visible)), lastRejection),
            "approvals" or "details" => RenderApprovalsAndDetailsTab(state, board, lastRejection, approvals, confirmations),
            _ => RenderFullBleedStage(controls.Kanban(TasksApp.KanbanKey, BoardOf(state, visible)), lastRejection),
        };

        return BindOwner(
            AppShell(
                key: "tasks-shell",
                sidebar: sidebar,
                body: body,
                toolbar: toolbar,
                inspector: inspector,
                automationName: "Tasks Studio",
                transition: transition),
            TasksApp.AppOwner);
    }

    private static Node RenderTopBar(
        TasksChildren controls,
        TasksWorkspaceState state,
        TaskBoard board,
        Approval[] approvals)
    {
        var isAllFilter = state.Query.Status is null && string.IsNullOrWhiteSpace(state.Query.Owner);
        var isRunningFilter = state.Query.Status == TaskFilterStatus.Running;
        var isWaitingFilter = state.Query.Status == TaskFilterStatus.Waiting;
        var isInoOwner = string.Equals(state.Query.Owner, "ino", StringComparison.Ordinal);
        var pendingGates = approvals.Length;

        List<Node?> items =
        [
            controls.Tabs(TasksApp.TabsKey, TabsOf(state)),
            OverflowSafeActionRow(
            [
                (isAllFilter ? PrimaryButton("All") : GhostButton("All"))
                    .Key("tasks:filter:all")
                    .Small()
                    .Style(OsMixStyles.FilterPill(isAllFilter))
                    .Sends(new TasksFilter())
                    .ToNode(),
                (isRunningFilter ? PrimaryButton("Active") : GhostButton("Active"))
                    .Key("tasks:filter:running")
                    .Small()
                    .Style(OsMixStyles.FilterPill(isRunningFilter))
                    .Sends(new TasksToggleStatusFilter("Running"))
                    .ToNode(),
                (isWaitingFilter ? PrimaryButton("Review") : GhostButton("Review"))
                    .Key("tasks:filter:waiting")
                    .Small()
                    .Style(OsMixStyles.FilterPill(isWaitingFilter))
                    .Sends(new TasksToggleStatusFilter("Waiting"))
                    .ToNode(),
                (isInoOwner ? PrimaryButton("@Ino's") : GhostButton("@Ino's"))
                    .Key("tasks:filter:ino")
                    .Small()
                    .Style(OsMixStyles.FilterPill(isInoOwner))
                    .Sends(new TasksToggleOwnerFilter("ino"))
                    .ToNode(),
            ], maxVisible: 4, overflowLabel: "Filters", automationName: "Task filters"),
            pendingGates > 0
                ? StatusPill(StatusKind.NeedsYou, string.Create(CultureInfo.InvariantCulture, $"{pendingGates} Gate(s)"))
                : null,
            FlexSpacer(),
            OverflowSafeActionRow(
            [
                PrimaryButton("New Task", Icons.Plus)
                    .Key("tasks:add")
                    .Small()
                    .Shortcut("⌘N")
                    .Style(s => s.Elevation(UiElevation.Raised).Motion(UiMotion.Spring))
                    .Sends(new TasksAddTask())
                    .ToNode(),
                LinkButton("Ask @Ino", Icons.Sparkles)
                    .Key("tasks:open-ino")
                    .Small()
                    .AutomationName("Ask @Ino")
                    .WithIntent(IntentKind.OpenWindow, AppSignals.OpenApp("ino", board.FlowIdOf(state.SelectedTaskId)).Arg)
                    .ToNode(),
            ], maxVisible: 2, overflowLabel: "More", automationName: "Task actions"),
        ];

        return HStack(Space.Xs, [.. items]);
    }

    private static Node RenderFullBleedStage(Node stageNeuron, Rejected? lastRejection)
    {
        if (lastRejection is not null)
        {
            return new Column(
            [
                ErrorBoundaryCard(
                    "That change was not allowed",
                    string.Join(" ", lastRejection.Messages),
                    detail: $"Operation: {lastRejection.Operation} · Rule(s): {string.Join(", ", lastRejection.Rules)}",
                    automationName: "Task rule rejection"),
                stageNeuron,
            ])
            {
                Gap = Space.Xs,
                Extents = [0, 1.0],
            };
        }

        return new Column([stageNeuron])
        {
            Gap = 0,
            Extents = [1.0],
        };
    }

    private static Node RenderSidebar(
        TasksWorkspaceState state,
        TaskWorkItem[] visible,
        Approval[] approvals)
    {
        var start = new TasksNew(state.Draft.Title, state.Draft.Description);
        var statusLine = approvals.Length == 0
            ? state.Status
            : string.Create(CultureInfo.InvariantCulture, $"{state.Status} · {approvals.Length} pending approval(s)");
        var activeCount = visible.Count(static t => string.Equals(t.Stage, "in-progress", StringComparison.Ordinal));
        var doneCount = visible.Count(static t => string.Equals(t.Stage, "done", StringComparison.Ordinal));

        List<Node?> children =
        [
            Grid(2, Space.Xs)[
                MetricTile("tasks-visible-kpi", "tasks", "Visible", $"{visible.Length}", delta: $"{activeCount} active", deltaTone: activeCount > 0 ? "accent" : "neutral"),
                MetricTile("tasks-done-kpi", "tasks", "Done", $"{doneCount}", delta: $"{approvals.Length} gate(s)", deltaTone: approvals.Length > 0 ? "working" : "done")
            ],
            SectionHeader("Quick Task", string.Create(CultureInfo.InvariantCulture, $"{visible.Length} visible")),
            TextField(TasksApp.FieldKey("title"), "Title").Key("title").Value(state.Draft.Title)
                .SendsOnChange(new TasksEditDraft("title")),
            TextField(TasksApp.FieldKey("description"), "Description").Key("description").Value(state.Draft.Description)
                .SendsOnChange(new TasksEditDraft("description")),
            PrimaryButton("Start", Icons.Plus).Key("start").Small().Sends(start),
            MutedText(statusLine),
        ];

        if (visible.Length == 0)
        {
            children.Add(Lottie(MotionAssets.EmptyBrain, width: 40, height: 40, fallbackIcon: Icons.LayoutGrid, automationName: "No visible tasks"));
            children.Add(Empty("No matching tasks", "Clear filters or add a new task above."));
        }

        return VStack(Space.Sm, [.. children]);
    }

    private static Node RenderRightInspector(
        TasksChildren controls,
        TasksWorkspaceState state,
        TaskBoard board,
        Approval[] approvals,
        ConfirmationRequested[] confirmations)
    {
        var selectedTask = board.Find(state.SelectedTaskId);

        List<Node?> children =
        [
            VStack(Space.Xs)[
                SectionHeader("Inspector"),
                MutedText(selectedTask?.Title ?? "Select a task")
            ],
            controls.Stepper(TasksApp.StepperKey, LifecycleOf(selectedTask)),
            OverflowSafeActionRow(
            [
                Button("Advance", "arrow-right")
                    .Key("tasks:advance")
                    .Small()
                    .Guard(board.CanAdvance(state.SelectedTaskId))
                    .Sends(new TasksAdvance())
                    .ToNode(),
                Button("Complete", "circle-check")
                    .Key("tasks:complete")
                    .Small()
                    .Guard(board.CanComplete(state.SelectedTaskId))
                    .Sends(new TasksComplete())
                    .ToNode(),
                GhostButton("Clear Done", "trash")
                    .Key("tasks:clear-done")
                    .Small()
                    .Guard(board.HasCompletedTasks())
                    .Sends(new TasksClearDone())
                    .ToNode(),
            ], maxVisible: 3, automationName: "Task lifecycle actions"),
        ];

        if (selectedTask is not null)
        {
            children.Add(HStack(Space.Xs)[
                StatusPill(CardStatusKind(selectedTask), TaskBoard.StatusTitle(selectedTask)),
                StatusPill(StatusKind.Idle, ActorDisplay.Name(selectedTask.Owner)),
                StatusPill(StatusKind.Idle, selectedTask.Tag)
            ]);
            if (!string.IsNullOrWhiteSpace(selectedTask.Description))
            {
                children.Add(MutedText(selectedTask.Description));
            }
        }

        if (state.Source is { Length: > 0 } src)
        {
            children.Add(CodeFeatureBlock("Unit Source", src, language: "csharp", maxHeight: 220));
        }

        children.Add(VStack(Space.Xs)[
            SectionHeader("Needs your OK"),
            MutedText("Changes that wait for you to confirm")
        ]);
        if (confirmations.Length > 0 || approvals.Length > 0)
        {
            children.AddRange(BuildApprovalGateCards("inspector", approvals, confirmations, state.FocusedConfirmationId, includeBadges: true));
        }
        else
        {
            children.Add(MutedText("Nothing waiting for you."));
        }

        return VStack(Space.Sm, [.. children]);
    }

    private static Node RenderApprovalsAndDetailsTab(
        TasksWorkspaceState state,
        TaskBoard board,
        Rejected? lastRejection,
        Approval[] approvals,
        ConfirmationRequested[] confirmations)
    {
        List<Node?> sections = [];

        if (lastRejection is not null)
        {
            sections.Add(ErrorBoundaryCard(
                "That change was not allowed",
                string.Join(" ", lastRejection.Messages),
                detail: $"Operation: {lastRejection.Operation} · Rule(s): {string.Join(", ", lastRejection.Rules)}",
                automationName: "Approval rule rejection"));
        }

        var items = board.Items;
        sections.Add(Grid(3, Space.Sm)[
            MetricTile("tasks-tab-total", "tasks", "Total Tasks", $"{items.Length}", delta: $"{items.Count(static t => t.Stage == "in-progress")} in progress", deltaTone: "accent"),
            MetricTile("tasks-tab-gates", "tasks", "Waiting Approvals", $"{approvals.Length + confirmations.Length}", delta: "Person-only sign-off", deltaTone: approvals.Length + confirmations.Length > 0 ? "working" : "done"),
            MetricTile("tasks-tab-done", "tasks", "Completed", $"{items.Count(static t => t.Stage == "done")}", delta: "Ready to archive", deltaTone: "done")
        ]);

        sections.Add(Banner(
            "Only you can confirm these",
            "Pull request approvals and new capabilities wait here until you, signed in, say yes.",
            tone: "neutral"));

        if (confirmations.Length > 0 || approvals.Length > 0)
        {
            var gateCards = BuildApprovalGateCards("tab", approvals, confirmations, focusedConfirmationId: null, includeBadges: false);
            sections.Add(Surface(SurfaceKind.Elevated, "Pending Confirmations", string.Create(CultureInfo.InvariantCulture, $"{gateCards.Count} item(s)"))
                .Style(OsMixStyles.Surface(SurfaceKind.Elevated))[
                VStack(Space.Sm, [.. gateCards])
            ]);
        }

        if (board.Find(state.SelectedTaskId) is { } selected)
        {
            List<Node?> detailNodes =
            [
                HStack(Space.Sm)[
                    StatusPill(CardStatusKind(selected), TaskBoard.StatusTitle(selected)),
                    StatusPill(StatusKind.Idle, $"Owner: {selected.Owner}"),
                    StatusPill(StatusKind.Idle, $"Kind: {selected.Tag}")
                ],
                !string.IsNullOrWhiteSpace(selected.Description)
                    ? Text(selected.Description)
                    : MutedText("No additional task description recorded."),
            ];

            if (state.Source is { Length: > 0 } src)
            {
                detailNodes.Add(CodeFeatureBlock("Deployed / Staged Unit Source", src, language: "csharp", maxHeight: 260));
            }

            sections.Add(Surface(SurfaceKind.Elevated, $"Task Details · {selected.Title}", $"ID: {selected.Id}")
                .Style(OsMixStyles.Surface(SurfaceKind.Elevated))[
                VStack(Space.Sm, [.. detailNodes])
            ]);
        }
        else
        {
            sections.Add(VStack(Space.Sm)[
                Lottie(MotionAssets.EmptyBrain, width: 48, height: 48, fallbackIcon: Icons.LayoutGrid, automationName: "No task selected"),
                Empty(
                    "No task selected.",
                    "Select any card on the Kanban board or row in the table to inspect its details.")
            ]);
        }

        return VStack(Space.Md, [.. sections]);
    }

    private static List<Node?> BuildApprovalGateCards(
        string prefix,
        Approval[] approvals,
        ConfirmationRequested[] confirmations,
        string? focusedConfirmationId,
        bool includeBadges)
    {
        List<Node?> cards = [];
        var coveredPlans = new HashSet<string>(StringComparer.Ordinal);
        foreach (var conf in confirmations)
        {
            coveredPlans.Add(conf.PlanId);
            var sha = ExtractBoundSha(conf.PlanId, conf.Plan.TargetLabel, conf.Plan.Body);
            if (includeBadges)
            {
                var shaBadge = sha is not null ? $"SHA {sha[..Math.Min(8, sha.Length)]}" : "Person Gate";
                var isFocused = string.Equals(focusedConfirmationId, conf.PlanId, StringComparison.Ordinal);
                cards.Add(HStack(Space.Xs)[
                    StatusPill(isFocused ? StatusKind.Working : StatusKind.NeedsYou, shaBadge),
                    MutedText(conf.Plan.RequiresPerson ? "Only you can confirm this" : conf.Plan.Title)
                ]);
            }

            cards.Add(MakeApprovalCard($"{prefix}:confirm:{conf.PlanId}", conf.PlanId, conf.Plan.TargetLabel, conf.Plan.Title, conf.Plan.Body, sha));
        }

        foreach (var apprv in approvals.Where(a => !coveredPlans.Contains(a.PlanId)))
        {
            cards.Add(MakeApprovalCard($"{prefix}:approval:{apprv.PlanId}", apprv.PlanId, apprv.Subject, apprv.Title, apprv.Detail, ExtractBoundSha(apprv.PlanId, apprv.Subject, apprv.Detail)));
        }

        return cards;
    }

    private static ApprovalCardNode MakeApprovalCard(string key, string planId, string? targetLabel, string title, string body, string? sha)
    {
        var visual = VisualCatalog.ForApproval(targetLabel);
        return new ApprovalCardNode(key, planId, title, body, sha is not null ? [new ApprovalRowNode("Bound SHA", "HEAD", sha)] : [], Icon: visual.IconKey, CapabilityLabel: visual.Label);
    }

    private static string? ExtractBoundSha(params string?[] candidates)
    {
        foreach (var candidate in candidates)
        {
            if (string.IsNullOrWhiteSpace(candidate))
            {
                continue;
            }

            if (HexShaRegex().Match(candidate) is { Success: true } match)
            {
                return match.Groups["sha"].Value;
            }
        }

        return null;
    }

    [GeneratedRegex(@"(?<![A-Fa-f0-9])(?<sha>[a-fA-F0-9]{40}|[a-fA-F0-9]{12,39})(?![A-Fa-f0-9])", RegexOptions.CultureInvariant)]
    private static partial Regex HexShaRegex();

    public static View RenderSideCore(TasksWorkspaceState state, Approval[] approvals, string? source, TaskBoard? board = null)
    {
        ArgumentNullException.ThrowIfNull(state);
        _ = approvals;
        if ((board ?? TaskBoard.Empty).Find(state.SelectedTaskId) is { } localTask)
        {
            List<Node> nodes =
            [
                StatusPill(CardStatusKind(localTask), TaskBoard.StatusTitle(localTask)),
                MutedText(string.IsNullOrWhiteSpace(localTask.Description) ? $"Owner: {localTask.Owner}" : localTask.Description),
            ];
            if (source is not null)
            {
                nodes.Add(Card("Source", source));
            }
            return new View(localTask.Title, VStack(Space.Sm, [.. nodes]));
        }

        return new View("Task", Empty(
            state.SelectedTaskId is null ? "Select a task to see its details." : "The task is not in the current list.",
            "Pick any card on the board or row in the list to inspect its details and approvals."));
    }

    private static StatusKind CardStatusKind(TaskWorkItem card) => card.Status is TaskStatus.Failed ? StatusKind.Error : StageStatusKind(card.Stage);

    private static StatusKind StageStatusKind(string stage) => TasksWorkspaceState.NormalizeStage(stage) switch
    {
        "done" => StatusKind.Done,
        "in-progress" => StatusKind.Working,
        "review" => StatusKind.NeedsYou,
        _ => StatusKind.Idle,
    };
}
