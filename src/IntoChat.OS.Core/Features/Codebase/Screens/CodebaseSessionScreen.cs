/*
# Codebase
Role: Engineering
Shipped: true
Operations: open, select, expand, search, refresh, trash, cancel-task, complete-task, select-task

Self-hosting codebase workbench (`app.codebase`): a repository tree, the selected file/diff view, a search box and the read-only
task panel projected from `IWork`. The screen is a thin view over the one `CodebaseSession` aggregate: every handler calls the
session (`ICodebaseSession`), reads back its state and stores a snapshot in `CodebaseScreenState`; Render is pure over that snapshot.
*/
using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using DigitalBrain;
using DigitalBrain.Invocation;
using DigitalBrain.Neurons;
using DigitalBrain.UI;
using DigitalBrain.UI.Commands;
using IntoChat.OS.Modules.AI.Memory;
using IntoChat.OS.Modules.AI.Resonance;
using IntoChat.OS.Modules.Apps.Session;
using IntoChat.OS.Modules.UI.Controls;
using IntoChat.OS.Modules.Workspace.Session;
using IntoChat.OS.UI;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using static IntoChat.OS.UI.Kit;

namespace IntoChat.OS.Apps.Codebase;

[Signal("codebase.open")]
public sealed record CodebaseOpen(string Repository = "", string? SolutionPath = null, string? Value = null) : Signal;

[Signal("codebase.select")]
public sealed record CodebaseSelect(string Kind, string? Path = null, int? Line = null, string? SymbolId = null, string? Symbol = null, string? Detail = null) : Signal;

[Signal("codebase.expand")]
public sealed record CodebaseExpand(string Path, bool IsExpanded) : Signal;

[Signal("codebase.search")]
public sealed record CodebaseSearch(string Query) : Signal;

[Signal("codebase.refresh")]
public sealed record CodebaseRefresh : Signal;

[Signal("codebase.trash")]
public sealed record CodebaseTrash(string? Path = null) : Signal;

[Signal("codebase.cancel-task")]
public sealed record CodebaseCancelTask(string WorkId, string? Reason = null) : Signal;

[Signal("codebase.complete-task")]
public sealed record CodebaseCompleteTask(string WorkId) : Signal;

[Signal("codebase.select-task")]
public sealed record CodebaseSelectTask(string WorkId) : Signal;

[Signal("codebase.gi-feedback")]
public sealed record CodebaseGiFeedback(
    string? TurnId = null,
    string? Domain = null,
    string? ContextText = null,
    string? Action = null,
    double Score = 1.0) : Signal;

/// <summary>The screen's snapshot state: a pure projection of the session aggregate for Render, plus the last status line.</summary>
[GenerateSerializer, Alias("codebase.screen-state")]
public sealed record CodebaseScreenState(
    [property: Id(0)] string Status = "",
    [property: Id(1)] string? Repository = null,
    [property: Id(2)] string? SolutionPath = null,
    [property: Id(3)] string[] TreeFiles = null!,
    [property: Id(4)] string[] ExpandedPaths = null!,
    [property: Id(5)] CodebaseSelection Selection = null!,
    [property: Id(6)] CodebaseTaskItem[] Tasks = null!,
    [property: Id(7)] CodebaseSymbolHit[] Symbols = null!,
    [property: Id(8)] CodebaseFileLine[] Excerpt = null!,
    [property: Id(9)] string? LastTrashPlanId = null,
    [property: Id(10)] string? LastTrashOutcome = null)
{
    public CodebaseScreenState()
        : this("", null, null, [], [], CodebaseSelection.None, [], [], [], null, null)
    {
    }

    [Id(11)] public GiTurnReceipt[] RecentGiReceipts { get; init; } = [];
    [Id(12)] public string? LastOutcomeStatus { get; init; }

    public CodebaseScreenState Snapshot(CodebaseSessionInfo info)
        => this with
        {
            Repository = info.Repository,
            SolutionPath = info.SolutionPath,
            TreeFiles = info.TreeNodes ?? [],
            ExpandedPaths = info.ExpandedPaths ?? [],
            Selection = info.Selection ?? CodebaseSelection.None,
            Tasks = info.Tasks ?? [],
            RecentGiReceipts = info.RecentGiReceipts ?? [],
        };
}

