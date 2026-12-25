using System.Globalization;
using IntoChat.Confirmation;
using IntoChat.Rules;
using IntoChat.Modules.Apps.Approvals;
using static IntoChat.UI.Kit;

namespace IntoChat.Apps.Tasks;

internal static class TasksScreenView
{
    internal static Node RenderRootCore(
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
            ? RenderRightInspector(state, board, approvals, confirmations)
            : null;
        var body = activeTab switch
        {
            "table" or "list" => RenderFullBleedStage(TasksScreenViewProps.TableOf(state, visible), lastRejection),
            "approvals" or "details" => TasksApprovalViews.RenderApprovalsAndDetailsTab(state, board, lastRejection, approvals, confirmations),
            _ => RenderFullBleedStage(TasksScreenViewProps.BoardOf(state, visible), lastRejection),
        };

        return new AppShellNode(
            "tasks-shell",
            Sidebar: RenderSidebar(state, visible, approvals),
            Body: body,
            Toolbar: RenderTopBar(state, board, approvals),
            Inspector: inspector,
            AutomationName: "Tasks Studio",
            Transition: transition);
    }

    private static Node RenderTopBar(TasksWorkspaceState state, TaskBoard board, Approval[] approvals)
    {
        var pendingGates = approvals.Length;
        List<Node?> items =
        [
            TasksScreenViewProps.TabsOf(state),
            RenderFilterPills(state),
            pendingGates > 0 ? StatusPill(StatusKind.NeedsYou, string.Create(CultureInfo.InvariantCulture, $"{pendingGates} Gate(s)")) : null,
            new Spacer(0),
            new ActionRowNode(
            [
                Kit.Button("New Task", new TasksAddTask(), ButtonVariant.Primary, Icons.Plus, "tasks:add", small: true).Shortcut("⌘N"),
                Kit.Button("Ask @Ino", new Intent(IntentKind.OpenWindow, AppSignals.OpenApp("ino", board.FlowIdOf(state.SelectedTaskId)).Arg), ButtonVariant.Link, Icons.Sparkles, "tasks:open-ino", small: true) with { AutomationName = "Ask @Ino" },
            ], MaxVisible: 2, OverflowLabel: "More", AutomationName: "Task actions"),
        ];

        return HStack(Space.Xs, [.. items]);
    }

    private static Node RenderFilterPills(TasksWorkspaceState state)
    {
        var isAll = state.Query.Status is null && string.IsNullOrWhiteSpace(state.Query.Owner);
        var isRunning = state.Query.Status == TaskFilterStatus.Running;
        var isWaiting = state.Query.Status == TaskFilterStatus.Waiting;
        var isIno = string.Equals(state.Query.Owner, "ino", StringComparison.Ordinal);
        return new ActionRowNode(
        [
            Kit.Button("All", new TasksFilter(), isAll ? ButtonVariant.Primary : ButtonVariant.Ghost, key: "tasks:filter:all", small: true),
            Kit.Button("Active", new TasksToggleStatusFilter("Running"), isRunning ? ButtonVariant.Primary : ButtonVariant.Ghost, key: "tasks:filter:running", small: true),
            Kit.Button("Review", new TasksToggleStatusFilter("Waiting"), isWaiting ? ButtonVariant.Primary : ButtonVariant.Ghost, key: "tasks:filter:waiting", small: true),
            Kit.Button("@Ino's", new TasksToggleOwnerFilter("ino"), isIno ? ButtonVariant.Primary : ButtonVariant.Ghost, key: "tasks:filter:ino", small: true),
        ], MaxVisible: 4, OverflowLabel: "Filters", AutomationName: "Task filters");
    }

