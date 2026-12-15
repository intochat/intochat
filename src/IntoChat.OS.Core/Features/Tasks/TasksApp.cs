/*
# Tasks
Role: Default
Shipped: true
Operations: open, view, filter, select, new, cancel, relate-kind, relate, show-source, ask-ino, move, advance, complete, clear-done, approve-issue-draft, dismiss-issue-draft, escalate-issue

Workspace task planning (`app.tasks`) built on `AggregateScreen<TasksWorkspaceState>`
and `control.*` children (`IKanbanControl`, `IStepperControl`, `ITabStripControl`, `IQueryTableControl`).
*/
using System.Globalization;
using DigitalBrain;
using DigitalBrain.Confirmation;
using DigitalBrain.Neurons;
using DigitalBrain.Rules;
using DigitalBrain.UI;
using DigitalBrain.Units;
using IntoChat.OS.Host.Visuals;
using IntoChat.OS.Modules.Apps;
using IntoChat.OS.Modules.Apps.Approvals;
using IntoChat.OS.Modules.Apps.Scripts;
using IntoChat.OS.Modules.Apps.Tasks;
using IntoChat.OS.Modules.UI.Controls;
using IntoChat.OS.UI;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using CardMoved = DigitalBrain.UI.Commands.CardMoved;
using RowSelected = DigitalBrain.UI.Commands.RowSelected;
using SelectionChanged = DigitalBrain.UI.Commands.SelectionChanged;

namespace IntoChat.OS.Apps.Tasks;

[Signal("tasks.open")]
public sealed partial record TasksOpen(string? Input = null, string? FlowId = null, string? View = null) : Signal;

[Signal("tasks.view")]
public sealed partial record TasksView(string? View = null) : Signal;

[Signal("tasks.filter")]
public sealed partial record TasksFilter(string? Owner = null, string? Status = null, string? Type = null) : Signal;

[Signal("tasks.select")]
public sealed partial record TasksSelect(string? FlowId = null) : Signal;

[Signal("tasks.new")]
public sealed partial record TasksNew(string? Title = null, string? Description = null, string? Stage = null) : Signal;

[Signal("tasks.cancel")]
public sealed partial record TasksCancel(string? FlowId = null, string? Reason = null) : Signal;

[Signal("tasks.relate-kind")]
public sealed partial record TasksRelateKind(string? Kind = null) : Signal;

[Signal("tasks.relate")]
public sealed partial record TasksRelate(string? FlowId = null, string? Kind = null, string? Target = null, string? Lag = null) : Signal;

[Signal("tasks.show-source")]
public sealed partial record TasksShowSource(string? FlowId = null) : Signal;

[Signal("tasks.ask-ino")]
public sealed partial record TasksAskIno(string? FlowId = null) : Signal;

[Signal("tasks.move")]
public sealed partial record TasksMove(string? TaskId = null, string? Stage = null) : Signal;

[Signal("tasks.advance")]
public sealed partial record TasksAdvance : Signal;

[Signal("tasks.complete")]
public sealed partial record TasksComplete : Signal;

[Signal("tasks.clear-done")]
public sealed partial record TasksClearDone : Signal;

[Signal("tasks.add-task")]
public sealed partial record TasksAddTask : Signal;

[Signal("tasks.toggle-status-filter")]
public sealed partial record TasksToggleStatusFilter(string? Status = null) : Signal;

[Signal("tasks.toggle-owner-filter")]
public sealed partial record TasksToggleOwnerFilter(string? Owner = null) : Signal;

/// <summary>Keeps what a person types into one of the quick-task fields ("title", "description", "lag"); the text is the value.</summary>
[Signal("tasks.edit-draft")]
public sealed partial record TasksEditDraft(string? Field = null, string? Value = null) : Signal;

[Neuron("app.tasks")]
[Screen("app.tasks", Title = "Tasks", Icon = "tasks", Category = "Workspace")]
public sealed partial class TasksApp : AggregateScreen<TasksWorkspaceState>, INavigatedTo<TasksNavArgs>, INavigatedFrom
{
    public const string AppName = "tasks";
    public const string AppOwner = "app.tasks";

    // The keys of Tasks' control children, each at {app id}/{key}.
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

    private T? OptionalService<T>(string key) where T : class
    {
        try { return Brain.Get<T>(key); }
        catch (Exception ex) when (ex is InvalidOperationException or DigitalBrain.Invocation.BindingException) { return null; }
    }

    private readonly ILogger _logger;
    private readonly TimeProvider? _injectedTime;

    public TasksApp() : this(null, null) { }