[JsonSourceGenerationOptions(JsonSerializerDefaults.Web)]
[JsonSerializable(typeof(CodebaseScreenState))]
[JsonSerializable(typeof(CodebaseOpen))]
[JsonSerializable(typeof(CodebaseSelect))]
[JsonSerializable(typeof(CodebaseExpand))]
[JsonSerializable(typeof(CodebaseSearch))]
[JsonSerializable(typeof(CodebaseRefresh))]
[JsonSerializable(typeof(CodebaseTrash))]
[JsonSerializable(typeof(CodebaseCancelTask))]
[JsonSerializable(typeof(CodebaseCompleteTask))]
[JsonSerializable(typeof(CodebaseSelectTask))]
[JsonSerializable(typeof(CodebaseGiFeedback))]
[JsonSerializable(typeof(GiTurnReceipt))]
[JsonSerializable(typeof(GiTurnReceipt[]))]
public sealed partial class CodebaseScreenJsonContext : JsonSerializerContext;

[Neuron("app.codebase")]
[Screen("app.codebase", Title = "Codebase", Icon = "folder-tree", Category = "Engineering")]
public sealed partial class CodebaseSessionScreen : AggregateScreen<CodebaseScreenState>
{
    public const string AppName = "codebase";
    public const string TreeKey = "tree";
    public const string DiffKey = "diff";
    public const string TasksKey = "tasks";
    public const string SearchKey = "search";

    private static readonly KanbanColumnItem[] TaskColumns =
    [
        new("active", "Active", "play"),
        new("blocked", "Blocked", "octagon-alert"),
        new("done", "Done", "circle-check"),
    ];

    private readonly ILogger _logger;
    private readonly IConfiguration? _configuration;

    static CodebaseSessionScreen() => RuntimeProtocol.Register(CodebaseScreenJsonContext.Default);

    [ActivatorUtilitiesConstructor]
    public CodebaseSessionScreen(ILogger<CodebaseSessionScreen> logger, IConfiguration? configuration = null)
    {
        _logger = logger;
        _configuration = configuration;
    }

    public static AppBundle Bundle => AppBundle.FromScreen<CodebaseSessionScreen>(
        AppName,
        "1.0.0",
        description: "Codebase session workbench over the one CodebaseSession aggregate: repository tree, selected file/diff view, symbol search and the IWork task panel.",
        operations:
        [
            new("open", "Open a repository in the session: loads the tree, solution path, Roslyn/CodeGraph snapshots and tasks."),
            new("select", "Select a file, symbol, diagnostic, diff hunk or task in the session."),
            new("expand", "Expand or collapse a folder path in the tree."),
            new("search", "Search symbols and files in the open repository through Roslyn and CodeGraph."),
            new("refresh", "Refresh the read-only projection of IWork tasks."),
            new("trash", "Request person-confirmed removal of a worktree file (never deletes without approval)."),
            new("cancel-task", "Cancel a durable work task through IWork.Cancel."),
            new("complete-task", "Complete a durable work task through IWork.Complete."),
            new("select-task", "Point the session at a work task."),
            new("gi-feedback", "Record +1.0 / -1.0 closed-loop DecisionGate & Graph B feedback for the latest turn."),
        ],
        toolbar: [new("refresh", Icon: "refresh-cw", Label: "Refresh")]);

    private ICodebaseSession? Session
    {
        get
        {
            try
            {
                return Context.ClassOf("codebase.session") is not null
                    ? Brain.Get<ICodebaseSession>(ICodebaseSession.Key(Id.Brain))
                    : null;
            }
            catch (Exception error) when (error is InvalidOperationException or BindingException)
            {
                _logger.LogDebug(error, "The codebase session neuron is unavailable in this host.");
                return null;
            }
        }
    }