    private static Node RenderFullBleedStage(Node stageNeuron, Rejected? lastRejection)
    {
        if (lastRejection is not null)
        {
            return new Column(
            [
                new ErrorBoundaryNode(
                    "That change was not allowed",
                    string.Join(" ", lastRejection.Messages),
                    $"Operation: {lastRejection.Operation} · Rule(s): {string.Join(", ", lastRejection.Rules)}",
                    AutomationName: "Task rule rejection"),
                stageNeuron,
            ])
            { Gap = Space.Xs, Extents = [0, 1.0] };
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
            Grid(2, Space.Xs,
                new MetricTileNode("tasks-visible-kpi", "tasks", "Visible", $"{visible.Length}", Delta: $"{activeCount} active", DeltaTone: activeCount > 0 ? "accent" : "neutral"),
                new MetricTileNode("tasks-done-kpi", "tasks", "Done", $"{doneCount}", Delta: $"{approvals.Length} gate(s)", DeltaTone: approvals.Length > 0 ? "working" : "done")),
            new Heading("Quick Task", 3, string.Create(CultureInfo.InvariantCulture, $"{visible.Length} visible")),
            (Field("Title", FieldKind.Text, key: "title") with { Label = "Title", Value = state.Draft.Title }).SendsOnChange(new TasksEditDraft("title")),
            (Field("Description", FieldKind.Text, key: "description") with { Label = "Description", Value = state.Draft.Description }).SendsOnChange(new TasksEditDraft("description")),
            Kit.Button("Start", new TasksNew(state.Draft.Title, state.Draft.Description), ButtonVariant.Primary, Icons.Plus, "start", small: true),
            new Text(statusLine) { Tone = "muted" },
        ];

        if (visible.Length == 0)
        {
            children.Add(new LottieNode(MotionAssets.EmptyBrain, Width: 40, Height: 40, FallbackIcon: Icons.LayoutGrid, AutomationName: "No visible tasks"));
            children.Add(new EmptyStateNode("No matching tasks", "Clear filters or add a new task above."));
        }

        return VStack(Space.Sm, [.. children]);
    }

    private static Node RenderRightInspector(TasksWorkspaceState state, TaskBoard board, Approval[] approvals, ConfirmationRequested[] confirmations)
    {
        var selectedTask = board.Find(state.SelectedTaskId);
        List<Node?> children =
        [
            VStack(Space.Xs, new Heading("Inspector", 3), new Text(selectedTask?.Title ?? "Select a task") { Tone = "muted" }),
            TasksScreenViewProps.LifecycleOf(selectedTask),
            RenderInspectorActions(board, state.SelectedTaskId),
        ];

        AppendSelectedSummary(children, selectedTask, state.Source);
        children.Add(VStack(Space.Xs, new Heading("Needs your OK", 3), new Text("Changes that wait for you to confirm") { Tone = "muted" }));
        if (confirmations.Length > 0 || approvals.Length > 0)
        {
            children.AddRange(TasksApprovalViews.BuildApprovalGateCards("inspector", approvals, confirmations, state.FocusedConfirmationId, includeBadges: true));
        }
        else
        {
            children.Add(new Text("Nothing waiting for you.") { Tone = "muted" });
        }

        return VStack(Space.Sm, [.. children]);
    }

    private static Node RenderInspectorActions(TaskBoard board, string? selectedTaskId) => new ActionRowNode(
    [
        Kit.Button("Advance", new TasksAdvance(), icon: "arrow-right", key: "tasks:advance", small: true).Guard(board.CanAdvance(selectedTaskId)),
        Kit.Button("Complete", new TasksComplete(), icon: "circle-check", key: "tasks:complete", small: true).Guard(board.CanComplete(selectedTaskId)),
        Kit.Button("Clear Done", new TasksClearDone(), ButtonVariant.Ghost, "trash", "tasks:clear-done", small: true).Guard(board.HasCompletedTasks()),
    ], MaxVisible: 3, AutomationName: "Task lifecycle actions");

    private static void AppendSelectedSummary(List<Node?> children, TaskWorkItem? selectedTask, string? source)
    {
        if (selectedTask is not null)
        {
            children.Add(HStack(
                Space.Xs,
                StatusPill(TasksApprovalViews.CardStatusKind(selectedTask), TaskBoard.StatusTitle(selectedTask)),
                StatusPill(StatusKind.Idle, ActorDisplay.Name(selectedTask.Owner)),
                StatusPill(StatusKind.Idle, selectedTask.Tag)));
            if (!string.IsNullOrWhiteSpace(selectedTask.Description))
            {
                children.Add(new Text(selectedTask.Description) { Tone = "muted" });
            }
        }

        if (source is { Length: > 0 } src)
        {
            children.Add(new CodeBlockNode(src, "csharp", "Unit Source", MaxHeight: 220));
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
                new Text(string.IsNullOrWhiteSpace(localTask.Description) ? $"Owner: {localTask.Owner}" : localTask.Description) { Tone = "muted" },
            ];
            if (source is not null)
            {
                nodes.Add(new Card("Source", source, []));
            }
            return new View(localTask.Title, VStack(Space.Sm, [.. nodes]));
        }

        return new View("Task", new EmptyStateNode(
            state.SelectedTaskId is null ? "Select a task to see its details." : "The task is not in the current list.",
            "Pick any card on the board or row in the list to inspect its details and approvals."));
    }
}