    [ActivatorUtilitiesConstructor]
    public TasksApp(ILogger<TasksApp>? logger = null, TimeProvider? time = null)
    {
        _logger = (ILogger?)logger ?? NullLogger<TasksApp>.Instance;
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

    /// <summary>The board as last projected from <see cref="ITasks"/>.</summary>
    public TaskBoard Board => State.ProjectedBoard;

    public TaskWorkItem? SelectedTask => Board.Find(State.SelectedTaskId);

    public string? SelectedFlowId => Board.FlowIdOf(State.SelectedTaskId);

    public static string FieldKey(string field) => $"apps/{AppName}/{field}";

    public View Render() => PreviewView(State);

    public View RenderSide() => TasksScreenView.RenderSideCore(State, State.ProjectedApprovals, State.Source, State.ProjectedBoard);

    protected override Node Render(TasksWorkspaceState state)
        => TasksScreenView.RenderRootCore(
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

        await FollowChild<IKanbanControl, CardMoved>(KanbanKey);
        await FollowChild<IKanbanControl, SelectionChanged>(KanbanKey);
        await FollowChild<IStepperControl, SelectionChanged>(StepperKey);
        await FollowChild<ITabStripControl, SelectionChanged>(TabsKey);
        await FollowChild<IQueryTableControl, RowSelected>(TableKey);
        await TryFollowOptionalAsync<ITasks, TasksChanged>(ITasks.DefaultKey);
        await TryFollowOptionalAsync<ITasks, TaskAsked>(ITasks.DefaultKey);

        await RefreshTasksAndSyncAsync();
    }

    // ── App Operations ([On] Signals) ────────────────────────────────────────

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
    public async Task View(TasksView request)
    {
        ArgumentNullException.ThrowIfNull(request);
        await Show(State.SelectTab(request.View));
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
    public async Task Select(TasksSelect request)
    {
        ArgumentNullException.ThrowIfNull(request);
        await Show(State.SelectTaskOrFlow(request.FlowId));
    }

    [On]
    public async Task New(TasksNew request)
    {
        ArgumentNullException.ThrowIfNull(request);
        var title = Blank(request.Title) ?? Blank(State.Draft.Title) ?? "New task";
        var description = request.Description?.Trim() ?? State.Draft.Description.Trim();
        await CreateTaskAsync(title, description, TasksWorkspaceState.TryNormalizeStage(request.Stage));
    }

    [On]
    public async Task Cancel(TasksCancel request)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (Blank(request.FlowId) is not { } taskId) { return; }

        if (TasksStore is not { } store)
        {
            await Show(State.WithStatus("Could not cancel: task store unavailable."));
            return;
        }

        try
        {
            await store.Transition(taskId, Modules.Apps.Tasks.TaskStatus.Failed);
            await Show(State.WithStatus($"Cancelled {taskId}"));
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            Warn_The_cancel_was_refused_the_status_li(_logger, error);
            await Show(State.WithStatus($"Could not cancel: {error.Message}"));
        }

        await RefreshTasksAndSyncAsync();
    }

    [On]
    public async Task RelateKind(TasksRelateKind request)
    {
        ArgumentNullException.ThrowIfNull(request);
        var next = State.SetRelateKind(request.Kind);
        if (next != State)
        {
            await Show(next);
        }
    }

    [On]
    public async Task Relate(TasksRelate request)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (Blank(request.FlowId) is null || Blank(request.Target) is null) { return; }
        await Show(State.WithStatus("Flow relations are not supported on standalone tasks."));
    }