    protected override async Task OnActivate(CancellationToken cancellationToken)
    {
        await base.OnActivate(cancellationToken);
        await FollowSessionAsync<CodebaseSelectionChanged>("default").ConfigureAwait(true);
        await FollowSessionAsync<CodebaseSessionOpened>("default").ConfigureAwait(true);
        await FollowSessionAsync<CodebaseTasksChanged>("default").ConfigureAwait(true);
        try
        {
            if (Context.ClassOf("ai.work") is not null)
            {
                await Context.Wires.Ensure<WorkChanged>(new NeuronId(Id.Brain, "ai.work", IWork.DefaultKey)).ConfigureAwait(true);
            }
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            _logger.LogDebug(error, "Following IWork for the codebase screen is optional in this host.");
        }
        await FollowChild<ITreeControl, SelectionChanged>(TreeKey).ConfigureAwait(true);
        await FollowChild<ITreeControl, NodeExpanded>(TreeKey).ConfigureAwait(true);
        await FollowChild<ISearchBoxControl, Searched>(SearchKey).ConfigureAwait(true);
        await FollowChild<IKanbanControl, SelectionChanged>(TasksKey).ConfigureAwait(true);
        await RefreshAsync("activated", cancellationToken).ConfigureAwait(true);
    }

    private async Task FollowSessionAsync<TSignal>(string key) where TSignal : Signal
    {
        try
        {
            if (Context.ClassOf("codebase.session") is not null)
            {
                await Context.Wires.Ensure<TSignal>(new NeuronId(Id.Brain, "codebase.session", key)).ConfigureAwait(true);
            }
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            _logger.LogDebug(error, "Following the codebase session for {Signal} is optional in this host.", typeof(TSignal).Name);
        }
    }

    // ── Child control handlers ───────────────────────────────────────────────

    [On]
    public async Task OnSelectionChanged(SelectionChanged? changed, CancellationToken ct = default)
    {
        if (changed is null || Session is not { } session) { return; }
        if (SignalChild == TasksKey)
        {
            await SelectTaskAsync(changed.Id, ct).ConfigureAwait(true);
            return;
        }
        if (SignalChild != TreeKey) { return; }
        var (kind, path) = ParseTreeNode(changed.Id);
        try
        {
            await session.Select(kind, path: path, cancellationToken: ct).ConfigureAwait(true);
            await RefreshAsync($"Selected {path}", ct).ConfigureAwait(true);
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            _logger.LogDebug(error, "Selecting the tree node {Node} failed.", changed.Id);
        }
    }

    [On]
    public async Task OnNodeExpanded(NodeExpanded? expanded, CancellationToken ct = default)
    {
        if (expanded is null || SignalChild != TreeKey || Session is not { } session) { return; }
        if (!expanded.Id.StartsWith("folder:", StringComparison.Ordinal) && expanded.Id != "repo") { return; }
        var path = expanded.Id == "repo" ? "" : expanded.Id["folder:".Length..];
        try
        {
            await session.Expand(path, expanded.IsExpanded, ct).ConfigureAwait(true);
            await RefreshAsync($"{(expanded.IsExpanded ? "Expanded" : "Collapsed")} {path}", ct).ConfigureAwait(true);
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            _logger.LogDebug(error, "Expanding {Path} failed.", path);
        }
    }

    [On]
    public async Task OnSearched(Searched? searched, CancellationToken ct = default)
    {
        if (searched is null || SignalChild != SearchKey || Session is not { } session) { return; }
        if (string.IsNullOrWhiteSpace(searched.Value)) { return; }
        try
        {
            var hits = await session.Search(searched.Value, 25, ct).ConfigureAwait(true);
            await Show(State with { Symbols = hits, Status = $"Found {hits.Length} symbol(s) for '{searched.Value}'." }).ConfigureAwait(true);
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            _logger.LogDebug(error, "Searching for {Query} failed.", searched.Value);
        }
    }

