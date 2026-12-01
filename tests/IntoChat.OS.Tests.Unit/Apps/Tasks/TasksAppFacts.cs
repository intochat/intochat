using System.Text.Json;
using DigitalBrain;
using DigitalBrain.Confirmation;
using DigitalBrain.Flows;
using DigitalBrain.Invocation;
using DigitalBrain.Neurons;
using DigitalBrain.Testing;
using DigitalBrain.UI;
using DigitalBrain.Units;
using IntoChat.OS.Apps.Tasks;
using IntoChat.OS.Modules.Apps;
using IntoChat.OS.Modules.Apps.Approvals;
using IntoChat.OS.Modules.Apps.Flows;
using IntoChat.OS.Modules.Apps.Tasks;
using IntoChat.OS.Modules.Microsoft.GitHub;
using DigitalBrain.UI.Commands;
using IntoChat.OS.Modules.UI;
using IntoChat.OS.UI;
using TaskStatus = IntoChat.OS.Modules.Apps.Tasks.TaskStatus;

namespace IntoChat.OS.Apps.Tests.Unit.Tasks;

[Collection(nameof(TasksAppFacts))]
public sealed class TasksAppFacts
{
    private static readonly DateTimeOffset T0 = new(2026, 11, 1, 9, 0, 0, TimeSpan.Zero);
    private static readonly BrainId LocalBrain = new("local");

    private static FlowView Flow(
        string key,
        FlowStatus status,
        string type = "flow.note",
        FlowRelation[]? relations = null,
        DateTimeOffset? started = null,
        DateTimeOffset? ended = null,
        double fraction = 0.5,
        WaitReason? waiting = null)
        => new(
            $"local/{type}/{key}",
            type,
            $"Task {key}",
            "owner",
            $"trace-{key}",
            status,
            ["draft", "approve", "start"],
            ["draft"],
            "approve",
            waiting,
            waiting is null ? null : "approve",
            null,
            fraction,
            relations ?? [],
            [],
            null,
            started ?? T0,
            ended,
            null,
            "ino");

    // ── AggregateExplorer & Domain Rules ─────────────────────────────────────

    [Fact]
    public void TasksWorkspaceState_AggregateExplorer_UnfoldsHealthyGraphAndRuleGuards()
    {
        var graph = AggregateExplorer<TasksWorkspaceState>.ExploreScreen<TasksApp>(maxStates: 32).EnsureHealthy();

        Assert.True(graph.IsHealthy, string.Join("\n", graph.Violations));
        Assert.Contains(graph.States, s => s.State.ActiveTab == "board");
        Assert.Contains(graph.States, s => s.State.ActiveTab == "list");
        Assert.Contains(graph.States, s => s.State.ActiveTab == "details");
    }

    [Fact]
    public void Board_rules_refuse_an_invalid_stage_a_missing_task_a_flow_card_and_a_done_advance()
    {
        var flow = Flow("f", FlowStatus.Running);
        var board = TaskBoard.Project([Record("task-1", TaskStatus.Completed)], [flow]);

        Assert.True(TaskBoard.ValidStageColumn("unknown-lane").Broken);
        Assert.True(board.TaskExists("non-existent").Broken);
        Assert.True(board.IsLedgerTask(flow.FlowId).Broken);
        Assert.False(board.IsLedgerTask("task-1").Broken);
        Assert.True(board.CanAdvance("task-1").Broken);
        Assert.True(board.CanComplete("task-1").Broken);
        Assert.False(board.HasCompletedTasks().Broken);
        Assert.True(TaskBoard.Project([Record("task-2", TaskStatus.Failed)], []).HasCompletedTasks().Broken);
    }

    // The column a status sits in never rewrites it: a card moved to the column it is already in asks the ledger for nothing.
    [Theory]
    [InlineData(TaskStatus.Failed, "done")]
    [InlineData(TaskStatus.NeedsYou, "review")]
    [InlineData(TaskStatus.Waiting, "review")]
    [InlineData(TaskStatus.Completed, "done")]
    public void A_card_moved_within_its_own_column_keeps_its_status(TaskStatus status, string column)
    {
        var card = Assert.Single(TaskBoard.Project([Record("task-1", status)], []).Items);

        Assert.Equal(column, card.Stage);
        Assert.Null(TaskBoard.StatusForMove(card, column));
    }