    [On]
    public async Task ShowSource(TasksShowSource request)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (Blank(request.FlowId) is not { } flowId) { return; }
        var unit = await UnitOfAsync(flowId);
        var source = unit is null ? "No deployed unit matches this task." : await SourceOfAsync(unit);
        await Show(State.WithSource(flowId, source));
    }

    [On]
    public async Task AskIno(TasksAskIno request)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (Blank(request.FlowId) is not { } flowId) { return; }
        var unit = await UnitOfAsync(flowId);
        var alias = unit?.ScriptId ?? FlowKey(flowId);
        if (Focus is { } focus)
        {
            try { await focus.Point("window:ino", FocusTone.Info, $"Change unit {alias}", new FocusAction("open", "ino")); }
            catch (Exception error) when (error is not OperationCanceledException) { _logger.LogDebug(error, "Focus pointer is optional."); }
        }
        await Show(State.WithStatus($"Asked Ino to change {alias}"));
    }

    [On]
    public async Task Move(TasksMove request)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (Blank(request.TaskId) is not { } taskId || Blank(request.Stage) is not { } stage) { return; }
        await MoveTaskAsync("move-task", taskId, stage);
    }

    [On]
    public async Task Advance(TasksAdvance request)
    {
        ArgumentNullException.ThrowIfNull(request);
        var selectedId = State.SelectedTaskId;
        if (await RefusedAsync("advance-stage", Board.CanAdvance(selectedId)))
        {
            return;
        }

        await MoveTaskAsync("advance-stage", selectedId!, TasksWorkspaceState.NextStageOf(SelectedTask!.Stage));
    }

    [On]
    public async Task Complete(TasksComplete request)
    {
        ArgumentNullException.ThrowIfNull(request);
        var selectedId = State.SelectedTaskId;
        if (await RefusedAsync("complete-task", Board.CanComplete(selectedId)))
        {
            return;
        }

        await MoveTaskAsync("complete-task", selectedId!, "done");
    }

    [On]
    public async Task ClearDone(TasksClearDone request)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (await RefusedAsync("clear-done", Board.HasCompletedTasks()))
        {
            return;
        }

        if (TasksStore is not { } store)
        {
            await Show(State.WithStatus(LedgerUnavailable("clear Done tasks")));
            return;
        }

        try
        {
            var cleared = await store.ClearCompleted();
            var nextBoard = await ProjectBoardAsync(store);
            var selected = nextBoard.Find(State.SelectedTaskId) is null ? nextBoard.Items.FirstOrDefault()?.Id : State.SelectedTaskId;
            await Show((State with { ProjectedBoard = nextBoard, SelectedTaskId = selected, Source = null })
                .WithStatus(string.Create(CultureInfo.InvariantCulture, $"Cleared {cleared} completed task(s).")));
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            Warn_The_task_ledger_refused_Clear_Done_t(_logger, error);
            await Show(State.WithStatus($"Could not clear Done tasks: {error.Message}"));
        }
    }

    // ── Toolbar and quick-task reactions ──────────────────────────────────────

    [On]
    public async Task AddTask(TasksAddTask request)
    {
        ArgumentNullException.ThrowIfNull(request);
        var title = Blank(State.Draft.Title) ?? string.Create(CultureInfo.InvariantCulture, $"Task #{Board.Items.Length + 1}");
        await CreateTaskAsync(title, State.Draft.Description.Trim(), stage: null);
    }

    [On]
    public Task ToggleStatusFilter(TasksToggleStatusFilter request)
    {
        ArgumentNullException.ThrowIfNull(request);
        var current = State.Query.Status?.ToString();
        var nextStatus = string.Equals(current, request.Status, StringComparison.OrdinalIgnoreCase) ? null : request.Status;
        return Filter(new TasksFilter(Owner: State.Query.Owner, Status: nextStatus, Type: State.Query.Type));
    }

    [On]
    public Task ToggleOwnerFilter(TasksToggleOwnerFilter request)
    {
        ArgumentNullException.ThrowIfNull(request);
        var nextOwner = string.Equals(State.Query.Owner, request.Owner, StringComparison.Ordinal) ? null : request.Owner;
        return Filter(new TasksFilter(Owner: nextOwner, Status: State.Query.Status?.ToString(), Type: State.Query.Type));
    }

    [On]
    public async Task EditDraft(TasksEditDraft request)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (Blank(request.Field) is not { } field) { return; }
        await Store(State.UpdateDraftField(field, request.Value));
    }

    // ── Control children: each signals the person's change; Tasks applies it and renders it back as props ──

    [On]
    public async Task OnCardMoved(CardMoved moved)
    {
        ArgumentNullException.ThrowIfNull(moved);
        if (SignalChild != KanbanKey) { return; }
        await MoveTaskAsync("move-task", moved.CardId, moved.ColumnId);
    }

    [On]
    public Task OnSelectionChanged(SelectionChanged changed)
    {
        ArgumentNullException.ThrowIfNull(changed);
        return SignalChild switch
        {
            KanbanKey => Show(State.SelectTaskOrFlow(changed.Id)),
            StepperKey => MoveSelectedTaskAsync(changed.Id),
            TabsKey => Show(State.SelectTab(changed.Id)),
            _ => Task.CompletedTask,
        };
    }

    [On]
    public Task OnRowSelected(RowSelected selected)
    {
        ArgumentNullException.ThrowIfNull(selected);
        return SignalChild == TableKey ? Show(State.SelectTaskOrFlow(selected.RowId)) : Task.CompletedTask;
    }

    // The stepper names a stage: the selected task moves there.
    private async Task MoveSelectedTaskAsync(string stepId)
    {
        if (TasksWorkspaceState.TryNormalizeStage(stepId) is not { } stage || SelectedTask is not { } selected
            || string.Equals(selected.Stage, stage, StringComparison.Ordinal))
        {
            return;
        }

        await MoveTaskAsync("move-task", selected.Id, stage);
    }

    [On]
    public Task OnTasksChanged(TasksChanged? changed)
        => changed is null ? Task.CompletedTask : RefreshTasksAndSyncAsync();

    [On]
    public Task OnTaskAsked(TaskAsked? asked)
        => asked is null ? Task.CompletedTask : RefreshTasksAndSyncAsync();

    // ── The one task ledger: each change is an ITasks call, and the board is projected again from what the ledger then holds ──

    private async Task CreateTaskAsync(string title, string description, string? stage)
    {
        if (TasksStore is not { } store)
        {
            await Show(State.WithStatus(LedgerUnavailable("add the task")));
            return;
        }

        try
        {
            var created = await store.Create(title, description);
            if (TaskBoard.StatusOfColumn(stage) is var status && status != created.Status)
            {
                created = await store.Transition(created.TaskId, status);
            }

            var nextBoard = await ProjectBoardAsync(store);
            await Show((State with { ProjectedBoard = nextBoard }).Added(created));
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            Warn_The_task_ledger_refused_the_new_task(_logger, error);
            await Show(State.WithStatus($"Could not add the task: {error.Message}"));
        }
    }

    private async Task MoveTaskAsync(string operation, string taskId, string? stage)
    {
        if (await RefusedAsync(operation, Board.TaskExists(taskId), TaskBoard.ValidStageColumn(stage), Board.IsLedgerTask(taskId)))
        {
            return;
        }

        var card = Board.Find(taskId)!;
        var normalized = TasksWorkspaceState.NormalizeStage(stage);
        var selected = State.SelectTaskOrFlow(card.Id);
        if (TaskBoard.StatusForMove(card, normalized) is not { } status)
        {
            await Show(selected.WithStatus($"'{card.Title}' is already in {TasksWorkspaceState.StageTitle(normalized)}."));
            return;
        }

        if (TasksStore is not { } store)
        {
            await Show(selected.WithStatus(LedgerUnavailable("move the task")));
            return;
        }

        try
        {
            await store.Transition(card.Id, status);
            var nextBoard = await ProjectBoardAsync(store);
            await Show((selected with { ProjectedBoard = nextBoard }).WithStatus($"Moved '{card.Title}' to {TasksWorkspaceState.StageTitle(normalized)}."));
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            Warn_The_task_ledger_refused_the_move_the(_logger, error);
            await Show(selected.WithStatus($"Could not move '{card.Title}': {error.Message}"));
        }
    }

    // Copies the tasks this app kept before ITasks became their one home into the ledger, once; the legacy list itself stays as it is.
    // A refresh the ledger refuses (no caller yet) leaves LegacyTasksImported unset, so the next refresh tries again.
    private async Task ImportLegacyTasksAsync()
    {
        if (State.LegacyTasksImported || State.LegacyTasks.Length == 0 || TasksStore is not { } store)
        {
            return;
        }

        try
        {
            foreach (var item in State.LegacyTasksMissingFrom(await store.List()))
            {
                var created = await store.Create(item.Title.Trim(), item.Description.Trim(), item.Tag);
                if (TaskBoard.StatusOfColumn(item.Stage) is var status && status != created.Status)
                {
                    await store.Transition(created.TaskId, status);
                }
            }

            await Store(State with { LegacyTasksImported = true });
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            Warn_Importing_the_legacy_Tasks_list_into(_logger, error);
        }
    }

    private static async Task<TaskBoard> ProjectBoardAsync(ITasks store)
        => TaskBoard.Project(await store.List());

    private async Task<bool> RefusedAsync(string operation, params Rule[] rules)
    {
        if (Decision.Check(operation, rules) is not { } refusal)
        {
            return false;
        }

        await ApplyDecisionAsync(Decision.Refuse<TasksWorkspaceState>(refusal.Rejection));
        return true;
    }

    private static string LedgerUnavailable(string action) => $"Could not {action}: the task ledger is unavailable.";

    private async Task RefreshTasksAndSyncAsync()
    {
        await ImportLegacyTasksAsync();
        var nextBoard = State.ProjectedBoard;
        if (TasksStore is { } store)
        {
            try
            {
                nextBoard = TaskBoard.Project(await store.List());
            }
            catch (Exception error) when (error is not OperationCanceledException)
            {
                Warn_The_task_ledger_could_not_be_read_th(_logger, error);
            }
        }

        var nextApprovals = State.ProjectedApprovals;
        if (Approvals is { } approvals)
        {
            try
            {
                nextApprovals = [.. await approvals.Pending()];
            }
            catch (Exception error) when (error is not OperationCanceledException)
            {
                Warn_Approvals_are_optional_when_the_inbo(_logger, error);
            }
        }

        var nextConfirmations = await TryReadConfirmationsAsync();
        var nextState = State with
        {
            ProjectedBoard = nextBoard,
            ProjectedApprovals = nextApprovals,
            ProjectedConfirmations = nextConfirmations,
        };
        if (nextState.SelectedTaskId is null && nextBoard.Items.FirstOrDefault() is { } first)
        {
            nextState = nextState.SelectTaskOrFlow(first.Id);
        }

        await Show(nextState);
    }

    private async Task<ConfirmationRequested[]> TryReadConfirmationsAsync()
    {
        if (ConfirmationInbox is not { } confirmationInbox)
        {
            return [];
        }

        try
        {
            var inbox = await confirmationInbox.Read();
            var now = NowUtc();
            return [.. inbox.Pending.Where(p => p.ExpiresAt > now)];
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            _logger.LogDebug(error, "Confirmations inbox is optional in minimal TasksApp hosts.");
            return [];
        }
    }

    private async Task<BehaviorScriptManifest?> UnitOfAsync(string flowId)
    {
        if (BehaviorHost is not { } host)
        {
            return null;
        }

        var key = FlowKey(flowId);
        try
        {
            var mounted = await host.ListMounted();
            return mounted.FirstOrDefault(m => string.Equals(m.ScriptId, key, StringComparison.Ordinal));
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            Warn_The_behavior_host_is_optional(_logger, error);
            return null;
        }
    }

    private static Task<string> SourceOfAsync(BehaviorScriptManifest manifest)
    {
        var signals = manifest.SubscribedSignals.Length == 0 ? "none" : string.Join(", ", manifest.SubscribedSignals);
        var contracts = manifest.ScopedContracts.Length == 0 ? "none" : string.Join(", ", manifest.ScopedContracts);
        var header = $"{manifest.ScriptId} · {manifest.Status} · sha256 {manifest.Sha256}\nSignals: {signals}\nContracts: {contracts}";
        return Task.FromResult(header);
    }

    private DateTimeOffset NowUtc() => CurrentUtcNow(Time ?? _injectedTime);

    private Task TryFollowOptionalAsync<TNeuron, TSignal>(string key)
        where TNeuron : class
        where TSignal : Signal
        => FollowOptionalAsync<TNeuron, TSignal>(key, _logger);

    private static string FlowKey(string flowId) => flowId[(flowId.LastIndexOf('/') + 1)..];

    private static string? Blank(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    [LoggerMessage(Level = LogLevel.Warning, Message = "message")]
    private static partial void Warn_message(ILogger logger, Exception exception);

    [LoggerMessage(Level = LogLevel.Warning, Message = "The cancel was refused; the status line reports why.")]
    private static partial void Warn_The_cancel_was_refused_the_status_li(ILogger logger, Exception exception);
    [LoggerMessage(Level = LogLevel.Warning, Message = "The task ledger refused Clear Done; the status line reports why.")]
    private static partial void Warn_The_task_ledger_refused_Clear_Done_t(ILogger logger, Exception exception);
    [LoggerMessage(Level = LogLevel.Warning, Message = "The task ledger refused the new task; the status line reports why.")]
    private static partial void Warn_The_task_ledger_refused_the_new_task(ILogger logger, Exception exception);
    [LoggerMessage(Level = LogLevel.Warning, Message = "The task ledger refused the move; the card stays where the ledger has it.")]
    private static partial void Warn_The_task_ledger_refused_the_move_the(ILogger logger, Exception exception);
    [LoggerMessage(Level = LogLevel.Warning, Message = "Importing the legacy Tasks list into the task ledger failed; the next refresh tries again.")]
    private static partial void Warn_Importing_the_legacy_Tasks_list_into(ILogger logger, Exception exception);
    [LoggerMessage(Level = LogLevel.Warning, Message = "The task ledger could not be read; the board keeps the tasks it last read.")]
    private static partial void Warn_The_task_ledger_could_not_be_read_th(ILogger logger, Exception exception);
    [LoggerMessage(Level = LogLevel.Warning, Message = "Approvals are optional when the inbox is not reachable.")]
    private static partial void Warn_Approvals_are_optional_when_the_inbo(ILogger logger, Exception exception);
    [LoggerMessage(Level = LogLevel.Warning, Message = "The behavior host is optional.")]
    private static partial void Warn_The_behavior_host_is_optional(ILogger logger, Exception exception);
}
