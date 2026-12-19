using System.Globalization;
using DigitalBrain.Confirmation;
using DigitalBrain.Rules;
using DigitalBrain.UI;
using IntoChat.OS.Modules.Apps.Approvals;
using IntoChat.OS.Modules.UI.Controls;
using IntoChat.OS.UI;
using static IntoChat.OS.UI.Kit;

namespace IntoChat.OS.Apps.Tasks;

internal static class TasksScreenView
{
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
        var hasSelection = state.SelectedTaskId is { Length: > 0 };
        Node? inspector = hasSelection || confirmations.Length > 0 || approvals.Length > 0
            ? RenderRightInspector(controls, state, board, approvals, confirmations)
            : null;
        var body = activeTab switch
        {
            "table" or "list" => RenderFullBleedStage(controls.Table(TasksApp.TableKey, TableOf(state, visible)), lastRejection),
            "approvals" or "details" => TasksApprovalViews.RenderApprovalsAndDetailsTab(state, board, lastRejection, approvals, confirmations),
            _ => RenderFullBleedStage(controls.Kanban(TasksApp.KanbanKey, BoardOf(state, visible)), lastRejection),
        };

        return BindOwner(
            AppShell(
                key: "tasks-shell",
                sidebar: RenderSidebar(state, visible, approvals),
                body: body,
                toolbar: RenderTopBar(controls, state, board, approvals),
                inspector: inspector,
                automationName: "Tasks Studio",
                transition: transition),
            TasksApp.AppOwner);
    }

    private static Node RenderTopBar(TasksChildren controls, TasksWorkspaceState state, TaskBoard board, Approval[] approvals)
    {
        var pendingGates = approvals.Length;
        List<Node?> items =
        [
            controls.Tabs(TasksApp.TabsKey, TabsOf(state)),
            RenderFilterPills(state),
            pendingGates > 0 ? StatusPill(StatusKind.NeedsYou, string.Create(CultureInfo.InvariantCulture, $"{pendingGates} Gate(s)")) : null,
            FlexSpacer(),
            OverflowSafeActionRow(
            [
                PrimaryButton("New Task", Icons.Plus).Key("tasks:add").Small().Shortcut("⌘N")
                    .Style(s => s.Elevation(UiElevation.Raised).Motion(UiMotion.Spring)).Sends(new TasksAddTask()).ToNode(),
                LinkButton("Ask @Ino", Icons.Sparkles).Key("tasks:open-ino").Small().AutomationName("Ask @Ino")
                    .WithIntent(IntentKind.OpenWindow, AppSignals.OpenApp("ino", board.FlowIdOf(state.SelectedTaskId)).Arg).ToNode(),
            ], maxVisible: 2, overflowLabel: "More", automationName: "Task actions"),
        ];

        return HStack(Space.Xs, [.. items]);
    }

    private static Node RenderFilterPills(TasksWorkspaceState state)
    {
        var isAll = state.Query.Status is null && string.IsNullOrWhiteSpace(state.Query.Owner);
        var isRunning = state.Query.Status == TaskFilterStatus.Running;
        var isWaiting = state.Query.Status == TaskFilterStatus.Waiting;
        var isIno = string.Equals(state.Query.Owner, "ino", StringComparison.Ordinal);
        return OverflowSafeActionRow(
        [
            (isAll ? PrimaryButton("All") : GhostButton("All")).Key("tasks:filter:all").Small().Style(OsMixStyles.FilterPill(isAll)).Sends(new TasksFilter()).ToNode(),
            (isRunning ? PrimaryButton("Active") : GhostButton("Active")).Key("tasks:filter:running").Small().Style(OsMixStyles.FilterPill(isRunning)).Sends(new TasksToggleStatusFilter("Running")).ToNode(),
            (isWaiting ? PrimaryButton("Review") : GhostButton("Review")).Key("tasks:filter:waiting").Small().Style(OsMixStyles.FilterPill(isWaiting)).Sends(new TasksToggleStatusFilter("Waiting")).ToNode(),
            (isIno ? PrimaryButton("@Ino's") : GhostButton("@Ino's")).Key("tasks:filter:ino").Small().Style(OsMixStyles.FilterPill(isIno)).Sends(new TasksToggleOwnerFilter("ino")).ToNode(),
        ], maxVisible: 4, overflowLabel: "Filters", automationName: "Task filters");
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
            ]) { Gap = Space.Xs, Extents = [0, 1.0] };
        }

        return new Column([stageNeuron]) { Gap = 0, Extents = [1.0] };
    }

    private static Node RenderSidebar(TasksWorkspaceState state, TaskWorkItem[] visible, Approval[] approvals)
    {
        var activeCount = visible.Count(static t => string.Equals(t.Stage, "in-progress", StringComparison.Ordinal));
        var doneCount = visible.Count(static t => string.Equals(t.Stage, "done", StringComparison.Ordinal));
        var statusLine = approvals.Length == 0
            ? state.Status
            : string.Create(CultureInfo.InvariantCulture, $"{state.Status} · {approvals.Length} pending approval(s)");
        List<Node?> children =
        [
            Grid(2, Space.Xs)[
                MetricTile("tasks-visible-kpi", "tasks", "Visible", $"{visible.Length}", delta: $"{activeCount} active", deltaTone: activeCount > 0 ? "accent" : "neutral"),
                MetricTile("tasks-done-kpi", "tasks", "Done", $"{doneCount}", delta: $"{approvals.Length} gate(s)", deltaTone: approvals.Length > 0 ? "working" : "done")
            ],
            SectionHeader("Quick Task", string.Create(CultureInfo.InvariantCulture, $"{visible.Length} visible")),
            TextField(TasksApp.FieldKey("title"), "Title").Key("title").Value(state.Draft.Title).SendsOnChange(new TasksEditDraft("title")),
            TextField(TasksApp.FieldKey("description"), "Description").Key("description").Value(state.Draft.Description).SendsOnChange(new TasksEditDraft("description")),
            PrimaryButton("Start", Icons.Plus).Key("start").Small().Sends(new TasksNew(state.Draft.Title, state.Draft.Description)),
            MutedText(statusLine),
        ];

        if (visible.Length == 0)
        {
            children.Add(Lottie(MotionAssets.EmptyBrain, width: 40, height: 40, fallbackIcon: Icons.LayoutGrid, automationName: "No visible tasks"));
            children.Add(Empty("No matching tasks", "Clear filters or add a new task above."));
        }

        return VStack(Space.Sm, [.. children]);
    }

    private static Node RenderRightInspector(TasksChildren controls, TasksWorkspaceState state, TaskBoard board, Approval[] approvals, ConfirmationRequested[] confirmations)
    {
        var selectedTask = board.Find(state.SelectedTaskId);
        List<Node?> children =
        [
            VStack(Space.Xs)[SectionHeader("Inspector"), MutedText(selectedTask?.Title ?? "Select a task")],
            controls.Stepper(TasksApp.StepperKey, LifecycleOf(selectedTask)),
            RenderInspectorActions(board, state.SelectedTaskId),
        ];

        AppendSelectedSummary(children, selectedTask, state.Source);
        children.Add(VStack(Space.Xs)[SectionHeader("Needs your OK"), MutedText("Changes that wait for you to confirm")]);
        if (confirmations.Length > 0 || approvals.Length > 0)
        {
            children.AddRange(TasksApprovalViews.BuildApprovalGateCards("inspector", approvals, confirmations, state.FocusedConfirmationId, includeBadges: true));
        }
        else
        {
            children.Add(MutedText("Nothing waiting for you."));
        }

        return VStack(Space.Sm, [.. children]);
    }

    private static Node RenderInspectorActions(TaskBoard board, string? selectedTaskId) => OverflowSafeActionRow(
    [
        Button("Advance", "arrow-right").Key("tasks:advance").Small().Guard(board.CanAdvance(selectedTaskId)).Sends(new TasksAdvance()).ToNode(),
        Button("Complete", "circle-check").Key("tasks:complete").Small().Guard(board.CanComplete(selectedTaskId)).Sends(new TasksComplete()).ToNode(),
        GhostButton("Clear Done", "trash").Key("tasks:clear-done").Small().Guard(board.HasCompletedTasks()).Sends(new TasksClearDone()).ToNode(),
    ], maxVisible: 3, automationName: "Task lifecycle actions");

    private static void AppendSelectedSummary(List<Node?> children, TaskWorkItem? selectedTask, string? source)
    {
        if (selectedTask is not null)
        {
            children.Add(HStack(Space.Xs)[
                StatusPill(TasksApprovalViews.CardStatusKind(selectedTask), TaskBoard.StatusTitle(selectedTask)),
                StatusPill(StatusKind.Idle, ActorDisplay.Name(selectedTask.Owner)),
                StatusPill(StatusKind.Idle, selectedTask.Tag)
            ]);
            if (!string.IsNullOrWhiteSpace(selectedTask.Description))
            {
                children.Add(MutedText(selectedTask.Description));
            }
        }

        if (source is { Length: > 0 } src)
        {
            children.Add(CodeFeatureBlock("Unit Source", src, language: "csharp", maxHeight: 220));
        }
    }

    public static View RenderSideCore(TasksWorkspaceState state, Approval[] approvals, string? source, TaskBoard? board = null)
    {
        ArgumentNullException.ThrowIfNull(state);
        _ = approvals;
        if ((board ?? TaskBoard.Empty).Find(state.SelectedTaskId) is { } localTask)
        {
            List<Node> nodes =
            [
                StatusPill(TasksApprovalViews.CardStatusKind(localTask), TaskBoard.StatusTitle(localTask)),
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
}