    // ── Screen operations ([On] commands) ────────────────────────────────────

    [On]
    public async Task OnOpen(CodebaseOpen open, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(open);
        if (Session is not { } session)
        {
            await Show(State with { Status = "Codebase session is unavailable." }).ConfigureAwait(true);
            return;
        }

        var requested = !string.IsNullOrWhiteSpace(open.Repository)
            ? open.Repository.Trim()
            : (!string.IsNullOrWhiteSpace(open.Value) ? open.Value.Trim() : ResolveDefaultWorkspacePath(_configuration));
        try
        {
            await session.Open(requested, open.SolutionPath, ct).ConfigureAwait(true);
            await RefreshAsync($"Opened {requested}", ct).ConfigureAwait(true);
        }
        catch (InvalidOperationException error)
        {
            await Show(State with { Status = error.Message }).ConfigureAwait(true);
        }
    }

    [On]
    public async Task OnSelect(CodebaseSelect select, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(select);
        if (Session is not { } session) { return; }
        await session.Select(select.Kind, select.Path, select.Line, symbolId: select.SymbolId, symbol: select.Symbol, detail: select.Detail, cancellationToken: ct).ConfigureAwait(true);
        await RefreshAsync($"Selected {select.Path ?? select.Detail ?? select.Kind}", ct).ConfigureAwait(true);
    }

    [On]
    public async Task OnExpand(CodebaseExpand expand, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(expand);
        if (Session is not { } session) { return; }
        await session.Expand(expand.Path, expand.IsExpanded, ct).ConfigureAwait(true);
        await RefreshAsync($"{(expand.IsExpanded ? "Expanded" : "Collapsed")} {expand.Path}", ct).ConfigureAwait(true);
    }

    [On]
    public async Task OnSearch(CodebaseSearch search, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(search);
        if (Session is not { } session) { return; }
        var hits = await session.Search(search.Query, 25, ct).ConfigureAwait(true);
        await Show(State with { Symbols = hits, Status = $"Found {hits.Length} symbol(s) for '{search.Query}'." }).ConfigureAwait(true);
    }

    [On]
    public async Task OnRefresh(CodebaseRefresh refresh, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(refresh);
        await RefreshAsync("Refreshed", ct).ConfigureAwait(true);
    }

    [On]
    public async Task OnTrash(CodebaseTrash trash, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(trash);
        if (Session is not { } session) { return; }
        var result = await session.RequestTrash(trash.Path, ct).ConfigureAwait(true);
        await RefreshAsync(result.Message ?? "Trash requested.", ct, result).ConfigureAwait(true);
    }

    [On]
    public async Task OnCancelTask(CodebaseCancelTask cancel, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(cancel);
        if (Session is not { } session) { return; }
        try
        {
            var item = await session.CancelTask(cancel.WorkId, cancel.Reason, ct).ConfigureAwait(true);
            await RefreshAsync($"Cancelled task {item.WorkId}.", ct).ConfigureAwait(true);
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            await Show(State with { Status = $"Could not cancel task: {error.Message}" }).ConfigureAwait(true);
        }
    }

    [On]
    public async Task OnCompleteTask(CodebaseCompleteTask complete, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(complete);
        if (Session is not { } session) { return; }
        try
        {
            var item = await session.CompleteTask(complete.WorkId, ct).ConfigureAwait(true);
            await RefreshAsync($"Completed task {item.WorkId}.", ct).ConfigureAwait(true);
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            await Show(State with { Status = $"Could not complete task: {error.Message}" }).ConfigureAwait(true);
        }
    }

    [On]
    public Task OnSelectTask(CodebaseSelectTask select, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(select);
        return SelectTaskAsync(select.WorkId, ct);
    }

