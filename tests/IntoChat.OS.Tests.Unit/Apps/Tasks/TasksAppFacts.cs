using System.Text.Json;
using DigitalBrain;
using DigitalBrain.Invocation;
using DigitalBrain.Neurons;
using DigitalBrain.Testing;
using DigitalBrain.UI;
using DigitalBrain.UI.Commands;
using DigitalBrain.Units;
using IntoChat.OS.Apps.Tasks;
using IntoChat.OS.Modules.Apps;
using IntoChat.OS.Modules.Apps.Approvals;
using IntoChat.OS.Modules.Apps.Tasks;
using IntoChat.OS.Modules.UI;
using IntoChat.OS.UI;
using TaskStatus = IntoChat.OS.Modules.Apps.Tasks.TaskStatus;

namespace IntoChat.OS.Apps.Tests.Unit.Tasks;

[Collection(nameof(TasksAppFacts))]
public sealed class TasksAppFacts
{
    private static readonly DateTimeOffset T0 = new(2026, 11, 1, 9, 0, 0, TimeSpan.Zero);
    private static readonly BrainId LocalBrain = new("local");

    [Fact]
    public async Task TasksWorkspaceLedgerProjectionAndImportInvariants()
    {
        TasksWorkspaceState_AggregateExplorer_UnfoldsHealthyGraphAndRuleGuards();
        Board_rules_and_intra_column_moves_preserve_status_and_refuse_invalid_actions();
        await The_board_is_projected_from_ITasks_with_no_cap_and_no_seed_tasks();
        await Every_board_change_lands_in_ITasks_and_the_app_keeps_no_copy();
        await A_failed_task_dragged_to_Done_stays_failed_and_Clear_Done_never_brings_it_back();
        await A_move_the_ledger_refuses_leaves_the_card_where_the_ledger_has_it();
        await Tasks_the_old_app_kept_are_imported_into_ITasks_once_and_left_in_place();
        The_legacy_import_skips_what_the_ledger_already_holds_so_running_it_again_adds_nothing();
    }

    private static void TasksWorkspaceState_AggregateExplorer_UnfoldsHealthyGraphAndRuleGuards()
    {
        var graph = AggregateExplorer<TasksWorkspaceState>.ExploreScreen<TasksApp>(maxStates: 32).EnsureHealthy();

        Assert.True(graph.IsHealthy, string.Join("\n", graph.Violations));
        Assert.Contains(graph.States, s => s.State.ActiveTab == "board");
        Assert.Contains(graph.States, s => s.State.ActiveTab == "list");
        Assert.Contains(graph.States, s => s.State.ActiveTab == "details");
    }

    private static void Board_rules_and_intra_column_moves_preserve_status_and_refuse_invalid_actions()
    {
        var board = TaskBoard.Project([Record("task-1", TaskStatus.Completed)]);
        Assert.True(TaskBoard.ValidStageColumn("unknown-lane").Broken);
        Assert.True(board.TaskExists("non-existent").Broken);
        Assert.False(board.IsLedgerTask("task-1").Broken);
        Assert.True(board.CanAdvance("task-1").Broken);
        Assert.True(board.CanComplete("task-1").Broken);
        Assert.False(board.HasCompletedTasks().Broken);
        Assert.True(TaskBoard.Project([Record("task-2", TaskStatus.Failed)]).HasCompletedTasks().Broken);

        foreach (var (status, column) in new[]
        {
            (TaskStatus.Failed, "done"),
            (TaskStatus.NeedsYou, "review"),
            (TaskStatus.Waiting, "review"),
            (TaskStatus.Completed, "done"),
        })
        {
            var card = Assert.Single(TaskBoard.Project([Record("task-1", status)]).Items);
            Assert.Equal(column, card.Stage);
            Assert.Null(TaskBoard.StatusForMove(card, column));
        }
    }

    private static async Task The_board_is_projected_from_ITasks_with_no_cap_and_no_seed_tasks()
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

    private static async Task Every_board_change_lands_in_ITasks_and_the_app_keeps_no_copy()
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

    private static async Task A_failed_task_dragged_to_Done_stays_failed_and_Clear_Done_never_brings_it_back()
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

    private static async Task A_move_the_ledger_refuses_leaves_the_card_where_the_ledger_has_it()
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

    private static async Task Tasks_the_old_app_kept_are_imported_into_ITasks_once_and_left_in_place()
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

    private static void The_legacy_import_skips_what_the_ledger_already_holds_so_running_it_again_adds_nothing()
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

    [Fact]
    public async Task TasksWorkspaceControlsKanbanStepperTabsTableAndNavigationLifecycle()
    {
        await The_board_is_a_kanban_child_whose_props_are_the_four_stages_and_the_visible_tasks();
        await Moving_a_card_through_the_board_child_moves_the_task_and_redraws_board_and_stepper();
        await A_move_the_board_refuses_leaves_the_task_where_it_was();
        await Selecting_a_card_selects_the_task();
        await Choosing_a_step_moves_the_selected_task_to_that_stage();
        await The_tab_strip_child_switches_between_board_table_and_approvals();
        await Selecting_a_table_row_selects_its_task_by_id();
        await The_toolbar_and_inspector_buttons_still_add_advance_complete_and_clear();
        FormFieldsAreTheAppsTextfieldNeurons();
        await TasksNavigationLifecycle_SupportsTypedNavigateToDeepLinkTransitionAndDraftGuardedDeparture();
    }

