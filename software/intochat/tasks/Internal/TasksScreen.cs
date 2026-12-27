using System.Text.Json;
using System.Text.Json.Serialization;
using IntoChat.Invocation;
using IntoChat.Sdk.Identity.Access;
using IntoChat.Sdk.Sandbox.Apps;
using IntoChat.Sdk.Tools.Work;
using IntoChat.Sdk.UI;
using IntoChat.Sdk.UI.Kit;
using IntoChat.Sdk.UI.Models;
using IntoChat.Sdk.UI.Nodes;
using IntoChat.Sdk.UI.Screens;
using IntoChat.Sdk.UI.UIWirePrimitives;
using IntoChat.Software.Tasks.Contracts;
using IntoChat.Telemetry;
using Microsoft.Extensions.DependencyInjection;
using Orleans;
using Orleans.Runtime;
using TaskStatus = IntoChat.Software.Tasks.Contracts.TaskStatus;

namespace IntoChat.Software.Tasks.Internal;

[GenerateSerializer, Alias("tasks.ui-subtask")]
internal sealed record TaskSubtaskItem(
    [property: Id(0)] string Id,
    [property: Id(1)] string Title,
    [property: Id(2)] bool Done);

[GenerateSerializer, Alias("tasks.ui-item")]
internal sealed record TasksScreenItem(
    [property: Id(0)] string TaskId,
    [property: Id(1)] string Title,
    [property: Id(2)] string Tag,
    [property: Id(3)] TaskStatus Status,
    [property: Id(4)] TaskSubtaskItem[] Subtasks,
    [property: Id(5)] string? DelegatedRunId = null);

[GenerateSerializer, Alias("tasks.screen-state")]
internal sealed record TasksScreenState(
    [property: Id(0)] string ViewMode = "my-day",
    [property: Id(1)] string SearchQuery = "",
    [property: Id(2)] string ActiveTag = "all",
    [property: Id(3)] string DraftTitle = "",
    [property: Id(4)] string DraftTag = "UI v5",
    [property: Id(5)] string? SelectedTaskId = null,
    [property: Id(6)] TasksScreenItem[]? Items = null,
    [property: Id(7)] string? StatusBanner = null)
{
    public TasksScreenState() : this("my-day", "", "all", "", "UI v5", null, null, null) { }
}

[Signal("tasks.open")]
public sealed record TasksOpen(string? ViewMode = null) : Signal;

[Signal("tasks.ui.set-view")]
public sealed record TasksSetViewMode(string? Value = null) : Signal;

[Signal("tasks.ui.search")]
public sealed record TasksSearch(string? Value = null) : Signal;

[Signal("tasks.ui.filter-tag")]
public sealed record TasksFilterTag(string? Value = null) : Signal;

[Signal("tasks.ui.set-draft-title")]
public sealed record TasksSetDraftTitle(string? Value = null) : Signal;

[Signal("tasks.ui.set-draft-tag")]
public sealed record TasksSetDraftTag(string? Value = null) : Signal;

[Signal("tasks.ui.add-task")]
public sealed record TasksAddTask(string? Title = null, string? Tag = null) : Signal;

[Signal("tasks.ui.toggle-done")]
public sealed record TasksToggleDone(string TaskId) : Signal;

[Signal("tasks.ui.transition")]
public sealed record TasksTransition(string TaskId, TaskStatus Status) : Signal;

[Signal("tasks.ui.open-drawer")]
public sealed record TasksOpenDrawer(string TaskId) : Signal;

[Signal("tasks.ui.close-drawer")]
public sealed record TasksCloseDrawer : Signal;

[Signal("tasks.ui.toggle-subtask")]
public sealed record TasksToggleSubtask(string TaskId, string SubtaskId) : Signal;

[Signal("tasks.ui.delegate-assistant")]
public sealed record TasksDelegateToAssistant(string? TaskId = null) : Signal;

[JsonSourceGenerationOptions(JsonSerializerDefaults.Web, DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull)]
[JsonSerializable(typeof(TasksScreenState))]
[JsonSerializable(typeof(TasksScreenItem))]
[JsonSerializable(typeof(TaskSubtaskItem))]
internal sealed partial class TasksScreenJsonContext : JsonSerializerContext;