    [On]
    public async Task OnGiFeedback(CodebaseGiFeedback feedback, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(feedback);
        if (Session is not { } session)
        {
            await Show(State with { Status = "Codebase session is unavailable." }).ConfigureAwait(true);
            return;
        }

        var latest = (State.RecentGiReceipts ?? []).LastOrDefault();
        var domain = !string.IsNullOrWhiteSpace(feedback.Domain)
            ? feedback.Domain!
            : (latest?.ActiveVennHeadId ?? "intochat/codebase-guardian");
        var contextText = !string.IsNullOrWhiteSpace(feedback.ContextText)
            ? feedback.ContextText!
            : (State.Selection?.Describe() ?? State.Repository ?? "codebase");
        var action = !string.IsNullOrWhiteSpace(feedback.Action)
            ? feedback.Action!
            : (latest?.SelectedRoute is { Length: > 0 } r && r != "none" ? r : (feedback.Score >= 0 ? "approve-clean-ddd-csharp" : "reject-swallow-catch"));

        var outcome = await session.RecordTurnOutcome(
            domain,
            contextText,
            action,
            feedback.Score,
            feedback.TurnId ?? latest?.TurnId,
            ct).ConfigureAwait(true);
        var verdictLabel = feedback.Score >= 0 ? "+1" : "-1";
        var recompileTag = outcome.TriggeredRecompile ? $" · recompiled v{outcome.AutoCompileVersion}" : string.Empty;
        await RefreshAsync($"GI feedback {verdictLabel} recorded on {outcome.Domain}{recompileTag}.", ct).ConfigureAwait(true);
    }

    // ── Signals the session publishes ────────────────────────────────────────

    [On]
    public async Task OnSelectionChangedSignal(CodebaseSelectionChanged? changed, CancellationToken ct = default)
    {
        if (changed is null || ct.IsCancellationRequested || Session is null) { return; }
        var label = changed.Selection.Path ?? changed.Selection.Detail ?? changed.Selection.Kind.ToString();
        await RefreshAsync($"{changed.By} selected {label}", ct).ConfigureAwait(true);
    }

    [On]
    public Task OnSessionOpened(CodebaseSessionOpened? opened, CancellationToken ct = default)
        => opened is null ? Task.CompletedTask : RefreshAsync($"Opened {opened.Repository}", ct);

    [On]
    public Task OnTasksChanged(CodebaseTasksChanged? changed, CancellationToken ct = default)
        => changed is null ? Task.CompletedTask : RefreshAsync($"{changed.ActiveCount} active, {changed.BlockedCount} blocked, {changed.CompletedCount} done", ct);

    private async Task SelectTaskAsync(string workId, CancellationToken ct)
    {
        if (Session is not { } session || string.IsNullOrWhiteSpace(workId)) { return; }
        var id = workId.StartsWith("task:", StringComparison.Ordinal) ? workId["task:".Length..] : workId;
        await session.Select("task", id, cancellationToken: ct).ConfigureAwait(true);
        await RefreshAsync($"Selected task {id}", ct).ConfigureAwait(true);
    }

    // ── Snapshot refresh ─────────────────────────────────────────────────────

    private async Task RefreshAsync(string status, CancellationToken ct, CodebaseTrashResult? trash = null)
    {
        if (Session is not { } session)
        {
            await Show(State with { Status = status }).ConfigureAwait(true);
            return;
        }

        var info = await session.State(ct).ConfigureAwait(true);
        var excerpt = info.Selection is { Kind: not CodebaseSelectionKind.None } selection
            ? await session.ReadLines(selection.Line, 20, ct).ConfigureAwait(true)
            : [];
        var next = State.Snapshot(info) with
        {
            Status = status,
            Excerpt = excerpt,
            LastTrashPlanId = trash?.PlanId ?? State.LastTrashPlanId,
            LastTrashOutcome = trash?.Reason ?? State.LastTrashOutcome,
        };
        await Show(next).ConfigureAwait(true);
    }