    private static async Task The_board_is_a_kanban_child_whose_props_are_the_four_stages_and_the_visible_tasks()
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

    private static async Task Moving_a_card_through_the_board_child_moves_the_task_and_redraws_board_and_stepper()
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

    private static async Task A_move_the_board_refuses_leaves_the_task_where_it_was()
    {
        await using var os = FakeOs();
        var tasks = await os.Install<TasksApp>();
        await tasks.Request("add-task", new TasksAddTask());
        var taskId = tasks.App.State.SelectedTaskId!;

        await Assert.ThrowsAsync<ActivationRefusedException>(() => Send(tasks, TasksApp.KanbanKey, new MoveCard(taskId, "nowhere")));
        await Assert.ThrowsAsync<ActivationRefusedException>(() => Send(tasks, TasksApp.KanbanKey, new MoveCard("no-such-task", "done")));

        Assert.Equal("backlog", tasks.App.Board.Items.Single(t => t.Id == taskId).Stage);
    }

    private static async Task Selecting_a_card_selects_the_task()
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

    private static async Task Choosing_a_step_moves_the_selected_task_to_that_stage()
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

    private static async Task The_tab_strip_child_switches_between_board_table_and_approvals()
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

    private static async Task Selecting_a_table_row_selects_its_task_by_id()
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

    private static async Task The_toolbar_and_inspector_buttons_still_add_advance_complete_and_clear()
    {
        await using var os = FakeOs();
        var tasks = await os.Install<TasksApp>();

        var before = tasks.App.Board.Items.Length;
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
        var published = (await tasks.Screen.Read())!.View.Deserialize<View>(RuntimeProtocol.OptionsFor(typeof(View)))!;
        Assert.DoesNotContain(PropsOf<KanbanProps>(published, TasksApp.KanbanKey).Cards, c => c.Id == added);
    }

    private static void FormFieldsAreTheAppsTextfieldNeurons()
    {
        var view = ScreenPreview.With<TasksApp, View>(app => app.Render());
        var names = Nodes(view).OfType<Field>().Select(f => f.Name).ToArray();
        Assert.Equal(["apps/tasks/title", "apps/tasks/description"], names);
    }

    private static async Task TasksNavigationLifecycle_SupportsTypedNavigateToDeepLinkTransitionAndDraftGuardedDeparture()
    {
        var ct = TestContext.Current.CancellationToken;
        using var person = IntoChat.OS.Tests.TestEdge.Authority.Enter(IntoChat.OS.Tests.TestEdge.Authority.Person("local", "local", LocalBrain));
        await using var os = FakeOs();
        var tasks = await os.Install<TasksApp>();
        await tasks.Request("add-task", new TasksAddTask());
        var taskId = tasks.App.State.SelectedTaskId!;

        await tasks.App.NavigateToAsync(
            new TasksNavArgs(FlowId: taskId, Tab: "approvals"),
            "app.ino",
            ViewTransition.SharedAxisX,
            null,
            ct);

        Assert.Equal("approvals", tasks.App.State.ActiveTab);
        var shell = Assert.IsType<AppShellNode>(tasks.App.Render().Root);
        Assert.Equal(ViewTransition.SharedAxisX, shell.Transition);

        Assert.True(await tasks.App.TryNavigateFromAsync(new NavigationDeparture("app.ino"), ct));

        await Field(tasks, "title", "Unsaved architecture task");
        Assert.False(await tasks.App.TryNavigateFromAsync(new NavigationDeparture("app.ino", Force: false), ct));
        Assert.NotNull(tasks.App.LastRejection);
        Assert.Contains("unsaved_task_draft", tasks.App.LastRejection!.Rules);

        Assert.True(await tasks.App.TryNavigateFromAsync(new NavigationDeparture("app.ino", Force: true), ct));
    }

    private static async Task Press(InstalledApp<TasksApp> tasks, string key)
    {
        await tasks.Screen.Click(key);
        await tasks.OS.Idle();
    }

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
        var os = TestOS.Local();
        os.Register<FakeApprovals>();
        os.Register<IntoChat.OS.Modules.Apps.Tasks.TasksNeuron>();
        os.Register(typeof(UiModule).Assembly, [typeof(UiModule)]);
        return os;
    }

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

    [Neuron("approvals")]
    private sealed class FakeApprovals : Neuron, IApprovals
    {
        public Task<IReadOnlyList<Approval>> Pending(CancellationToken ct = default) => Task.FromResult<IReadOnlyList<Approval>>([]);
    }
}