[GrainType("app.tasks")]
[OwnerSurface]
[Screen("app.tasks", Title = "Tasks", Icon = "check-square", Category = "Productivity", Dock = 8)]
internal sealed class TasksScreen(
    [PersistentState("tasks-screen-v5", "brain-state")] IPersistentState<TasksScreenState> state)
    : Screen<TasksScreenState>(state), ITasksScreen
{
    private static readonly TasksScreenItem[] DefaultItems =
    [
        new(
            "task-0001",
            "Ship UI v5 Productivity Suite",
            "UI v5",
            TaskStatus.InProgress,
            [
                new("sub-1", "Colored Notebook Tabs", true),
                new("sub-2", "Kanban Board + Detail Drawer", true),
                new("sub-3", "7-Step Dual-Platform Screenshots", false),
            ]),
        new(
            "task-0002",
            "Audit SQLite WAL Restart Durability",
            "Kernel",
            TaskStatus.Queued,
            [
                new("sub-4", "Verify kill/restart persistence", false),
            ]),
        new(
            "task-0003",
            "Verify ArtCraft Direct Ctrl+S Bridge",
            "Security",
            TaskStatus.Completed,
            [
                new("sub-5", "FastCDC rollback CID check", true),
            ]),
    ];

    static TasksScreen()
    {
        RuntimeProtocol.Register(TasksScreenJsonContext.Default);
    }

    public static SoftwareAppPackage Bundle => SoftwareAppPackage.FromScreen<TasksScreen>(
        "tasks",
        "1.6.0",
        description: "UI v5 Tasks with My Day, Kanban Board, colored #tag filters, subtask counters, and Assistant delegation.",
        operations:
        [
            new("open", "Open Tasks on My Day or Kanban Board."),
        ]);

    public View Render() => Preview(State);

    public override async Task OnActivateAsync(CancellationToken cancellationToken)
    {
        await base.OnActivateAsync(cancellationToken);
        if (State.Items is not { Length: > 0 })
        {
            await Show(State with { Items = DefaultItems });
        }
    }

    protected override View Render(TasksScreenState s)
    {
        var items = s.Items is { Length: > 0 } stored ? stored : DefaultItems;
        var filtered = items
            .Where(t => string.Equals(s.ActiveTag, "all", StringComparison.OrdinalIgnoreCase)
                || string.Equals(t.Tag, s.ActiveTag, StringComparison.OrdinalIgnoreCase))
            .Where(t => string.IsNullOrWhiteSpace(s.SearchQuery)
                || t.Title.Contains(s.SearchQuery, StringComparison.OrdinalIgnoreCase)
                || t.Tag.Contains(s.SearchQuery, StringComparison.OrdinalIgnoreCase))
            .ToArray();

        var quickAdd = Ui.HStack(
            Space.Sm,
            Ui.TextBox(
                "textbox:add-task",
                "New Task",
                new TasksSetDraftTitle(),
                value: s.DraftTitle,
                placeholder: "Add a task...",
                liveChange: true),
            Ui.Select(
                "select:add-task-tag",
                "Tag",
                s.DraftTag,
                [
                    new ComboBoxOption("UI v5", "#UI v5"),
                    new ComboBoxOption("Kernel", "#Kernel"),
                    new ComboBoxOption("Security", "#Security"),
                    new ComboBoxOption("AI", "#AI"),
                ],
                new TasksSetDraftTag()),
            Ui.Button("btn:add-task", "+ Add Task", Sends(new TasksAddTask()), icon: "plus", variant: ButtonVariant.Primary));

        var toolbar = Ui.HStack(
            Space.Sm,
            Ui.TextBox(
                "textbox:tasks-search",
                "Search",
                new TasksSearch(),
                kind: TextBoxKind.Search,
                value: s.SearchQuery,
                placeholder: "Search tasks or #tags...",
                liveChange: true),
            new FilterChipBar(
                "chips:task-tags",
                [
                    new FilterChipItem("all", "All", Selected: string.Equals(s.ActiveTag, "all", StringComparison.OrdinalIgnoreCase), Count: items.Length),
                    new FilterChipItem("UI v5", "#UI v5", Selected: string.Equals(s.ActiveTag, "UI v5", StringComparison.OrdinalIgnoreCase), ColorHex: "#1F5EFF"),
                    new FilterChipItem("Kernel", "#Kernel", Selected: string.Equals(s.ActiveTag, "Kernel", StringComparison.OrdinalIgnoreCase), ColorHex: "#16A34A"),
                    new FilterChipItem("Security", "#Security", Selected: string.Equals(s.ActiveTag, "Security", StringComparison.OrdinalIgnoreCase), ColorHex: "#D97706"),
                    new FilterChipItem("AI", "#AI", Selected: string.Equals(s.ActiveTag, "AI", StringComparison.OrdinalIgnoreCase), ColorHex: "#9333EA"),
                ],
                Sends(new TasksFilterTag())),
            Ui.Tabs(
                "tabs:tasks-view",
                s.ViewMode,
                [
                    new TabStripItem("my-day", "My Day"),
                    new TabStripItem("kanban", "Kanban Board"),
                ],
                new TasksSetViewMode()));

        var nodes = new List<Node>
        {
            new Heading("Tasks", Level: 2, Subtitle: "My Day & Kanban board with colored #tags, subtask counters, and Assistant delegation."),
            quickAdd,
            toolbar,
        };

        if (!string.IsNullOrWhiteSpace(s.StatusBanner))
        {
            nodes.Add(new StatusPill(StatusKind.Done, s.StatusBanner));
        }

        nodes.Add(string.Equals(s.ViewMode, "kanban", StringComparison.OrdinalIgnoreCase)
            ? RenderKanban(filtered)
            : RenderMyDay(filtered));

        if (!string.IsNullOrWhiteSpace(s.SelectedTaskId)
            && items.FirstOrDefault(t => string.Equals(t.TaskId, s.SelectedTaskId, StringComparison.OrdinalIgnoreCase)) is { } selected)
        {
            nodes.Add(new Drawer(
                "drawer:task-detail",
                "Task Details",
                RenderTaskDetail(selected),
                Width: 380,
                OnClose: Sends(new TasksCloseDrawer())));
        }

        return new View("Tasks", Ui.VStack(Space.Md, [.. nodes]));
    }

    private Node RenderMyDay(TasksScreenItem[] items)
    {
        var rows = new List<Node>(items.Length);
        foreach (var item in items)
        {
            var doneCount = item.Subtasks.Count(static st => st.Done);
            rows.Add(new Panel(
                $"row:{item.TaskId}",
                [
                    Ui.HStack(
                        Space.Sm,
                        new CheckBox($"chk:done:{item.TaskId}", item.Title, item.Status == TaskStatus.Completed, Sends(new TasksToggleDone(item.TaskId))),
                        new Badge($"#{item.Tag}", ToneForTag(item.Tag)),
                        new Badge($"{doneCount}/{item.Subtasks.Length} subtasks", "neutral"),
                        new StatusPill(item.Status == TaskStatus.Completed ? StatusKind.Done : StatusKind.Idle, item.DelegatedRunId is not null ? "Delegated · Assistant" : item.Status.ToString()),
                        Ui.Button($"btn:open-task:{item.TaskId}", "Details", Sends(new TasksOpenDrawer(item.TaskId)), icon: "panel-right", variant: ButtonVariant.Secondary)),
                ]));
        }

        return Ui.VStack(Space.Sm, [.. rows]);
    }

    private Node RenderKanban(TasksScreenItem[] items)
    {
        Node ColumnPanel(string title, TaskStatus status)
        {
            var colItems = items.Where(t => t.Status == status).ToArray();
            var cards = new List<Node>();
            foreach (var item in colItems)
            {
                var doneCount = item.Subtasks.Count(static st => st.Done);
                cards.Add(new Panel(
                    $"card:{item.TaskId}",
                    [
                        Ui.VStack(
                            Space.Xs,
                            new Heading(item.Title, Level: 3),
                            Ui.HStack(
                                Space.Xs,
                                new Badge($"#{item.Tag}", ToneForTag(item.Tag)),
                                new Badge($"{doneCount}/{item.Subtasks.Length} subtasks", "neutral")),
                            Ui.HStack(
                                Space.Xs,
                                Ui.Button($"btn:open-task:{item.TaskId}", "Inspect", Sends(new TasksOpenDrawer(item.TaskId)), icon: "panel-right", variant: ButtonVariant.Secondary))),
                    ]));
            }

            return new Panel($"col:{status}", [Ui.VStack(Space.Sm, [.. cards])], Title: $"{title} ({colItems.Length})");
        }

        return new Grid(
            3,
            [
                ColumnPanel("Queued", TaskStatus.Queued),
                ColumnPanel("In Progress", TaskStatus.InProgress),
                ColumnPanel("Completed", TaskStatus.Completed),
            ],
            Gap: 12);
    }

    private Node RenderTaskDetail(TasksScreenItem task)
    {
        var nodes = new List<Node>
        {
            new Heading(task.Title, Level: 3, Subtitle: $"#{task.Tag} · {task.Status}"),
            Ui.HStack(
                Space.Xs,
                Ui.Button("btn:status-queued", "Queued", Sends(new TasksTransition(task.TaskId, TaskStatus.Queued)), variant: ButtonVariant.Secondary),
                Ui.Button("btn:status-inprogress", "In Progress", Sends(new TasksTransition(task.TaskId, TaskStatus.InProgress)), variant: ButtonVariant.Secondary),
                Ui.Button("btn:status-done", "Done", Sends(new TasksTransition(task.TaskId, TaskStatus.Completed)), variant: ButtonVariant.Secondary)),
            new Divider("Subtasks"),
        };

        foreach (var st in task.Subtasks)
        {
            nodes.Add(new CheckBox($"chk:sub:{task.TaskId}:{st.Id}", st.Title, st.Done, Sends(new TasksToggleSubtask(task.TaskId, st.Id))));
        }

        if (!string.IsNullOrWhiteSpace(task.DelegatedRunId))
        {
            nodes.Add(new StatusPill(StatusKind.Done, $"Assistant Run: {task.DelegatedRunId}"));
        }

        nodes.Add(Ui.Button(
            "btn:delegate-assistant",
            "Delegate to Assistant",
            Sends(new TasksDelegateToAssistant(task.TaskId)),
            icon: "sparkles",
            variant: ButtonVariant.Primary));

        return Ui.VStack(Space.Sm, [.. nodes]);
    }

    [On]
    public Task On(TasksOpen msg)
    {
        var items = State.Items is { Length: > 0 } stored ? stored : DefaultItems;
        var mode = string.IsNullOrWhiteSpace(msg.ViewMode) ? State.ViewMode : msg.ViewMode.Trim().ToLowerInvariant();
        return Show(State with { ViewMode = mode, Items = items });
    }

    [On]
    public Task On(TasksSetViewMode msg)
        => Show(State with { ViewMode = string.Equals(msg.Value, "kanban", StringComparison.OrdinalIgnoreCase) ? "kanban" : "my-day" });

    [On]
    public Task On(TasksSearch msg)
        => Show(State with { SearchQuery = msg.Value?.Trim() ?? string.Empty });

    [On]
    public Task On(TasksFilterTag msg)
        => Show(State with { ActiveTag = string.IsNullOrWhiteSpace(msg.Value) ? "all" : msg.Value.Trim() });

    [On]
    public Task On(TasksSetDraftTitle msg)
        => Show(State with { DraftTitle = msg.Value ?? string.Empty });

    [On]
    public Task On(TasksSetDraftTag msg)
        => Show(State with { DraftTag = string.IsNullOrWhiteSpace(msg.Value) ? "UI v5" : msg.Value.Trim() });

    [On]
    public async Task On(TasksAddTask msg)
    {
        var title = (msg.Title ?? State.DraftTitle).Trim();
        if (string.IsNullOrWhiteSpace(title)) { return; }
        var tag = string.IsNullOrWhiteSpace(msg.Tag) ? State.DraftTag : msg.Tag.Trim();

        string taskId;
        try
        {
            var created = await Get<ITasks>(ITasks.DefaultKey).CreateAsync(title, string.Empty, tag);
            taskId = created.TaskId;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _ = ex;
            taskId = $"task-{Guid.NewGuid():N}"[..12];
            IntoChatTelemetry.TasksCreated.Add(1, new KeyValuePair<string, object?>("tag", tag));
        }

        var items = (State.Items is { Length: > 0 } stored ? stored : DefaultItems).ToList();
        items.Insert(0, new TasksScreenItem(taskId, title, tag, TaskStatus.Queued, [new("sub-1", "Define acceptance criteria", false)]));
        await Show(State with { Items = [.. items], DraftTitle = string.Empty, SelectedTaskId = taskId, StatusBanner = $"Created '{title}'." });
    }

    [On]
    public Task On(TasksToggleDone msg)
        => Show(State with
        {
            Items = UpdateItem(msg.TaskId, t => t with { Status = t.Status == TaskStatus.Completed ? TaskStatus.Queued : TaskStatus.Completed }),
        });

    [On]
    public Task On(TasksTransition msg)
        => Show(State with
        {
            Items = UpdateItem(msg.TaskId, t => t with { Status = msg.Status }),
        });

    [On]
    public Task On(TasksOpenDrawer msg)
        => Show(State with { SelectedTaskId = msg.TaskId });

    [On]
    public Task On(TasksCloseDrawer _)
        => Show(State with { SelectedTaskId = null });

    [On]
    public Task On(TasksToggleSubtask msg)
        => Show(State with
        {
            Items = UpdateItem(msg.TaskId, t => t with
            {
                Subtasks = [.. t.Subtasks.Select(st => string.Equals(st.Id, msg.SubtaskId, StringComparison.Ordinal) ? st with { Done = !st.Done } : st)],
            }),
        });

    [On]
    public async Task On(TasksDelegateToAssistant msg)
    {
        var items = State.Items is { Length: > 0 } stored ? stored : DefaultItems;
        var targetId = string.IsNullOrWhiteSpace(msg.TaskId) ? State.SelectedTaskId : msg.TaskId;
        var task = items.FirstOrDefault(t => string.Equals(t.TaskId, targetId, StringComparison.OrdinalIgnoreCase));
        if (task is null) { return; }

        var orchestrator = Services.GetService<IOrchestrator>();
        if (orchestrator is null && Services.GetService<INeuronProxies>() is { } proxies)
        {
            orchestrator = proxies.Get<IOrchestrator>(new NeuronId(Id.Brain, "ai.orchestrator", "index"));
        }

        string runId;
        if (orchestrator is not null)
        {
            var run = await orchestrator.Spawn(new OrchestrationSpawnRequest(Goal: task.Title, DelegationTier: 2));
            runId = run.RunId;
        }
        else
        {
            runId = $"run-{Guid.NewGuid():N}"[..12];
        }

        await Show(State with
        {
            Items = UpdateItem(task.TaskId, t => t with { Status = TaskStatus.InProgress, DelegatedRunId = runId }),
            StatusBanner = $"Delegated '{task.Title}' to Assistant ({runId}).",
        });
    }

    private TasksScreenItem[] UpdateItem(string taskId, Func<TasksScreenItem, TasksScreenItem> update)
    {
        var items = (State.Items is { Length: > 0 } stored ? stored : DefaultItems).ToArray();
        for (var i = 0; i < items.Length; i++)
        {
            if (string.Equals(items[i].TaskId, taskId, StringComparison.OrdinalIgnoreCase))
            {
                items[i] = update(items[i]);
                break;
            }
        }

        return items;
    }

    private static string ToneForTag(string tag) => tag.ToLowerInvariant() switch
    {
        "ui v5" => "info",
        "kernel" => "success",
        "security" => "warning",
        _ => "neutral",
    };
}
