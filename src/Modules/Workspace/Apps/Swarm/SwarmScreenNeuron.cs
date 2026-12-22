using IntoChat.OS.Invocation;
using IntoChat.OS.Modules.AI;
using IntoChat.OS.UI;
using static IntoChat.OS.UI.Kit;

namespace IntoChat.OS.Modules.Apps.Swarm;

[Signal("swarm.ui.select-tab")] public sealed record SwarmSelectTab(string Tab) : Signal;
[Signal("swarm.ui.refresh")] public sealed record SwarmRefresh : Signal;

public sealed record SwarmScreenState(
    string ActiveTab = "overview",
    Orchestration[]? Orchestrations = null)
{
    public SwarmScreenState() : this(ActiveTab: "overview") { }
}

[Neuron("app.swarm")]
[Screen("app.swarm", Title = "Swarm", Icon = "git-branch", Category = "Orchestration")]
public sealed class SwarmScreenNeuron : AggregateScreen<SwarmScreenState>
{
    public const string AppName = "swarm";

    static SwarmScreenNeuron() => RuntimeProtocol.Register(WorkspaceJsonContext.Default);

    public static AppBundle Bundle => AppBundle.FromScreen<SwarmScreenNeuron>(
        AppName,
        "1.0.0",
        description: "Live orchestration monitor with Overview, Orchestrations, Tasks, and Dependency Graph.",
        operations:
        [
            new("select-tab", "Switch between overview, orchestrations, tasks, and graph tabs."),
            new("refresh", "Refresh active and recent orchestrations from IOrchestrator."),
        ]);

    public new SwarmScreenState State => base.State;
    protected override string Title => "Swarm";

    protected override async Task OnActivate(CancellationToken cancellationToken)
    {
        await base.OnActivate(cancellationToken).ConfigureAwait(true);
        if (Context.ClassOf("ai.orchestrator") is not null)
        {
            await Context.Wires.Ensure<OrchestrationChanged>(new NeuronId(Id.Brain, "ai.orchestrator", IOrchestrator.IndexKey)).ConfigureAwait(true);
        }
        await Show(await HydrateAsync(State, cancellationToken).ConfigureAwait(true)).ConfigureAwait(true);
    }

    [On] public Task SelectTab(SwarmSelectTab req) => Show(State with { ActiveTab = NormalizeTab(req.Tab) });
    [On] public async Task Refresh(SwarmRefresh _) => await Show(await HydrateAsync(State, CancellationToken.None).ConfigureAwait(true)).ConfigureAwait(true);
    [On] public async Task OnOrchestrationChanged(OrchestrationChanged _) => await Show(await HydrateAsync(State, CancellationToken.None).ConfigureAwait(true)).ConfigureAwait(true);

    protected override Node Render(SwarmScreenState s)
    {
        var items = s.Orchestrations ?? [];
        var hasBlocked = items.Any(static o => o.Phase == TaskPhase.Blocked || o.BlockedQuestion is not null);
        var hasActive = items.Any(static o => o.IsActive);
        var (statusKind, statusLabel) = hasBlocked ? (StatusKind.NeedsYou, "Needs Input")
            : hasActive ? (StatusKind.Working, "Live") : (StatusKind.Idle, "Idle");

        var toolbar = BuildToolbar(s, items, statusKind, statusLabel);
        var content = s.ActiveTab switch
        {
            "orchestrations" or "board" => BuildOrchestrationsTab(items),
            "tasks" or "members" => BuildTasksTab(items),
            "graph" => BuildGraphTab(items),
            _ => BuildOverviewTab(items),
        };
        return AppShell("swarm-shell", sidebar: null, toolbar: toolbar, body: content);
    }