    private static (string Kind, string Path) ParseTreeNode(string id)
        => id.StartsWith("file:", StringComparison.Ordinal) ? ("file", id["file:".Length..])
            : id.StartsWith("symbol:", StringComparison.Ordinal) ? ("symbol", id["symbol:".Length..])
            : id.StartsWith("diag:", StringComparison.Ordinal) ? ("diagnostic", id["diag:".Length..])
            : id.StartsWith("hunk:", StringComparison.Ordinal) ? ("diff-hunk", id["hunk:".Length..])
            : id.StartsWith("task:", StringComparison.Ordinal) ? ("task", id["task:".Length..])
            : ("file", id);

    // ── Render (pure over CodebaseScreenState) ───────────────────────────────

    protected override Node Render(CodebaseScreenState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        var selection = state.Selection ?? CodebaseSelection.None;
        var tasks = state.Tasks ?? [];
        var tree = CodebaseSessionProjection.TreeFromRepository(state.Repository ?? "", state.TreeFiles ?? [], out _);
        var treeProps = new TreeProps(
            tree,
            AutomationName: "Codebase tree",
            SelectedId: CodebaseSessionProjection.SelectedTreeNodeId(selection),
            ExpandedIds: CodebaseSessionProjection.ExpandedFolderIds(state.ExpandedPaths ?? []));
        var diffProps = new CodeDiffProps("Selected file", AutomationName: "Selected file view");
        var kanbanProps = new KanbanProps(
            "Work tasks",
            TaskColumns,
            tasks.Select(static task => new KanbanCardItem(
                "task:" + task.WorkId,
                CodebaseSessionProjection.TaskColumn(task),
                task.Title,
                $"{task.Owner} · {task.Done}/{task.Total}",
                CodebaseSessionProjection.TaskStatusLabel(task),
                task.Owner)).ToArray(),
            AutomationName: "IWork tasks",
            SelectedCardId: selection.Kind == CodebaseSelectionKind.Task ? "task:" + (selection.Path ?? selection.Detail) : null);
        var searchProps = new SearchBoxProps("Search symbols and files", AutomationName: "Search codebase");

        var defaultRepo = ResolveDefaultWorkspacePath(_configuration);
        var toolbarActions = new List<Node>();
        if (string.IsNullOrWhiteSpace(state.Repository))
        {
            toolbarActions.Add(PrimaryButton("Open Current Workspace", "folder-open").Key("codebase:open-workspace-toolbar").Small().Sends(new CodebaseOpen()).ToNode());
        }
        toolbarActions.Add(SoftButton("Refresh", "refresh-cw").Key("refresh").Small().Sends(new CodebaseRefresh()).ToNode());
        toolbarActions.Add(GhostButton("Trash selected", "trash-2").Key("trash").Small().Sends(new CodebaseTrash()).ToNode());

        var toolbar = HStack(Space.Sm)[
            Heading("Codebase", 2, state.Repository ?? "No repository opened"),
            StatusWord(state.Repository is null ? StatusKind.Idle : StatusKind.Done, state.Repository is null ? "Closed" : "Open"),
            FlexSpacer(),
            OverflowSafeActionRow(toolbarActions, maxVisible: 3, automationName: "Codebase toolbar actions")
        ];

        var sidebar = VStack(Space.Sm, [
            SectionHeader("Repository"),
            Child<ISearchBoxControl, SearchBoxProps>(SearchKey, searchProps),
            Child<ITreeControl, TreeProps>(TreeKey, treeProps),
        ]);

        var excerpt = state.Excerpt ?? [];
        var symbols = state.Symbols ?? [];
        var openWorkspaceCard = string.IsNullOrWhiteSpace(state.Repository)
            ? Card(
                "Open Workspace or Repository",
                "No repository is currently bound. Open the current IntoChat workspace in one click or enter a local repository path.")[
                VStack(
                    Space.Sm,
                    HStack(
                        Space.Sm,
                        PrimaryButton("Open Current Workspace", "folder-open")
                            .Key("codebase:open-workspace")
                            .Small()
                            .Sends(new CodebaseOpen())
                            .ToNode(),
                        TextField("Repository path", defaultRepo)
                            .Key("codebase:repo-input")
                            .NoLabel()
                            .Value(defaultRepo)
                            .Sends(new CodebaseOpen())
                            .ToNode()))
            ].ToNode()
            : null;
        var receipts = state.RecentGiReceipts ?? [];
        var latestReceipt = receipts.Length > 0 ? receipts[^1] : null;
        var feedbackDomain = latestReceipt?.ActiveVennHeadId ?? "intochat/codebase-guardian";
        var feedbackContext = selection.Kind != CodebaseSelectionKind.None ? DescribeSelectionText(selection) : (state.Repository ?? "codebase");
        var feedbackActionPos = latestReceipt?.SelectedRoute is { Length: > 0 } posRoute && posRoute != "none" ? posRoute : "approve-clean-ddd-csharp";
        var feedbackActionNeg = latestReceipt?.SelectedRoute is { Length: > 0 } negRoute && negRoute != "none" ? negRoute : "reject-swallow-catch";
        var giSummaryText = latestReceipt is not null
            ? string.Create(
                CultureInfo.InvariantCulture,
                $"{(latestReceipt.UsedSystemOneFastPath ? "S1 Fast" : "S2 Assisted")} · {latestReceipt.DecisionGateMode} · {latestReceipt.ActiveVennHeadId ?? "base"} -> {latestReceipt.SelectedRoute} · {latestReceipt.WokenZettelCount} Zettels · {latestReceipt.GateLatencyMs:0.##} ms · {latestReceipt.EstimatedTokensOffloaded} tok offloaded · {latestReceipt.OutcomeStatus}")
            : "GI Turn Receipt · Standby (ready for S1/S2 telemetry)";
        var giReceiptStrip = HStack(Space.Xs)[
            latestReceipt is not null
                ? MasteryBadge(
                    latestReceipt.UsedSystemOneFastPath ? "S1 Fast Path" : "S2 Assisted",
                    passRate: latestReceipt.Confidence,
                    ece: 0.0,
                    state: latestReceipt.UsedSystemOneFastPath ? "mastered" : "evaluating",
                    automationName: "GI turn receipt badge")
                : StatusPill(StatusKind.Idle, "GI Standby"),
            Text(giSummaryText).Tabular(),
            FlexSpacer(),
            OverflowSafeActionRow(
            [
                SoftButton("+1", "thumbs-up")
                    .Key("codebase:gi-positive")
                    .Small()
                    .Sends(new CodebaseGiFeedback(latestReceipt?.TurnId, feedbackDomain, feedbackContext, feedbackActionPos, 1.0))
                    .ToNode(),
                GhostButton("-1", "thumbs-down")
                    .Key("codebase:gi-negative")
                    .Small()
                    .Sends(new CodebaseGiFeedback(latestReceipt?.TurnId, feedbackDomain, feedbackContext, feedbackActionNeg, -1.0))
                    .ToNode(),
            ], maxVisible: 2, automationName: "GI feedback actions")
        ];

        Node? excerptBlock = excerpt.Length > 0
            ? CodeFeatureBlock(
                selection.Path ?? "Excerpt",
                string.Join("\n", excerpt.Take(20).Select(static line => string.Create(CultureInfo.InvariantCulture, $"{line.Number,4} | {line.Text}"))),
                language: InferCodeLanguage(selection.Path),
                showLineNumbers: false,
                allowCopy: true,
                maxHeight: 260,
                automationName: "File excerpt")
            : null;

        Node? symbolsBlock = symbols.Length > 0
            ? VStack(Space.Xs, [
                SectionHeader("Symbols"),
                .. symbols.Take(10).Select(static hit => (Node)Text(string.Create(CultureInfo.InvariantCulture, $"{hit.Kind} {hit.Name} — {hit.RelativePath}:{hit.Line}")).Tabular())
            ]).ToNode()
            : null;

        Node diffControl = Child<IDiffControl, CodeDiffProps>(DiffKey, diffProps);
        Node codeAndContextPane = (excerptBlock is not null || symbolsBlock is not null)
            ? SplitPane(
                diffControl,
                VStack(Space.Sm, [excerptBlock, symbolsBlock]),
                leadingExtent: 480,
                sidebarCollapsible: true,
                minLeadingExtent: 280,
                maxLeadingExtent: 720,
                extentStorageKey: "codebase:diff-split")
            : diffControl;

        var stage = VStack(Space.Sm, [
            openWorkspaceCard,
            AdaptiveToolbar("Selected file", subtitle: selection.Path ?? "Nothing selected", automationName: "Selected file header"),
            giReceiptStrip,
            selection.Kind != CodebaseSelectionKind.None
                ? Banner("Selection", DescribeSelectionText(selection), tone: "neutral", key: "selection-banner")
                : null,
            codeAndContextPane,
            selection.Kind == CodebaseSelectionKind.None && excerpt.Length == 0 && symbols.Length == 0 && !string.IsNullOrWhiteSpace(state.Repository)
                ? Empty("Select a file or symbol", "Choose any file in the repository tree or search symbols to inspect diffs and excerpts.")
                : null,
        ]);

        var selectedTaskId = selection.Kind == CodebaseSelectionKind.Task ? selection.Path ?? selection.Detail : null;
        var inspector = VStack(Space.Sm, [
            SectionHeader("Tasks"),
            Child<IKanbanControl, KanbanProps>(TasksKey, kanbanProps),
            selectedTaskId is { Length: > 0 }
                ? HStack(Space.Sm, [
                    SoftButton("Complete", "check").Key("complete-task").Small().Sends(new CodebaseCompleteTask(selectedTaskId)).ToNode(),
                    GhostButton("Cancel", "x").Key("cancel-task").Small().Sends(new CodebaseCancelTask(selectedTaskId)).ToNode(),
                ]).ToNode()
                : null,
            state.Status.Length > 0 ? Text(state.Status).ToNode() : null,
        ]);

        return AppShell("codebase-shell", sidebar, stage, toolbar, inspector, automationName: "Codebase");
    }