    [Fact]
    public async Task The_board_is_projected_from_ITasks_with_no_cap_and_no_seed_tasks()
    {
        await using var os = FakeOs();
        using var person = os.Edge.Enter(os.Edge.Person("local", "local", LocalBrain));
        var store = Ledger(os);
        for (var i = 1; i <= 30; i++)
        {
            await store.Create($"Task {i}");
        }

        var tasks = await os.Install<TasksApp>();

        Assert.Equal(30, tasks.App.Board.Items.Length);
        Assert.Contains(tasks.App.Board.Items, t => t.Title == "Task 30");
        Assert.DoesNotContain(tasks.App.Board.Items, t => t.Title.Contains("Reboot Tasks onto AggregateScreen", StringComparison.Ordinal));
        Assert.DoesNotContain("\"tasks\":[{", JsonSerializer.Serialize(tasks.App.State, RuntimeProtocol.OptionsFor(typeof(TasksWorkspaceState))), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Every_board_change_lands_in_ITasks_and_the_app_keeps_no_copy()
    {
        await using var os = FakeOs();
        using var person = os.Edge.Enter(os.Edge.Person("local", "local", LocalBrain));
        var tasks = await os.Install<TasksApp>();
        await tasks.Request("add-task", new TasksAddTask());
        var taskId = tasks.App.State.SelectedTaskId!;

        await Send(tasks, TasksApp.KanbanKey, new MoveCard(taskId, "review"));

        var stored = await Ledger(os).Read(taskId);
        Assert.Equal(TaskStatus.Waiting, stored?.Status);
        Assert.Empty(tasks.App.State.LegacyTasks);
    }

    [Fact]
    public async Task A_failed_task_dragged_to_Done_stays_failed_and_Clear_Done_never_brings_it_back()
    {
        await using var os = FakeOs();
        using var person = os.Edge.Enter(os.Edge.Person("local", "local", LocalBrain));
        var store = Ledger(os);
        var failed = await store.Transition((await store.Create("Broke")).TaskId, TaskStatus.Failed);
        var completed = await store.Transition((await store.Create("Shipped")).TaskId, TaskStatus.Completed);

        var tasks = await os.Install<TasksApp>();
        await Send(tasks, TasksApp.KanbanKey, new MoveCard(failed.TaskId, "done"));
        await tasks.Request("select", new TasksSelect(failed.TaskId));
        await tasks.Request("complete", new TasksComplete());
        Assert.Contains("already_completed", tasks.App.LastRejection!.Rules);

        await tasks.Request("clear-done", new TasksClearDone());
        await tasks.App.OnTasksChanged(new TasksChanged("*", TaskStatus.Completed));

        Assert.Equal(TaskStatus.Failed, (await store.Read(failed.TaskId))?.Status);
        Assert.Null(await store.Read(completed.TaskId));
        var card = Assert.Single(tasks.App.Board.Items);
        Assert.Equal((failed.TaskId, TaskStatus.Failed, "Failed"), (card.Id, card.Status, TaskBoard.StatusTitle(card)));
        Assert.Contains("Cleared 1 completed task(s).", tasks.App.State.Status, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_move_the_ledger_refuses_leaves_the_card_where_the_ledger_has_it()
    {
        await using var os = FakeOs();
        using var person = os.Edge.Enter(os.Edge.Person("local", "local", LocalBrain));
        var store = Ledger(os);
        var asked = await store.Ask((await store.Create("Pick a plan")).TaskId, new TaskAskPrompt("Which plan?", ["A", "B"]));

        var tasks = await os.Install<TasksApp>();
        await Send(tasks, TasksApp.KanbanKey, new MoveCard(asked.TaskId, "done"));

        Assert.Equal(TaskStatus.NeedsYou, (await store.Read(asked.TaskId))?.Status);
        Assert.Equal("review", tasks.App.Board.Find(asked.TaskId)?.Stage);
        Assert.Contains("Could not move 'Pick a plan'", tasks.App.State.Status, StringComparison.Ordinal);
    }

    // A Tasks app stored before ITasks was its one ledger kept its own list under "tasks". It is copied into the ledger once: copies of
    // ledger tasks and projected flows are skipped, nothing is deleted, and a second activation adds nothing.
    [Fact]
    public async Task Tasks_the_old_app_kept_are_imported_into_ITasks_once_and_left_in_place()
    {
        await using var os = FakeOs();
        using var person = os.Edge.Enter(os.Edge.Person("local", "local", LocalBrain));
        var store = Ledger(os);
        var mirrored = await store.Create("Already in the ledger", "Same text");

        var id = new NeuronId(LocalBrain, "app.tasks", "default");
        os.SeedStoredState(id, $$"""
            {"activeTab":"board","query":{},"selectedTaskId":null,"nextTaskSequence":5,
             "tasks":[
               {"id":"{{mirrored.TaskId}}","title":"Already in the ledger","stage":"backlog","owner":"owner","description":"Same text","tag":"Task","flowId":null},
               {"id":"task-7","title":"Kept only by the app","stage":"review","owner":"owner","description":"Local","tag":"Task","flowId":null},
               {"id":"task-8","title":"Finished locally","stage":"done","owner":"owner","description":"","tag":"Task","flowId":null},
               {"id":"local/flow.plan/1","title":"A flow card","stage":"in-progress","owner":"owner","description":"","tag":"Plan","flowId":"local/flow.plan/1"}]}
            """);

        var tasks = await os.Install<TasksApp>();
        await tasks.Request("open", new TasksOpen());
        var afterFirst = await store.List();
        await os.Deactivate(id);
        await os.Activate(id);
        await os.Get<IScreen>(id).Request("tasks.open");
        await os.Idle();
        var afterSecond = await store.List();

        Assert.Equal(3, afterFirst.Length);
        Assert.Equal(TaskStatus.Waiting, Assert.Single(afterFirst, t => t.Title == "Kept only by the app").Status);
        Assert.Equal(TaskStatus.Completed, Assert.Single(afterFirst, t => t.Title == "Finished locally").Status);
        Assert.DoesNotContain(afterFirst, t => t.Title == "A flow card");
        Assert.Equal(afterFirst.Select(t => t.TaskId), afterSecond.Select(t => t.TaskId));
        Assert.True(tasks.App.State.LegacyTasksImported);
        Assert.Equal(4, tasks.App.State.LegacyTasks.Length);
    }

    [Fact]
    public void The_legacy_import_skips_what_the_ledger_already_holds_so_running_it_again_adds_nothing()
    {
        var state = new TasksWorkspaceState
        {
            LegacyTasks = [new("task-1", "Draft spec", "backlog", Description: "v1"), new("task-2", "Ship", "done")],
        };

        var first = state.LegacyTasksMissingFrom([]);
        var imported = first.Select((t, i) => Record($"task-{10 + i}", TaskStatus.Queued) with { Title = t.Title, Description = t.Description }).ToArray();

        Assert.Equal(["Draft spec", "Ship"], first.Select(t => t.Title));
        Assert.Empty(state.LegacyTasksMissingFrom(imported));
    }

    // ── Control children (control.kanban, control.stepper, control.tabStrip, control.queryTable) ──
    // Tasks owns the board, the lifecycle, the tab and the selection; each child draws them from its props and only signals the
    // person's change, which Tasks follows, applies to its state and renders back as props.

    [Fact]
    public async Task The_board_is_a_kanban_child_whose_props_are_the_four_stages_and_the_visible_tasks()
    {
        await using var os = FakeOs();
        var tasks = await os.Install<TasksApp>();
        Assert.Empty(tasks.App.Board.Items);

        await tasks.Request("add-task", new TasksAddTask());
        var addedId = tasks.App.State.SelectedTaskId!;

        var board = PropsOf<KanbanProps>(tasks.App.Render(), TasksApp.KanbanKey);
        Assert.Equal(["backlog", "in-progress", "review", "done"], board.Columns.Select(c => c.Id));
        Assert.Equal(["Backlog", "In Progress", "Review", "Done"], board.Columns.Select(c => c.Title));
        Assert.Contains(board.Cards, c => c.Id == addedId && c.ColumnId == "backlog");
        Assert.Equal(tasks.App.Board.Items.Length, board.Cards.Count);
        Assert.DoesNotContain(Nodes(tasks.App.Render()).OfType<NeuronRef>(), n => n.Kind.StartsWith("ui.", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Moving_a_card_through_the_board_child_moves_the_task_and_redraws_board_and_stepper()
    {
        await using var os = FakeOs();
        var tasks = await os.Install<TasksApp>();
        await tasks.Request("add-task", new TasksAddTask());
        var taskId = tasks.App.State.SelectedTaskId!;

        await Send(tasks, TasksApp.KanbanKey, new MoveCard(taskId, "in-progress"));
        await Send(tasks, TasksApp.KanbanKey, new MoveCard(taskId, "review"));
        await Send(tasks, TasksApp.KanbanKey, new MoveCard(taskId, "done"));

        Assert.Equal(taskId, tasks.App.State.SelectedTaskId);
        Assert.Equal("done", tasks.App.SelectedTask?.Stage);
        var view = tasks.App.Render();
        Assert.Equal("done", PropsOf<KanbanProps>(view, TasksApp.KanbanKey).Cards.Single(c => c.Id == taskId).ColumnId);
        Assert.Equal(taskId, PropsOf<KanbanProps>(view, TasksApp.KanbanKey).SelectedCardId);
        Assert.Equal("done", PropsOf<StepperProps>(view, TasksApp.StepperKey).ActiveStepId);
    }

    [Fact]
    public async Task A_move_the_board_refuses_leaves_the_task_where_it_was()
    {
        await using var os = FakeOs();
        var tasks = await os.Install<TasksApp>();
        await tasks.Request("add-task", new TasksAddTask());
        var taskId = tasks.App.State.SelectedTaskId!;

        await Assert.ThrowsAsync<ActivationRefusedException>(() => Send(tasks, TasksApp.KanbanKey, new MoveCard(taskId, "nowhere")));
        await Assert.ThrowsAsync<ActivationRefusedException>(() => Send(tasks, TasksApp.KanbanKey, new MoveCard("no-such-task", "done")));

        Assert.Equal("backlog", tasks.App.Board.Items.Single(t => t.Id == taskId).Stage);
    }

    [Fact]
    public async Task Selecting_a_card_selects_the_task()
    {
        await using var os = FakeOs();
        var tasks = await os.Install<TasksApp>();
        await tasks.Request("add-task", new TasksAddTask());
        var firstId = tasks.App.State.SelectedTaskId!;
        await tasks.Request("add-task", new TasksAddTask());

        await Send(tasks, TasksApp.KanbanKey, new Select(firstId));

        Assert.Equal(firstId, tasks.App.State.SelectedTaskId);
        Assert.Equal(firstId, PropsOf<KanbanProps>(tasks.App.Render(), TasksApp.KanbanKey).SelectedCardId);
    }

    [Fact]
    public async Task Choosing_a_step_moves_the_selected_task_to_that_stage()
    {
        await using var os = FakeOs();
        var tasks = await os.Install<TasksApp>();
        await tasks.Request("add-task", new TasksAddTask());
        var taskId = tasks.App.State.SelectedTaskId!;
        await tasks.Request("select", new TasksSelect(taskId));

        var stepper = PropsOf<StepperProps>(tasks.App.Render(), TasksApp.StepperKey);
        Assert.Equal(["backlog", "in-progress", "review", "done"], stepper.Steps.Select(s => s.Id));
        Assert.Equal("backlog", stepper.ActiveStepId);
        Assert.Equal(StepperStatus.Active, stepper.Steps[0].Status);

        await Send(tasks, TasksApp.StepperKey, new Select("review"));

        Assert.Equal("review", tasks.App.SelectedTask?.Stage);
        var view = tasks.App.Render();
        Assert.Equal("review", PropsOf<StepperProps>(view, TasksApp.StepperKey).ActiveStepId);
        Assert.Equal([StepperStatus.Done, StepperStatus.Done, StepperStatus.Active, StepperStatus.Pending],
            PropsOf<StepperProps>(view, TasksApp.StepperKey).Steps.Select(s => s.Status));
        Assert.Equal("review", PropsOf<KanbanProps>(view, TasksApp.KanbanKey).Cards.Single(c => c.Id == taskId).ColumnId);
        await Assert.ThrowsAsync<ActivationRefusedException>(() => Send(tasks, TasksApp.StepperKey, new Select("shipped")));
    }

    [Fact]
    public async Task The_tab_strip_child_switches_between_board_table_and_approvals()
    {
        await using var os = FakeOs();
        var tasks = await os.Install<TasksApp>();
        await tasks.Request("add-task", new TasksAddTask());
        Assert.Equal("board", PropsOf<TabStripProps>(tasks.App.Render(), TasksApp.TabsKey).SelectedId);
        Assert.Equal(["board", "table", "approvals"], PropsOf<TabStripProps>(tasks.App.Render(), TasksApp.TabsKey).Items.Select(i => i.Id));

        await Send(tasks, TasksApp.TabsKey, new Select("approvals"));
        Assert.Equal("approvals", tasks.App.State.ActiveTab);
        Assert.Contains("Task Details", (await ReadView(tasks)).GetRawText(), StringComparison.Ordinal);

        await Send(tasks, TasksApp.TabsKey, new Select("table"));
        Assert.Equal("table", tasks.App.State.ActiveTab);
        Assert.Equal("table", PropsOf<TabStripProps>(tasks.App.Render(), TasksApp.TabsKey).SelectedId);
        Assert.NotNull(PropsOf<QueryTableProps>(tasks.App.Render(), TasksApp.TableKey));

        await tasks.Request("view", new TasksView("list"));
        Assert.Equal("list", tasks.App.State.ActiveTab);
        Assert.Equal("table", PropsOf<TabStripProps>(tasks.App.Render(), TasksApp.TabsKey).SelectedId);
        await Assert.ThrowsAsync<ActivationRefusedException>(() => Send(tasks, TasksApp.TabsKey, new Select("timeline")));
    }

    [Fact]
    public async Task Selecting_a_table_row_selects_its_task_by_id()
    {
        await using var os = FakeOs();
        var tasks = await os.Install<TasksApp>();
        await tasks.Request("add-task", new TasksAddTask());
        var firstId = tasks.App.State.SelectedTaskId!;
        await tasks.Request("add-task", new TasksAddTask());
        await tasks.Request("view", new TasksView("table"));

        var table = PropsOf<QueryTableProps>(tasks.App.Render(), TasksApp.TableKey);
        Assert.Equal(["id", "title", "stage", "owner", "tag"], table.Columns.Select(c => c.Id));
        Assert.Equal(tasks.App.Board.Items.Select(t => t.Id), table.Rows!.Select(r => r.Id));

        await Send(tasks, TasksApp.TableKey, new SelectRow(firstId));

        Assert.Equal(firstId, tasks.App.State.SelectedTaskId);
        Assert.Equal(firstId, PropsOf<QueryTableProps>(tasks.App.Render(), TasksApp.TableKey).SelectedRowId);
        await Assert.ThrowsAsync<ActivationRefusedException>(() => Send(tasks, TasksApp.TableKey, new SelectRow("no-such-task")));
    }

    [Fact]
    public async Task The_toolbar_and_inspector_buttons_still_add_advance_complete_and_clear()
    {
        await using var os = FakeOs();
        var tasks = await os.Install<TasksApp>();

        var before = tasks.App.Board.Items.Length;
        // Each press is the button's typed command, sent as /act sends it, by the person. A press sets off the ledger's TasksChanged,
        // which Tasks hears in a later turn, so each press waits for the OS to go idle before the fact looks at the app.
        using var person = tasks.OS.Edge.Enter(tasks.OS.Edge.Person("local", "local", LocalBrain));
        await Press(tasks, "tasks:add");
        Assert.Equal(before + 1, tasks.App.Board.Items.Length);
        var added = tasks.App.State.SelectedTaskId!;
        await Press(tasks, "tasks:advance");
        Assert.Equal("in-progress", tasks.App.SelectedTask?.Stage);
        await Press(tasks, "tasks:complete");
        Assert.Equal("done", tasks.App.SelectedTask?.Stage);
        await Press(tasks, "tasks:clear-done");

        Assert.DoesNotContain(tasks.App.Board.Items, t => t.Stage == "done");
        // The view the grain published, not a render from the fact's thread: the screen renders only inside its own turns.
        var published = (await tasks.Screen.Read())!.View.Deserialize<View>(RuntimeProtocol.OptionsFor(typeof(View)))!;
        Assert.DoesNotContain(PropsOf<KanbanProps>(published, TasksApp.KanbanKey).Cards, c => c.Id == added);
    }

    private static async Task Press(InstalledApp<TasksApp> tasks, string key)
    {
        await tasks.Screen.Click(key);
        await tasks.OS.Idle();
    }

    // ── Live Brain Flows, Timeline, Approvals & Synapse Studio Integration ───

    [Fact]
    public void BoardColumnsMapStatusesIntoFourCanonicalStages()
    {
        FlowView[] flows =
        [
            Flow("a", FlowStatus.Pending),
            Flow("b", FlowStatus.Running),
            Flow("c", FlowStatus.Waiting, waiting: WaitReason.Approval),
            Flow("d", FlowStatus.Blocked),
            Flow("e", FlowStatus.Completed),
            Flow("f", FlowStatus.Failed),
            Flow("g", FlowStatus.Cancelled),
        ];

        var columns = TaskBoard.Project([], flows).Columns(new FlowQuery(), flows);

        Assert.Equal(["backlog", "in-progress", "review", "done"], columns.Select(c => c.Id));
        Assert.Equal(["Task a", "Task d"], columns[0].Items.Select(i => i.Title));
        Assert.Equal(["Task b"], columns[1].Items.Select(i => i.Title));
        Assert.Equal(["Task c"], columns[2].Items.Select(i => i.Title));
        Assert.Equal(["Task e", "Task f", "Task g"], columns[3].Items.Select(i => i.Title));
    }

    [Fact]
    public void TimelineLaysFollowsWithLag()
    {
        var target = Flow("t", FlowStatus.Completed, started: T0, ended: T0.AddDays(2));
        var dependant = Flow("d", FlowStatus.Pending, started: T0, ended: T0.AddDays(1),
            relations: [new FlowRelation(target.FlowId, RelationKind.Follows, TimeSpan.FromDays(1))]);

        var bars = TasksWorkspaceState.Bars([target, dependant], T0.AddDays(3));

        var bar = Assert.Single(bars, b => b.FlowId == dependant.FlowId);
        Assert.Equal(T0.AddDays(3), bar.Start);
        Assert.Equal(T0.AddDays(4), bar.End);
    }

    [Fact]
    public void CardShowsStepsAsReadOnlyWithoutResolveAction()
    {
        var flow = Flow("c", FlowStatus.Waiting, waiting: WaitReason.Approval);
        var approval = new Approval("plan-1", ApprovalKind.FlowStep, flow.FlowId, "Approve plan", "Three subtasks", T0, T0.AddDays(2), flow.TraceId);

        var side = TasksApp.RenderSideCore(new TasksWorkspaceState("board", new FlowQuery(), flow.FlowId), [flow], [approval], null);

        var strings = Strings(side).ToArray();
        Assert.Contains("✓ draft", strings);
        Assert.Contains("● approve", strings);
        Assert.Contains("○ start", strings);
        Assert.Null(Assert.Single(Nodes(side).OfType<ApprovalCardNode>()).Resolve);
    }

    [Fact]
    public async Task NewTaskStartsPlanFlow()
    {
        await using var os = FakeOs();
        var tasks = await os.Install<TasksApp>();

        await tasks.Request("new", new TasksNew("Ship docs", "Write and publish the docs"));

        var started = Assert.Single(FakeFlows.Started);
        Assert.Equal(PlanFlow.Alias, started.Type);
        Assert.Equal("Ship docs", started.Title);
        Assert.Equal("Write and publish the docs", JsonDocument.Parse(started.InnerJson).RootElement.GetProperty("goal").GetString());
        Assert.Equal(started.Id, tasks.App.State.Selected);
    }

    [Fact]
    public void OpenTraceNavigatesToTheCreator()
    {
        var flow = Flow("c", FlowStatus.Running);
        var side = TasksApp.RenderSideCore(new TasksWorkspaceState("board", new FlowQuery(), flow.FlowId), [flow], [], null);

        var open = Assert.Single(Nodes(side).OfType<Button>(), b => b.Label == "Open trace").Intent;

        Assert.Equal(new Intent(IntentKind.OpenWindow, "os://window/open?app=creator&input=trace%2Ftrace-c"), open);
    }

    [Fact]
    public void FormFieldsAreTheAppsTextfieldNeurons()
    {
        var view = ScreenPreview.With<TasksApp, View>(app => app.Render());
        var names = Nodes(view).OfType<Field>().Select(f => f.Name).ToArray();
        Assert.Equal(["apps/tasks/title", "apps/tasks/description"], names);
    }

    [Fact]
    public async Task NewTaskFormDeliversTitleAndDescription()
    {
        using var person = IntoChat.OS.Tests.TestEdge.Authority.Enter(IntoChat.OS.Tests.TestEdge.Authority.Person("local", "local", LocalBrain));
        await using var os = FakeOs();
        var tasks = await os.Install<TasksApp>();

        await Field(tasks, "title", "Ship docs");
        await Field(tasks, "description", "Write and publish the docs");
        var start = Assert.Single(Nodes(tasks.App.Render()).OfType<Button>(), b => b.Label == "Start").Command!;
        Assert.Equal("tasks.new", start.Signal);
        await tasks.Request(start.Signal, CommandArgs.Of<TasksNew>(start));

        var started = Assert.Single(FakeFlows.Started);
        Assert.Equal("Ship docs", started.Title);
        Assert.Equal("Write and publish the docs", JsonDocument.Parse(started.InnerJson).RootElement.GetProperty("goal").GetString());
    }

    [Fact]
    public async Task CancelCallsFlowsAndPublishedBoardExposesNoCancelKey()
    {
        await using var os = FakeOs();
        FakeFlows.Views = [Flow("c", FlowStatus.Running)];
        var tasks = await os.Install<TasksApp>();
        await tasks.Request("open", new TasksOpen());
        await tasks.Request("select", new TasksSelect(FakeFlows.Views[0].FlowId));

        Assert.DoesNotContain(Nodes(tasks.App.Render()).OfType<Button>(), b => b.Key == "cancel");
        Assert.Contains(Nodes(tasks.App.Render()).OfType<Button>(), b => b.Key == $"open:{FakeFlows.Views[0].FlowId}");

        var cancel = Assert.Single(Nodes(tasks.App.RenderSide()).OfType<Button>(), b => b.Label == "Cancel").Command!;
        await tasks.Request(cancel.Signal, CommandArgs.Of<TasksCancel>(cancel));

        Assert.Equal(FakeFlows.Views[0].FlowId, Assert.Single(FakeFlows.Cancels));
    }

    [Fact]
    public async Task RefusedCancelShowsWhy()
    {
        await using var os = FakeOs();
        FakeFlows.Views = [Flow("c", FlowStatus.Waiting, waiting: WaitReason.Approval)];
        var flowId = FakeFlows.Views[0].FlowId;
        FakeFlows.CancelRefusal = $"flow {flowId} waits for a person at approve: only a person cancels it";
        var tasks = await os.Install<TasksApp>();
        await tasks.Request("open", new TasksOpen());

        await tasks.Request("cancel", new TasksCancel(flowId));

        Assert.Empty(FakeFlows.Cancels);
        Assert.Contains($"Could not cancel: {FakeFlows.CancelRefusal}", Strings(tasks.App.Render()));
    }

    [Fact]
    public async Task RelateAddsRelation()
    {
        using var person = IntoChat.OS.Tests.TestEdge.Authority.Enter(IntoChat.OS.Tests.TestEdge.Authority.Person("local", "local", LocalBrain));
        await using var os = FakeOs();
        FakeFlows.Views = [Flow("a", FlowStatus.Pending), Flow("b", FlowStatus.Running)];
        var tasks = await os.Install<TasksApp>();
        await tasks.Request("open", new TasksOpen());
        await tasks.Request("select", new TasksSelect(FakeFlows.Views[0].FlowId));

        // The side view that drew the two relation selects is published by nothing; its operations are the screen's signals.
        await tasks.Request("relate-kind", new TasksRelateKind("Follows"));
        await Field(tasks, "lag", "1");
        await tasks.Request("relate", new TasksRelate(FakeFlows.Views[0].FlowId, tasks.App.State.RelateKind, FakeFlows.Views[1].FlowId, tasks.App.State.Draft.Lag));

        var (flowId, relation) = Assert.Single(FakeFlows.Relations);
        Assert.Equal(FakeFlows.Views[0].FlowId, flowId);
        Assert.Equal(new FlowRelation(FakeFlows.Views[1].FlowId, RelationKind.Follows, TimeSpan.FromDays(1)), relation);
    }

    [Fact]
    public async Task ListFiltersByQuery()
    {
        using var person = IntoChat.OS.Tests.TestEdge.Authority.Enter(IntoChat.OS.Tests.TestEdge.Authority.Person("local", "local", LocalBrain));
        await using var os = FakeOs();
        FakeFlows.Views =
        [
            Flow("a", FlowStatus.Running) with { Owner = "ann" },
            Flow("b", FlowStatus.Running) with { Owner = "bob" },
            Flow("c", FlowStatus.Completed) with { Owner = "ann" },
        ];
        var tasks = await os.Install<TasksApp>();
        await tasks.Request("open", new TasksOpen());
        await tasks.Request("filter", new TasksFilter(Owner: "ann", Status: "Running"));

        await tasks.Request("view", new TasksView("table"));
        var row = Assert.Single(PropsOf<QueryTableProps>(tasks.App.Render(), TasksApp.TableKey).Rows!);
        Assert.Equal("Task a", row.Cells[1]);
    }

    [Fact]
    public async Task ShowSourceRendersUnitMetadataAndOrderedFiles()
    {
        await using var os = FakeOs();
        FakeFlows.Views = [Flow("unit1", FlowStatus.Completed, type: "flow.build")];
        FakeSynapses.Sources = [new DeployedSource("unit1", "h1", ["weather"], DeployStatus.Deployed, null, T0)];
        FakeSynapses.Files = new() { ["B.cs"] = "class B;", ["A.cs"] = "class A;" };
        FakeSynapses.SidecarFiles = new() { ["scenarios.json"] = "[]", ["spec.md"] = "# Weather" };
        var tasks = await os.Install<TasksApp>();
        await tasks.Request("open", new TasksOpen());

        await tasks.Request("show-source", new TasksShowSource(FakeFlows.Views[0].FlowId));

        var body = Assert.Single(Nodes(tasks.App.RenderSide()).OfType<Card>(), c => c.Title == "Source").Body!;
        Assert.Contains("unit1", body, StringComparison.Ordinal);
        Assert.Contains("h1", body, StringComparison.Ordinal);
        Assert.Contains("weather", body, StringComparison.Ordinal);
        var order = new[] { "--- spec.md ---", "--- A.cs ---", "--- B.cs ---", "--- scenarios.json ---" }
            .Select(marker => body.IndexOf(marker, StringComparison.Ordinal)).ToArray();
        Assert.All(order, index => Assert.True(index >= 0, body));
        Assert.Equal(order.Order(), order);
    }

    private static FlowView Unit(FlowStatus status, string? current, string[] done, WaitReason? waiting = null, string? waitingStep = null, string? plan = null, string? detail = null)
        => Flow("u", status, type: "flow.build") with
        {
            Steps = ["author", "draft", "verify", "deploy", "install"],
            Done = done,
            Current = current,
            WaitingFor = waiting,
            WaitingStep = waitingStep,
            ConfirmationPlanId = plan,
            Detail = detail,
        };

    [Fact]
    public void BuildFlowSideDiagnosticsCoverInstallConsentMissingConnectionAndFailedVerify()
    {
        var installFlow = Unit(FlowStatus.Waiting, "install", ["author", "draft", "verify", "deploy"], WaitReason.External, "install", "plan-i");
        var consent = new Approval("plan-i", ApprovalKind.SynapseStaged, "xwatch", "Install xwatch?", "Reads posts. Reads api.x.com.", T0, T0.AddDays(2), installFlow.TraceId);
        var installSide = TasksApp.RenderSideCore(new TasksWorkspaceState("board", new FlowQuery(), installFlow.FlowId), [installFlow], [consent], null);
        Assert.Contains("Reads posts. Reads api.x.com.", Strings(installSide));
        Assert.All(Nodes(installSide).OfType<ApprovalCardNode>(), card => Assert.Null(card.Resolve));

        var deployFlow = Unit(FlowStatus.Waiting, "deploy", ["author", "draft", "verify"], WaitReason.External, "deploy", detail: "connect http@1 for api.x.com");
        var deploySide = TasksApp.RenderSideCore(new TasksWorkspaceState("board", new FlowQuery(), deployFlow.FlowId), [deployFlow], [], null);
        var openConn = Assert.Single(Nodes(deploySide).OfType<Button>(), b => b.Key == "open-connections").Intent;
        Assert.Equal(new Intent(IntentKind.OpenSettings, "connections"), openConn);

        var verifyFlow = Unit(FlowStatus.Failed, "verify", ["author", "draft"],
            detail: "The unit did not pass verify.\nX.cs(3) SYN001: no\nscenario one failed\nscenario two failed\nscenario three failed");
        var verifySide = TasksApp.RenderSideCore(new TasksWorkspaceState("board", new FlowQuery(), verifyFlow.FlowId), [verifyFlow], [], null);
        var bar = Assert.Single(Nodes(verifySide).OfType<InfoBar>(), b => b.Title == "Verify failed");
        Assert.Equal("The unit did not pass verify.\nX.cs(3) SYN001: no\nscenario one failed\n(+2 more)", bar.Message);
    }

    [Fact]
    public async Task FlowsChangedRefreshesTheBoard()
    {
        using var person = IntoChat.OS.Tests.TestEdge.Authority.Enter(IntoChat.OS.Tests.TestEdge.Authority.Person("local", "local", LocalBrain));
        await using var os = FakeOs();
        var tasks = await os.Install<TasksApp>();
        await tasks.Request("open", new TasksOpen());
        FakeFlows.Views = [Flow("late", FlowStatus.Running)];

        await tasks.App.OnFlowsChanged(new FlowsChanged(FakeFlows.Views[0].FlowId));

        Assert.Contains("Task late", Strings(tasks.App.Render()));
        Assert.Contains(PropsOf<KanbanProps>(tasks.App.Render(), TasksApp.KanbanKey).Cards, c => c.Title == "Task late" && c.ColumnId == "in-progress");
    }

    [Fact]
    public async Task AskInoToChangeWritesUiFocus()
    {
        await using var os = FakeOs();
        FakeFlows.Views = [Flow("unit1", FlowStatus.Completed, type: "flow.build")];
        FakeSynapses.Sources = [new DeployedSource("unit1", "h1", ["weather"], DeployStatus.Deployed, null, T0)];
        var tasks = await os.Install<TasksApp>();

        await tasks.Request("ask-ino", new TasksAskIno(FakeFlows.Views[0].FlowId));

        var point = Assert.Single(FakeFocus.Points);
        Assert.Equal("window:ino", point.Target);
        Assert.Equal(FocusTone.Info, point.Tone);
        Assert.Equal("Change unit weather", point.Reason);
        Assert.Equal(new FocusAction("open", "ino"), point.Action);
    }

    [Fact]
    public async Task TasksShell_RendersSingleRowToolbarFullBleedKanbanAndTableWithZeroCommandBarClutter()
    {
        using var person = IntoChat.OS.Tests.TestEdge.Authority.Enter(IntoChat.OS.Tests.TestEdge.Authority.Person("local", "local", LocalBrain));
        await using var os = FakeOs();
        var engFlow = Flow("eng-1", FlowStatus.Running, type: "flow.engineer");
        FakeFlows.Views = [engFlow];
        var tasks = await os.Install<TasksApp>();
        await tasks.Request("open", new TasksOpen(FlowId: engFlow.FlowId));

        var view = tasks.App.Render();
        var shell = Assert.IsType<AppShellNode>(view.Root);
        Assert.Equal("tasks-shell", shell.Key);
        Assert.NotNull(shell.Sidebar);
        Assert.NotNull(shell.Inspector);

        // Single <=44px horizontal Row top bar with the tab strip child, filter chips, New Task, and Engineer/Creator deep-links
        var topRow = Assert.IsType<Row>(shell.Toolbar);
        var topNeuronRefs = Nodes(topRow).OfType<NeuronRef>().ToArray();
        Assert.Equal(TasksApp.TabsKey, ChildKey(Assert.Single(topNeuronRefs)));
        Assert.DoesNotContain(Nodes(view).OfType<NeuronRef>(), n => n.Kind != "child");

        var topButtons = Nodes(topRow).OfType<Button>().ToArray();
        Assert.Contains(topButtons, b => b.Key == "tasks:add" && b.Label == "New Task");
        Assert.Contains(topButtons, b => b.Key == "tasks:filter:all");
        Assert.Contains(topButtons, b => b.Key == "tasks:filter:running");

        var openIno = Assert.Single(topButtons, b => b.Key == "tasks:open-ino");
        Assert.Equal(AppSignals.OpenApp("ino", engFlow.FlowId), openIno.Intent);
        Assert.DoesNotContain(topButtons, b => b.Key == "tasks:open-creator");

        // Full-bleed Kanban body: Column with Extents = [1.0] and zero wrapper Card / HeaderBar clutter
        var boardCol = Assert.IsType<Column>(shell.Body);
        Assert.Equal([1.0], boardCol.Extents);
        var kanbanRef = Assert.IsType<NeuronRef>(Assert.Single(boardCol.Children));
        Assert.Equal(TasksApp.KanbanKey, ChildKey(kanbanRef));

        // Switch to Table tab -> full-bleed Table body: Column with Extents = [1.0]
        await tasks.Request("view", new TasksView("table"));
        var tableShell = Assert.IsType<AppShellNode>(tasks.App.Render().Root);
        var tableCol = Assert.IsType<Column>(tableShell.Body);
        Assert.Equal([1.0], tableCol.Extents);
        var tableRef = Assert.IsType<NeuronRef>(Assert.Single(tableCol.Children));
        Assert.Equal(TasksApp.TableKey, ChildKey(tableRef));
    }

    [Fact]
    public async Task TasksInspector_SurfacesFlowStagesShaBoundConfirmationsAndGitHubIssueTriageDrafts()
    {
        using var person = IntoChat.OS.Tests.TestEdge.Authority.Enter(IntoChat.OS.Tests.TestEdge.Authority.Person("local", "local", LocalBrain));
        await using var os = FakeOs();
        os.Register<FakeGitHubRepository>();

        const string commitSha = "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa";
        var planId = $"app:engineer:eng-01:{commitSha}";
        await os.Get<IConfirmationRequests>(IConfirmationRequests.Of(LocalBrain)).Request(
            new ConfirmationPlan(planId, ConfirmationAction.Other, false, "Publish Draft PR #42?", "Verified worktree candidate w1", "Publish", "Hold", "intochat/intochat")
            {
                RequiresPerson = true,
            });
        FakeGitHubRepository.Drafts =
        [
            new IssueCommentPreview(
                "draft-issue-42",
                42,
                "Triaged crash in grain timer; assigning p0 label.",
                ["bug", "p0"],
                DateTimeOffset.UtcNow.AddMinutes(10),
                "intochat/intochat"),
        ];
        var waitingFlow = Flow("eng-01", FlowStatus.Waiting, type: "flow.engineer", waiting: WaitReason.Approval) with
        {
            ConfirmationPlanId = planId,
        };
        FakeFlows.Views = [waitingFlow];

        var tasks = await os.Install<TasksApp>();
        await tasks.Request("open", new TasksOpen(FlowId: waitingFlow.FlowId));

        var shell = Assert.IsType<AppShellNode>(tasks.App.Render().Root);
        var inspectorNodes = Nodes(shell.Inspector).ToArray();
        var inspectorText = Strings(shell.Inspector).ToArray();

        // 1. Flow stages & Stepper inside collapsible right inspector
        Assert.Contains(inspectorNodes.OfType<NeuronRef>(), n => ChildKey(n) == TasksApp.StepperKey);
        Assert.Contains(inspectorNodes.OfType<JobCardNode>(), j => j.Title == waitingFlow.Title);

        // 2. SHA-bound confirmation details + human Person rule reminder
        var approvalCard = Assert.Single(inspectorNodes.OfType<ApprovalCardNode>(), c => c.Id == planId);
        Assert.Null(approvalCard.Resolve);
        Assert.Contains(approvalCard.Rows, r => r.Label == "Bound SHA" && r.NewValue == commitSha);
        Assert.Contains(inspectorText, s => s.Contains("Only you can confirm this", StringComparison.Ordinal));

        // 3. Pending GitHub issue triage comment draft discovered from connection/github/main
        var draftCard = Assert.Single(inspectorNodes.OfType<DraftCardNode>(), d => d.Id == "draft-issue-42");
        Assert.Equal("intochat/intochat #42", draftCard.To);
        Assert.Contains("Triaged crash", draftCard.Body, StringComparison.Ordinal);
        Assert.Contains("bug, p0", draftCard.Subject, StringComparison.Ordinal);
    }

    [Fact]
    public async Task TasksNavigationLifecycle_SupportsTypedNavigateToDeepLinkTransitionAndDraftGuardedDeparture()
    {
        var ct = TestContext.Current.CancellationToken;
        using var person = IntoChat.OS.Tests.TestEdge.Authority.Enter(IntoChat.OS.Tests.TestEdge.Authority.Person("local", "local", LocalBrain));
        await using var os = FakeOs();
        var flow = Flow("nav-1", FlowStatus.Running);
        FakeFlows.Views = [flow];
        var tasks = await os.Install<TasksApp>();

        await tasks.App.NavigateToAsync(
            new TasksNavArgs(FlowId: flow.FlowId, Tab: "approvals"),
            "app.engineer",
            ViewTransition.SharedAxisX,
            null,
            ct);

        Assert.Equal(flow.FlowId, tasks.App.SelectedFlowId);
        Assert.Equal("approvals", tasks.App.State.ActiveTab);
        var shell = Assert.IsType<AppShellNode>(tasks.App.Render().Root);
        Assert.Equal(ViewTransition.SharedAxisX, shell.Transition);

        // Clean departure succeeds when Draft is empty
        Assert.True(await tasks.App.TryNavigateFromAsync(new NavigationDeparture("app.engineer"), ct));

        // Unsaved draft blocks unforced departure with declarative Rule rejection, while Force: true succeeds
        await Field(tasks, "title", "Unsaved architecture task");
        Assert.False(await tasks.App.TryNavigateFromAsync(new NavigationDeparture("app.engineer", Force: false), ct));
        Assert.NotNull(tasks.App.LastRejection);
        Assert.Contains("unsaved_task_draft", tasks.App.LastRejection!.Rules);

        Assert.True(await tasks.App.TryNavigateFromAsync(new NavigationDeparture("app.engineer", Force: true), ct));
    }

    [Fact]
    public async Task IssueTriageDraftActions_RenderButtonsInInspectorAndApprovalsTabAndApprovePostsCommentWithPersonAuthority()
    {
        using var person = IntoChat.OS.Tests.TestEdge.Authority.Enter(IntoChat.OS.Tests.TestEdge.Authority.Person("local", "local", LocalBrain));
        await using var os = FakeOs();
        os.Register<FakeGitHubRepository>();

        const string previewId = "draft-approve-101";
        FakeGitHubRepository.Drafts =
        [
            new IssueCommentPreview(
                previewId,
                101,
                "Null guard needed on grain activation path.",
                ["bug", "triage"],
                DateTimeOffset.UtcNow.AddMinutes(10),
                "intochat/intochat"),
        ];

        var tasks = await os.Install<TasksApp>();
        await tasks.Request("open", new TasksOpen());

        // 1. On Board tab: body stays 100% full-bleed kanban child ([1.0]) and right inspector renders the 3 triage action buttons + Studio deep-link
        var boardShell = Assert.IsType<AppShellNode>(tasks.App.Render().Root);
        var boardCol = Assert.IsType<Column>(boardShell.Body);
        Assert.Equal([1.0], boardCol.Extents);
        Assert.Equal(TasksApp.KanbanKey, ChildKey(Assert.IsType<NeuronRef>(Assert.Single(boardCol.Children))));

        var inspectorButtons = Nodes(boardShell.Inspector).OfType<Button>().ToArray();
        Assert.Contains(inspectorButtons, b => b.Key == $"tasks:approve-issue-draft:{previewId}");
        Assert.Contains(inspectorButtons, b => b.Key == $"tasks:dismiss-issue-draft:{previewId}");
        Assert.Contains(inspectorButtons, b => b.Key == $"tasks:escalate-issue:{previewId}");
        var openStudioBtn = Assert.Single(inspectorButtons, b => b.Key == $"tasks:open-engineer-issue:{previewId}");
        Assert.Equal(TasksApp.BuildEngineerIssueIntent("intochat/intochat", 101), openStudioBtn.Intent);

        // 2. On Approvals tab: main center stage renders the canonical action buttons with zero duplicate keys across the shell
        await tasks.Request("view", new TasksView("approvals"));
        var approvalsShell = Assert.IsType<AppShellNode>(tasks.App.Render().Root);
        var approvalsBodyButtons = Nodes(approvalsShell.Body).OfType<Button>().ToArray();
        Assert.Contains(approvalsBodyButtons, b => b.Key == $"tasks:approve-issue-draft:{previewId}");
        Assert.Contains(approvalsBodyButtons, b => b.Key == $"tasks:dismiss-issue-draft:{previewId}");
        Assert.Contains(approvalsBodyButtons, b => b.Key == $"tasks:escalate-issue:{previewId}");
        Assert.Contains(approvalsBodyButtons, b => b.Key == $"tasks:open-engineer-issue:{previewId}");

        var liveGraph = AggregateExplorer<TasksWorkspaceState>.ExploreScreen(tasks.App, maxStates: 32).EnsureHealthy();
        Assert.Empty(liveGraph.Violations);

        // 3. Dispatching TasksApproveIssueDraft posts comment + labels via IRepository.CommentOnIssue under Person provenance and clears the draft
        await tasks.Request(
            "approve-issue-draft",
            new TasksApproveIssueDraft("connection/github/main", 101, previewId));

        var posted = Assert.Single(FakeGitHubRepository.CommentsPosted);
        Assert.Equal(previewId, posted.Request.PreviewId);
        Assert.Equal($"tasks-approve:{previewId}", posted.Request.RequestId);
        Assert.Equal(101, posted.Request.IssueNumber);
        Assert.IsType<DigitalBrain.Access.Actor.Person>(posted.CallerActor);

        Assert.Empty(FakeGitHubRepository.Drafts);
        Assert.DoesNotContain(Nodes(tasks.App.Render()).OfType<DraftCardNode>(), d => d.Id.Contains(previewId, StringComparison.Ordinal));
        Assert.Contains("Approved & posted triage comment on issue #101 (labels: bug, triage).", tasks.App.State.Status, StringComparison.Ordinal);
    }

    [Fact]
    public async Task IssueTriageDraftDismiss_RemovesPendingDraftWithoutPostingToGitHub()
    {
        using var person = IntoChat.OS.Tests.TestEdge.Authority.Enter(IntoChat.OS.Tests.TestEdge.Authority.Person("local", "local", LocalBrain));
        await using var os = FakeOs();
        os.Register<FakeGitHubRepository>();

        const string previewId = "draft-dismiss-102";
        FakeGitHubRepository.Drafts =
        [
            new IssueCommentPreview(
                previewId,
                102,
                "Duplicate report of #88.",
                ["duplicate"],
                DateTimeOffset.UtcNow.AddMinutes(10),
                "intochat/intochat"),
        ];

        var tasks = await os.Install<TasksApp>();
        await tasks.Request("open", new TasksOpen());
        Assert.Contains(Nodes(tasks.App.Render()).OfType<Button>(), b => b.Key == $"tasks:dismiss-issue-draft:{previewId}");

        await tasks.Request(
            "dismiss-issue-draft",
            new TasksDismissIssueDraft("connection/github/main", previewId));

        Assert.Equal([previewId], FakeGitHubRepository.DismissedPreviewIds);
        Assert.Empty(FakeGitHubRepository.CommentsPosted);
        Assert.Empty(FakeGitHubRepository.Drafts);
        Assert.DoesNotContain(Nodes(tasks.App.Render()).OfType<DraftCardNode>(), d => d.Id.Contains(previewId, StringComparison.Ordinal));
        Assert.Contains($"Dismissed issue triage draft '{previewId}'.", tasks.App.State.Status, StringComparison.Ordinal);
    }

    [Fact]
    public async Task IssueTriageEscalate_ReadsIssueStartsEngineerRunLinksStudioIntentAndPreservesFullBleedAndExplorerHealth()
    {
        using var person = IntoChat.OS.Tests.TestEdge.Authority.Enter(IntoChat.OS.Tests.TestEdge.Authority.Person("local", "local", LocalBrain));
        await using var os = FakeOs();
        os.Register<FakeGitHubRepository>();

        const string previewId = "draft-escalate-103";
        FakeGitHubRepository.Drafts =
        [
            new IssueCommentPreview(
                previewId,
                103,
                "Race condition in timer callback.",
                ["bug", "p1"],
                DateTimeOffset.UtcNow.AddMinutes(10),
                "intochat/intochat"),
        ];

        var tasks = await os.Install<TasksApp>();
        await tasks.Request("open", new TasksOpen());

        await tasks.Request(
            "escalate-issue",
            new TasksEscalateIssue("connection/github/main", "intochat/intochat", 103, previewId));

        Assert.Equal([103], FakeGitHubRepository.ReadIssueNumbers);
        var (delegation, startedFlowId) = Assert.Single(FakeFlows.EngineerRuns);
        Assert.Equal("intochat/intochat", delegation.RepoSlug);
        Assert.True(delegation.RequirePlanRatification);
        Assert.Contains("#103", delegation.Goal, StringComparison.Ordinal);
        Assert.Contains("Scheduler race when grain deactivates", delegation.Goal, StringComparison.Ordinal);
        Assert.Contains(IssueRead.UntrustedEvidenceHeader, delegation.Goal, StringComparison.Ordinal);

        Assert.Equal(startedFlowId, tasks.App.SelectedFlowId);
        Assert.Equal(startedFlowId, tasks.App.State.FindEscalatedFlowId(previewId, "intochat/intochat", 103));

        var renderedButtons = Nodes(tasks.App.Render()).OfType<Button>().ToArray();
        var openStudioIssueBtn = Assert.Single(renderedButtons, b => b.Key == $"tasks:open-engineer-issue:{previewId}");
        Assert.Equal(
            AppSignals.OpenApp(
                "tasks",
                new StudioNavArgs(
                    TargetId: "intochat/intochat#103",
                    Lens: "plan",
                    FlowId: startedFlowId)),
            openStudioIssueBtn.Intent);

        // Verify Board and Table remain 100% full-bleed ([1.0]) and AggregateExplorer stays 0-violation healthy
        var boardShell = Assert.IsType<AppShellNode>(tasks.App.Render().Root);
        Assert.Equal([1.0], Assert.IsType<Column>(boardShell.Body).Extents);

        await tasks.Request("view", new TasksView("table"));
        var tableShell = Assert.IsType<AppShellNode>(tasks.App.Render().Root);
        Assert.Equal([1.0], Assert.IsType<Column>(tableShell.Body).Extents);

        var graph = AggregateExplorer<TasksWorkspaceState>.ExploreScreen(tasks.App, maxStates: 32).EnsureHealthy();
        Assert.Empty(graph.Violations);
    }

    // Types into the field keyed <paramref name="key"/> as the client does: after a pause, the field's command, with the typed text
    // as its value, is posted to /act. The screen keeps the text in its draft.
    private static async Task Field(InstalledApp<TasksApp> tasks, string key, string value)
    {
        var field = Nodes(tasks.App.RenderSide()).Concat(Nodes(tasks.App.Render())).OfType<Field>().First(f => f.Key == key);
        var command = Assert.IsType<Command>(field.OnSubmit);
        var os = tasks.OS;
        using var person = os.Edge.Current is null ? os.Edge.Enter(os.Edge.Person("local", "local", LocalBrain)) : null;
        var result = await IntoChat.OS.Modules.Flutter.AppUiEndpoints.Act(new("local/apps/tasks", command.Target, command.Signal, command.Args, value),
            new Proxies(os), LocalBrain.Value, TestContext.Current.CancellationToken, os.Edge.Current);
        Assert.Equal(Microsoft.AspNetCore.Http.StatusCodes.Status200OK, Assert.IsAssignableFrom<Microsoft.AspNetCore.Http.IStatusCodeHttpResult>(result).StatusCode);
        await os.Idle();
    }

    private sealed class Proxies(TestOS os) : INeuronProxies
    {
        public T Get<T>(NeuronId id) where T : class => os.Get<T>(id);
    }

    private static TaskRecord Record(string id, TaskStatus status)
        => new(id, $"Title {id}", "", status, "owner", "Task", T0, T0);

    private static ITasks Ledger(TestOS os) => os.Get<ITasks>(ITasks.Key(LocalBrain));

    private static TestOS FakeOs()
    {
        FakeFlows.Reset();
        FakeGitHubRepository.Reset();
        FakeFocus.Points.Clear();
        FakeSynapses.Sources = [];
        FakeSynapses.SidecarFiles = [];
        FakeSynapses.Files = [];
        var os = TestOS.Local();
        os.Register<FakeFlows>();
        os.Register<FakeEngineerRuns>();
        os.Register<FakeApprovals>();
        os.Register<FakeFocus>();
        os.Register<FakeSynapses>();
        os.Register<IntoChat.OS.Modules.Apps.Tasks.TasksNeuron>();
        // Tasks mounts the UI module's control neurons as its children and follows their signals.
        os.Register(typeof(UiModule).Assembly);
        return os;
    }

    // A command to Tasks' child `key`, sent through Tasks' gate as the person, as the client's /act does.
    private static async Task Send(InstalledApp<TasksApp> tasks, string key, Signal command)
    {
        var alias = command.GetType().GetCustomAttributes(typeof(SignalAttribute), false).Cast<SignalAttribute>().Single().Alias;
        using (tasks.OS.Edge.Enter(tasks.OS.Edge.Person("local", "local", LocalBrain)))
        {
            await tasks.Screen.Dispatch(new Command(key, alias, JsonSerializer.SerializeToElement(command, command.GetType(), JsonSerializerOptions.Web)));
        }
        await tasks.OS.Idle();
    }

    private static async Task<JsonElement> ReadView(InstalledApp<TasksApp> tasks)
    {
        using var person = tasks.OS.Edge.Enter(tasks.OS.Edge.Person("local", "local", LocalBrain));
        return (await tasks.Screen.Read())!.View;
    }

    private static string ChildKey(NeuronRef child)
    {
        Assert.Equal("child", child.Kind);
        return child.NeuronUri[(child.NeuronUri.LastIndexOf('/') + 1)..];
    }

    // The props Tasks drew for its child `key`.
    private static T PropsOf<T>(View view, string key) where T : ControlProps
    {
        var child = Assert.Single(Nodes(view).OfType<NeuronRef>(), n => n.Kind == "child" && ChildKey(n) == key);
        return child.Props!.Value.Deserialize<T>(JsonSerializerOptions.Web)!;
    }

    private static IEnumerable<Node> Nodes(object? value) => value switch
    {
        null or string => [],
        Node node => [node, .. node.GetType().GetProperties().Where(p => p.GetIndexParameters().Length == 0).SelectMany(p => Nodes(p.GetValue(node)))],
        View view => Nodes(view.Root),
        System.Collections.IEnumerable items => items.Cast<object?>().SelectMany(Nodes),
        _ => [],
    };

    private static IEnumerable<string> Strings(object? value) => value switch
    {
        null => [],
        string text => [text],
        System.Collections.IEnumerable items => items.Cast<object?>().SelectMany(Strings),
        Node or View or JobStepNode => value.GetType().GetProperties().Where(p => p.GetIndexParameters().Length == 0).SelectMany(p => Strings(p.GetValue(value))),
        _ => [],
    };

    [Neuron("flows")]
    private sealed class FakeFlows : Neuron, IFlows
    {
        public static List<(string Type, string Title, string InnerJson, string Id)> Started { get; } = [];
        public static List<(EngineerDelegationRequest Request, string FlowId)> EngineerRuns { get; } = [];
        public static FlowView[] Views { get; set; } = [];
        public static List<string> Cancels { get; } = [];
        public static List<(string FlowId, FlowRelation Relation)> Relations { get; } = [];
        public static string? CancelRefusal { get; set; }

        public static void Reset()
        {
            Started.Clear();
            EngineerRuns.Clear();
            Cancels.Clear();
            Relations.Clear();
            Views = [];
            CancelRefusal = null;
        }

        public Task<FlowView[]> List(FlowQuery query, CancellationToken ct = default) => Task.FromResult(Views);
        public Task<FlowView?> Read(string flowId, CancellationToken ct = default) => Task.FromResult(Views.FirstOrDefault(v => v.FlowId == flowId));

        public Task<string> Start(string type, string title, string? parentFlowId, string innerJson, CancellationToken ct = default, string? flowId = null)
        {
            var id = $"local/{type}/{Started.Count + 1}";
            Started.Add((type, title, innerJson, id));
            return Task.FromResult(id);
        }

        public Task Resume(string flowId, string step, WaitOutcome outcome, CancellationToken ct = default) => Task.CompletedTask;

        public Task Cancel(string flowId, string reason, CancellationToken ct = default)
        {
            if (CancelRefusal is { } message)
            {
                throw new DigitalBrain.Rules.RuleViolationException(new DigitalBrain.Rules.Rejected("Cancel", ["apps.flows-person-cancels-approval-wait"], [message]));
            }

            Cancels.Add(flowId);
            return Task.CompletedTask;
        }

        public Task Relate(string flowId, FlowRelation relation, CancellationToken ct = default)
        {
            Relations.Add((flowId, relation));
            return Task.CompletedTask;
        }
    }

    [Neuron("engineer.runs")]
    private sealed class FakeEngineerRuns : Neuron, IEngineerRuns
    {
        public Task<EngineerRunSummary> StartEngineerRun(EngineerDelegationRequest request, CancellationToken ct = default)
        {
            var runId = $"eng-run-{FakeFlows.EngineerRuns.Count + 1}";
            var flowId = $"local/{IEngineerRuns.EngineerFlow}/{runId}";
            FakeFlows.EngineerRuns.Add((request, flowId));
            return Task.FromResult(new EngineerRunSummary(
                Ok: true,
                FlowId: flowId,
                RunId: runId,
                RepoSlug: request.RepoSlug,
                Goal: request.Goal,
                Backend: request.Backend,
                ParallelInstances: request.ParallelInstances,
                Status: FlowStatus.Running,
                CurrentStage: "brainstorm-and-plan",
                CompletedStages: [],
                ConfirmationPlanId: null,
                TraceId: $"trace-{runId}",
                WinningCommitSha: null,
                PushedRef: null,
                PullRequestUrl: null,
                EngineerAppUri: $"os://window/open?app=engineer&input={flowId}",
                TasksBoardUri: $"os://window/open?app=tasks&input={flowId}",
                Plan: null,
                Instances: [],
                DiagnosticsAndTraces: [],
                SummaryText: $"Started {flowId}"));
        }

        public Task<EngineerRunSummary> InspectEngineerRun(string? flowId = null, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<EngineerRunSummary> SelectEngineerCandidate(string flowId, int candidateIndex, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<EngineerRunSummary> RatifyEngineerPlan(string flowId, string[]? approvedCleanupTargets = null, EngineerTaskSlice[]? slices = null, CancellationToken ct = default) => throw new NotSupportedException();
    }

    [Neuron("approvals")]
    private sealed class FakeApprovals : Neuron, IApprovals
    {
        public Task<IReadOnlyList<Approval>> Pending(CancellationToken ct = default) => Task.FromResult<IReadOnlyList<Approval>>([]);
    }

    [Neuron("ino.focus")]
    private sealed class FakeFocus : Neuron, IFocus
    {
        public static List<Focus> Points { get; } = [];

        public Task<InoToolResult> Point(string target, FocusTone tone, string reason, FocusAction? action = null)
        {
            Points.Add(new Focus(target, tone, reason, action));
            return Task.FromResult(new InoToolResult("Pointed."));
        }

        public Task<InoToolResult> Clear() => Task.FromResult(new InoToolResult("Cleared."));
        public Task<InoToolResult> Show(string title, string node) => Task.FromResult(new InoToolResult("Shown."));
    }

    [Neuron("ino.synapses")]
    private sealed class FakeSynapses : Neuron, ISynapseStudio
    {
        public static DeployedSource[] Sources { get; set; } = [];
        public static Dictionary<string, string> SidecarFiles { get; set; } = [];
        public static Dictionary<string, string> Files { get; set; } = [];

        public Task<InoToolResult> Check(string source) => Task.FromResult(new InoToolResult(""));
        public Task<InoToolResult> Deploy(string alias, string source) => Task.FromResult(new InoToolResult(""));
        public Task<UnitDeployResult> DeployFiles(string alias, IReadOnlyDictionary<string, string> files, IReadOnlyDictionary<string, string> bindings)
            => Task.FromResult(new UnitDeployResult(true, "", DeployStatus.Deployed, null, new Dictionary<string, InstallOutcome>()));
        public Task<Dictionary<string, string>> Sidecars(string alias) => Task.FromResult(SidecarFiles);
        public Task<Dictionary<string, string>> SourceFiles(string alias) => Task.FromResult(Files);
        public Task<InoToolResult> Failures(string alias) => Task.FromResult(new InoToolResult($"{alias} has no recorded failures.", Ok: true));
        public Task<InoToolResult> Retire(string alias) => Task.FromResult(new InoToolResult(""));
        public Task<DeployedSource[]> List() => Task.FromResult(Sources);
    }

    [Neuron("github")]
    private sealed class FakeGitHubRepository : Neuron, IRepository
    {
        public static IssueCommentPreview[] Drafts { get; set; } = [];
        public static List<(CommentOnIssueRequest Request, DigitalBrain.Access.Actor? CallerActor)> CommentsPosted { get; } = [];
        public static List<string> DismissedPreviewIds { get; } = [];
        public static List<int> ReadIssueNumbers { get; } = [];

        public static void Reset()
        {
            Drafts = [];
            CommentsPosted.Clear();
            DismissedPreviewIds.Clear();
            ReadIssueNumbers.Clear();
        }

        public Task<RepositoryView> Refresh(RefreshRepository request) => throw new NotSupportedException();
        public Task<RepositoryView> Read() => throw new NotSupportedException();
        public Task<PullRequestRead> ReadPullRequest(ReadPullRequest query, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<PullRequestsRead> ReadPullRequests() => throw new NotSupportedException();
        public Task<ReviewEvidenceRead> ReadReviewEvidence(ReadReviewEvidence query, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<RequiredChecksRead> ReadRequiredChecks(CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task PushBranch(PushBranchRequest request) => throw new NotSupportedException();
        public Task<PullRequestView> CreatePullRequest(CreatePullRequest request) => throw new NotSupportedException();
        public Task ReplyToReviewComment(ReplyReviewComment request) => throw new NotSupportedException();
        public Task MergePullRequest(MergePullRequest request) => throw new NotSupportedException();

        public Task<IssueRead> ReadIssue(ReadIssue query, CancellationToken cancellationToken = default)
        {
            ReadIssueNumbers.Add(query.Number);
            var snapshot = new IssueSnapshot(
                Number: query.Number,
                Title: "Scheduler race when grain deactivates",
                Body: "Stack trace in grain timer callback.",
                Url: $"https://github.com/intochat/intochat/issues/{query.Number}",
                IsOpen: true,
                Author: "octocat",
                Labels: ["bug"],
                CommentCount: 2,
                ObservedAt: DateTimeOffset.UtcNow,
                CreatedAt: DateTimeOffset.UtcNow,
                UpdatedAt: DateTimeOffset.UtcNow,
                Revision: $"rev-{query.Number}",
                RepositoryId: 4242);
            var fenced = IssueRead.FenceUntrustedBody("intochat", "intochat", 4242, snapshot);
            return Task.FromResult(new IssueRead(snapshot with { Body = fenced }, fenced));
        }

        public Task<IssueCommentResult> CommentOnIssue(CommentOnIssueRequest request, CancellationToken cancellationToken = default)
        {
            CommentsPosted.Add((request, Context.Caller?.Actor));
            var matched = !string.IsNullOrWhiteSpace(request.PreviewId)
                ? Drafts.FirstOrDefault(d => string.Equals(d.PreviewId, request.PreviewId, StringComparison.Ordinal))
                : null;
            var issueNum = request.IssueNumber > 0 ? request.IssueNumber : (matched?.IssueNumber ?? 1);
            var labels = request.Labels ?? matched?.SuggestedLabels ?? [];
            if (matched is not null)
            {
                Drafts = Drafts.Where(d => !string.Equals(d.PreviewId, matched.PreviewId, StringComparison.Ordinal)).ToArray();
            }

            return Task.FromResult(new IssueCommentResult(
                issueNum,
                9001,
                $"https://github.com/intochat/intochat/issues/{issueNum}#issuecomment-9001",
                labels,
                request.RequestId ?? "req-1",
                Deduplicated: false));
        }

        public Task<bool> DismissIssueDraft(string previewId, CancellationToken cancellationToken = default)
        {
            DismissedPreviewIds.Add(previewId);
            var next = Drafts.Where(d => !string.Equals(d.PreviewId, previewId, StringComparison.Ordinal)).ToArray();
            var removed = next.Length != Drafts.Length;
            Drafts = next;
            return Task.FromResult(removed);
        }

        public Task<IssueCommentPreview[]> ReadPendingIssueDrafts() => Task.FromResult(Drafts);
    }
}