    private static Node BuildToolbar(SwarmScreenState s, Orchestration[] items, StatusKind statusKind, string statusLabel)
        => AdaptiveToolbar(
            "Swarm",
            subtitle: items.FirstOrDefault(static o => o.IsActive)?.Title ?? items.FirstOrDefault()?.Title,
            actions:
            [
                StatusPill(statusKind, statusLabel),
                TabPill("Overview", "overview", s.ActiveTab),
                TabPill("Orchestrations", "orchestrations", s.ActiveTab),
                TabPill("Tasks", "tasks", s.ActiveTab),
                TabPill("Graph", "graph", s.ActiveTab),
                GhostButton("Refresh", "refresh-cw").Key("swarm:refresh").Small().Sends(new SwarmRefresh()).ToNode(),
            ],
            maxVisibleActions: 6,
            automationName: "Swarm toolbar");

    private async Task<SwarmScreenState> HydrateAsync(SwarmScreenState current, CancellationToken ct)
    {
        if (Context.ClassOf("ai.orchestrator") is null)
        {
            return current with { Orchestrations = [] };
        }
        var items = await Brain.Get<IOrchestrator>(IOrchestrator.IndexKey).Active(includeRecentTerminal: true, ct).ConfigureAwait(true);
        return current with { Orchestrations = items };
    }

    private static Node TabPill(string label, string id, string active)
        => (string.Equals(id, active, StringComparison.Ordinal)
            ? PrimaryButton(label).Key($"swarm:tab:{id}").Small().Sends(new SwarmSelectTab(id))
            : GhostButton(label).Key($"swarm:tab:{id}").Small().Sends(new SwarmSelectTab(id))).ToNode();

    private static Node BuildOverviewTab(Orchestration[] items)
    {
        if (items.Length == 0)
        {
            return Empty("No active orchestrations", "Ask Ino to orchestrate a multi-step task to see parallel tasks, dependencies, and status here.");
        }
        var sections = new List<Node>();
        var blocked = items.Where(static o => !string.IsNullOrWhiteSpace(o.BlockedQuestion)).ToArray();
        if (blocked.Length > 0)
        {
            Node[] alerts = blocked.Select(o => HStack(Space.Sm)[StatusPill(StatusKind.NeedsYou, o.Title), Text(o.BlockedQuestion!)].ToNode()).ToArray();
            sections.Add(Card("Blocked Questions", $"{blocked.Length} awaiting input").Style(OsMixStyles.Card())[new Column(alerts) { Gap = Space.Xs }]);
        }
        var done = items.Count(static o => o.IsCompleted);
        var taskCount = items.Sum(static o => o.TotalTasks);
        Node[] rows = items.Select(BuildOrchestrationSummaryRow).ToArray();
        sections.Add(Card("Orchestrations", $"{done} of {items.Length} complete · {taskCount} tasks").Style(OsMixStyles.Card())[new Column(rows) { Gap = Space.Xs }]);
        return new Column([.. sections]) { Gap = Space.Md };
    }

    private static Node BuildOrchestrationSummaryRow(Orchestration o)
    {
        var nested = string.IsNullOrWhiteSpace(o.ParentId) ? $"P{o.Priority}" : $"P{o.Priority} · child of {o.ParentId}";
        return HStack(Space.Sm)[
            StatusPill(PhaseKind(o.Phase), o.Phase.ToString()),
            Text(o.Title),
            MutedText($"{o.DoneTasks}/{o.TotalTasks} · {nested}").Tabular()
        ].ToNode();
    }

    private static Node BuildOrchestrationsTab(Orchestration[] items)
    {
        if (items.Length == 0) { return Empty("No orchestrations", "Started orchestrations and nested sub-orchestrations will appear here."); }
        Node[] cards = items.Select(o =>
        {
            var meta = string.IsNullOrWhiteSpace(o.ParentId)
                ? $"{o.Id} · P{o.Priority} · {o.DoneTasks}/{o.TotalTasks} tasks"
                : $"{o.Id} · parent {o.ParentId} · P{o.Priority} · {o.DoneTasks}/{o.TotalTasks} tasks";
            Node[] details =
            [
                HStack(Space.Sm)[StatusPill(PhaseKind(o.Phase), o.Phase.ToString()), MutedText(o.Owner), MutedText(o.ConversationKey)].ToNode(),
                .. o.BlockedQuestion is { Length: > 0 } q ? new Node[] { MutedText($"Blocked: {q}").ToNode() } : [],
                .. o.Error is { Length: > 0 } err ? new Node[] { MutedText($"Error: {err}").ToNode() } : [],
            ];
            return Card(o.Title, meta).Style(OsMixStyles.Card())[new Column(details) { Gap = Space.Xs }].ToNode();
        }).ToArray();
        return new Column(cards) { Gap = Space.Xs };
    }

