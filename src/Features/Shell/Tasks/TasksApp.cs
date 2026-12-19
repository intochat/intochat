using System.Globalization;
using DigitalBrain;
using DigitalBrain.Confirmation;
using DigitalBrain.Neurons;
using DigitalBrain.Rules;
using DigitalBrain.UI;
using DigitalBrain.Units;
using IntoChat.OS.Modules.Apps.Approvals;
using IntoChat.OS.Modules.Apps.Scripts;
using IntoChat.OS.Modules.Apps.Tasks;
using IntoChat.OS.Modules.UI.Controls;
using IntoChat.OS.UI;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using CardMoved = DigitalBrain.UI.Commands.CardMoved;
using RowSelected = DigitalBrain.UI.Commands.RowSelected;
using SelectionChanged = DigitalBrain.UI.Commands.SelectionChanged;

namespace IntoChat.OS.Apps.Tasks;

[Neuron("app.tasks")]
[Screen("app.tasks", Title = "Tasks", Icon = "tasks", Category = "Workspace")]
public sealed partial class TasksApp : WorkbenchScreenBase<TasksWorkspaceState>, INavigatedTo<TasksNavArgs>, INavigatedFrom
{
    public const string AppName = "tasks";
    public const string AppOwner = "app.tasks";
    public const string KanbanKey = "kanban";
    public const string StepperKey = "stepper";
    public const string TabsKey = "tabs";
    public const string TableKey = "table";
    private const string ApprovalsKey = "approvals/index";

    private ITasks? TasksStore => OptionalService<ITasks>(ITasks.DefaultKey);
    private IApprovals? Approvals => OptionalService<IApprovals>(ApprovalsKey);
    private IBehaviorHost? BehaviorHost => OptionalService<IBehaviorHost>(IBehaviorHost.DefaultKey);
    private IFocus? Focus => OptionalService<IFocus>(IFocus.DefaultKey);
    private IConfirmationInbox? ConfirmationInbox => OptionalService<IConfirmationInbox>(IConfirmations.ConfirmationsNeuronKey);

    private readonly ILogger _logger;
    private readonly TimeProvider? _injectedTime;

    [ActivatorUtilitiesConstructor]
    public TasksApp(ILogger<TasksApp> logger, TimeProvider? time = null)
    {
        _logger = logger;
        _injectedTime = time;
    }

    public TimeProvider? Time { get; set; }

    public static AppBundle Bundle => AppBundle.FromScreen<TasksApp>(
        AppName,
        "2.0.0",
        description: "Plan and follow workspace tasks across Kanban board, list, and stage stepper.",
        operations:
        [
            new("open", "Show the workspace Kanban board."),
            new("view", "Switch between board, list, and details views."),
            new("filter", "Filter by owner, status, and task kind."),
            new("select", "Select a task to inspect its lifecycle."),
            new("new", "Add a task from a title and description."),
            new("cancel", "Cancel a selected task."),
            new("relate-kind", "Pick the relation kind Relate applies."),
            new("relate", "Record a relation note on a task."),
            new("show-source", "Show a related deployed or staged unit."),
            new("ask-ino", "Point Ino at a unit to change it."),
            new("move", "Move a task to backlog, in-progress, review, or done."),
            new("advance", "Advance the selected task to the next lifecycle stage."),
            new("complete", "Mark the selected task Done."),
            new("clear-done", "Clear all completed tasks from the board."),
        ],
        toolbar:
        [
            new("view", Icon: "kanban", Label: "Board"),
            new("new", Icon: "plus", Label: "Add Task"),
        ]);

    public new TasksWorkspaceState State => base.State;
    public TaskBoard Board => State.ProjectedBoard;
    public TaskWorkItem? SelectedTask => Board.Find(State.SelectedTaskId);
    public string? SelectedFlowId => Board.FlowIdOf(State.SelectedTaskId);
    public static string FieldKey(string field) => $"apps/{AppName}/{field}";

    public View Render() => PreviewView(State);
    public View RenderSide() => TasksScreenView.RenderSideCore(State, State.ProjectedApprovals, State.Source, State.ProjectedBoard);

    protected override Node Render(TasksWorkspaceState state) => TasksScreenView.RenderRootCore(
        new TasksScreenView.TasksChildren(
            Child<ITabStripControl, TabStripProps>,
            Child<IKanbanControl, KanbanProps>,
            Child<IStepperControl, StepperProps>,
            Child<IQueryTableControl, QueryTableProps>),
        state,
        state.ProjectedBoard,
        LastRejection,
        state.ProjectedApprovals,
        state.ProjectedConfirmations,
        ActiveTransition);

    public async Task OnNavigatedTo(NavigationArrival<TasksNavArgs> arrival, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(arrival);
        var next = State.ApplyArrival(arrival.Args);
        if (next != State)
        {
            await Show(next);
        }

        await RefreshTasksAndSyncAsync();
    }

    public Rule CanNavigateFrom(NavigationDeparture departure)
    {
        ArgumentNullException.ThrowIfNull(departure);
        return State.CanDepart(departure.Force);
    }