    private static string ResolveDefaultWorkspacePath(IConfiguration? configuration)
    {
        var configured = configuration?["IntoChatOS:Repositories:os"]
            ?? Environment.GetEnvironmentVariable("IntoChatOS__Repositories__os");
        if (!string.IsNullOrWhiteSpace(configured) && Directory.Exists(configured))
        {
            return Path.GetFullPath(configured);
        }

        var current = Directory.GetCurrentDirectory();
        for (var dir = new DirectoryInfo(current); dir is not null; dir = dir.Parent)
        {
            var gitPath = Path.Combine(dir.FullName, ".git");
            if (Directory.Exists(gitPath) || File.Exists(gitPath))
            {
                return dir.FullName;
            }
        }

        return current;
    }

    private static string InferCodeLanguage(string? path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return "text";
        }

        if (path.EndsWith(".cs", StringComparison.OrdinalIgnoreCase)) { return "csharp"; }
        if (path.EndsWith(".feature", StringComparison.OrdinalIgnoreCase)) { return "gherkin"; }
        if (path.EndsWith(".dart", StringComparison.OrdinalIgnoreCase)) { return "dart"; }
        if (path.EndsWith(".json", StringComparison.OrdinalIgnoreCase)) { return "json"; }
        if (path.EndsWith(".md", StringComparison.OrdinalIgnoreCase)) { return "markdown"; }
        return "text";
    }

    private static string DescribeSelectionText(CodebaseSelection selection)
    {
        var where = selection.Path ?? "";
        if (selection.Line is { } line) { where += ":" + line.ToString(CultureInfo.InvariantCulture); }
        return string.IsNullOrWhiteSpace(selection.Symbol) ? where : $"{where} ({selection.Symbol})";
    }
}