    private static Node BuildTasksTab(Orchestration[] items)
    {
        var tasks = items.SelectMany(o => o.Tasks.Select(t => (Orchestration: o, Task: t))).ToArray();
        if (tasks.Length == 0) { return Empty("No tasks", "Parallel tasks will appear here as orchestrations run."); }
        Node[] cards = tasks.Select(entry => BuildTaskCard(entry.Orchestration, entry.Task)).ToArray();
        return new Column(cards) { Gap = Space.Xs };
    }

    private static Node BuildTaskCard(Orchestration o, OrchestrationTask t)
    {
        var meta = $"{o.Title} · {t.Role} · {t.DoneSteps}/{Math.Max(1, t.TotalSteps)}";
        var headerItems = new List<Node> { StatusPill(PhaseKind(t.Phase), t.Phase.ToString()), MutedText(t.Id).ToNode() };
        if (t.WorktreeId is { Length: > 0 } wt) { headerItems.Add(MutedText($"wt:{wt}").ToNode()); }
        if (t.CauseId is { Length: > 0 } cid) { headerItems.Add(MutedText($"cause:{cid}").ToNode()); }
        var details = new List<Node> { new Row([.. headerItems]) { Gap = Space.Sm } };
        if (t.OwnedPaths.Length > 0) { details.Add(MutedText($"Paths: {string.Join(", ", t.OwnedPaths)}").ToNode()); }
        if (!string.IsNullOrWhiteSpace(t.Question)) { details.Add(Text($"Question: {t.Question}").ToNode()); }
        if (!string.IsNullOrWhiteSpace(t.Summary)) { details.Add(MutedText(t.Summary).ToNode()); }
        return Card(t.Title, meta).Style(OsMixStyles.Card())[new Column([.. details]) { Gap = Space.Xs }].ToNode();
    }

    private static Node BuildGraphTab(Orchestration[] items)
    {
        var edges = items.SelectMany(o => o.Tasks.SelectMany(t => t.DependsOn.Select(dep => $"{dep} to {t.Id} ({o.Id})"))).ToArray();
        var childEdges = items.Where(static o => !string.IsNullOrWhiteSpace(o.ParentId)).Select(o => $"{o.ParentId} to {o.Id} ({o.Title})").ToArray();
        if (items.Length == 0)
        {
            return Empty("Graph is empty", "Task dependencies and nested orchestrations will appear here.");
        }
        Node[] rows = [.. childEdges.Select(e => HStack(Space.Xs)[StatusPill(StatusKind.Working, "nested"), Text(e)].ToNode()),
            .. edges.Select(e => HStack(Space.Xs)[StatusPill(StatusKind.Idle, "dep"), Text(e)].ToNode())];
        if (rows.Length == 0) { rows = [MutedText("No dependency or nested orchestration edges.").ToNode()]; }
        return Card("Orchestration Graph", $"{items.Length} orchestrations · {rows.Length} edges").Style(OsMixStyles.Card())[new Column(rows) { Gap = Space.Xs }];
    }

    private static StatusKind PhaseKind(TaskPhase phase) => phase switch
    {
        TaskPhase.Completed => StatusKind.Done,
        TaskPhase.Running => StatusKind.Working,
        TaskPhase.Blocked or TaskPhase.Paused => StatusKind.NeedsYou,
        TaskPhase.Failed => StatusKind.Error,
        _ => StatusKind.Idle,
    };

    private static string NormalizeTab(string? tab) => tab?.Trim().ToLowerInvariant() switch
    {
        "orchestrations" or "board" => "orchestrations",
        "tasks" or "members" => "tasks",
        "graph" => "graph",
        _ => "overview",
    };
}