    public Task OnNavigatedFrom(NavigationDeparture departure, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(departure);
        return Task.CompletedTask;
    }

    protected override async Task OnActivate(CancellationToken cancellationToken)
    {
        await base.OnActivate(cancellationToken);
        await FollowChildrenAsync<IKanbanControl, CardMoved>(KanbanKey);
        await FollowChildrenAsync<IKanbanControl, SelectionChanged>(KanbanKey);
        await FollowChildrenAsync<IStepperControl, SelectionChanged>(StepperKey);
        await FollowChildrenAsync<ITabStripControl, SelectionChanged>(TabsKey);
        await FollowChildrenAsync<IQueryTableControl, RowSelected>(TableKey);
        await FollowOptionalAsync<ITasks, TasksChanged>(ITasks.DefaultKey, _logger);
        await FollowOptionalAsync<ITasks, TaskAsked>(ITasks.DefaultKey, _logger);
        await RefreshTasksAndSyncAsync();
    }

    [On]
    public async Task Open(TasksOpen request)
    {
        ArgumentNullException.ThrowIfNull(request);
        var next = State.ApplyOpen(request.Input, request.FlowId, request.View);
        if (next != State)
        {
            await Show(next);
        }

        await RefreshTasksAndSyncAsync();
    }

    [On]
    public Task View(TasksView request)
    {
        ArgumentNullException.ThrowIfNull(request);
        return Show(State.SelectTab(request.View));
    }

    [On]
    public async Task Filter(TasksFilter request)
    {
        ArgumentNullException.ThrowIfNull(request);
        TaskFilterStatus? status = Enum.TryParse<TaskFilterStatus>(request.Status, ignoreCase: true, out var parsed) ? parsed : null;
        await Show(State.ApplyFilter(request.Owner, status, request.Type));
        await RefreshTasksAndSyncAsync();
    }

    [On]
    public Task Select(TasksSelect request)
    {
        ArgumentNullException.ThrowIfNull(request);
        return Show(State.SelectTaskOrFlow(request.FlowId));
    }

    [On]
    public Task New(TasksNew request)
    {
        ArgumentNullException.ThrowIfNull(request);
        var title = Blank(request.Title) ?? Blank(State.Draft.Title) ?? "New task";
        var description = request.Description?.Trim() ?? State.Draft.Description.Trim();
        return CreateTaskAsync(title, description, TasksWorkspaceState.TryNormalizeStage(request.Stage));
    }

    [On]
    public async Task Cancel(TasksCancel request)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (Blank(request.FlowId) is not { } taskId) { return; }
        await CancelTaskAsync(taskId);
        await RefreshTasksAndSyncAsync();
    }

    [On]
    public Task RelateKind(TasksRelateKind request)
    {
        ArgumentNullException.ThrowIfNull(request);
        var next = State.SetRelateKind(request.Kind);
        return next != State ? Show(next) : Task.CompletedTask;
    }

    [On]
    public Task Relate(TasksRelate request)
    {
        ArgumentNullException.ThrowIfNull(request);
        return Blank(request.FlowId) is null || Blank(request.Target) is null
            ? Task.CompletedTask
            : Show(State.WithStatus("Flow relations are not supported on standalone tasks."));
    }

    [On]
    public async Task ShowSource(TasksShowSource request)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (Blank(request.FlowId) is not { } flowId) { return; }
        var unit = await UnitOfAsync(flowId);
        var source = unit is null ? "No deployed unit matches this task." : FormatUnitSource(unit);
        await Show(State.WithSource(flowId, source));
    }

    [On]
    public async Task AskIno(TasksAskIno request)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (Blank(request.FlowId) is not { } flowId) { return; }
        var unit = await UnitOfAsync(flowId);
        var alias = unit?.ScriptId ?? FlowKey(flowId);
        await PointFocusToInoAsync(alias);
        await Show(State.WithStatus($"Asked Ino to change {alias}"));
    }

    [On]
    public Task Move(TasksMove request)
    {
        ArgumentNullException.ThrowIfNull(request);
        return Blank(request.TaskId) is { } taskId && Blank(request.Stage) is { } stage
            ? MoveTaskAsync("move-task", taskId, stage)
            : Task.CompletedTask;
    }

    [On]
    public async Task Advance(TasksAdvance request)
    {
        ArgumentNullException.ThrowIfNull(request);
        var selectedId = State.SelectedTaskId;
        if (!await RefusedAsync("advance-stage", Board.CanAdvance(selectedId)))
        {
            await MoveTaskAsync("advance-stage", selectedId!, TasksWorkspaceState.NextStageOf(SelectedTask!.Stage));
        }
    }

    [On]
    public async Task Complete(TasksComplete request)
    {
        ArgumentNullException.ThrowIfNull(request);
        var selectedId = State.SelectedTaskId;
        if (!await RefusedAsync("complete-task", Board.CanComplete(selectedId)))
        {
            await MoveTaskAsync("complete-task", selectedId!, "done");
        }
    }
}
