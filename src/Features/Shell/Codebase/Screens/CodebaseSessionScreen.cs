using DigitalBrain;
using DigitalBrain.Invocation;
using DigitalBrain.Neurons;
using DigitalBrain.UI;
using DigitalBrain.UI.Commands;
using IntoChat.OS.Modules.AI.Memory;
using IntoChat.OS.Modules.Apps.Session;
using IntoChat.OS.Modules.UI.Controls;
using IntoChat.OS.Modules.Workspace.Session;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace IntoChat.OS.Apps.Codebase;

[Neuron("app.codebase")]
[Screen("app.codebase", Title = "Codebase", Icon = "folder-tree", Category = "Engineering")]
public sealed partial class CodebaseSessionScreen : WorkbenchScreenBase<CodebaseScreenState>
{
    public const string AppName = "codebase";
    public const string TreeKey = "tree";
    public const string DiffKey = "diff";
    public const string TasksKey = "tasks";
    public const string SearchKey = "search";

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
        await FollowWorkOptionalAsync().ConfigureAwait(true);
        await FollowChild<ITreeControl, SelectionChanged>(TreeKey).ConfigureAwait(true);
        await FollowChild<ITreeControl, NodeExpanded>(TreeKey).ConfigureAwait(true);
        await FollowChild<ISearchBoxControl, Searched>(SearchKey).ConfigureAwait(true);
        await FollowChild<IKanbanControl, SelectionChanged>(TasksKey).ConfigureAwait(true);
        await RefreshAsync("activated", cancellationToken).ConfigureAwait(true);
    }

    [On]
    public async Task OnSelectionChanged(SelectionChanged? changed, CancellationToken ct = default)
    {
        if (changed is null || Session is not { } session) { return; }
        if (SignalChild == TasksKey) { await SelectTaskAsync(changed.Id, ct).ConfigureAwait(true); return; }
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
        if (searched is null || SignalChild != SearchKey || Session is not { } session || string.IsNullOrWhiteSpace(searched.Value)) { return; }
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

    [On]
    public async Task OnOpen(CodebaseOpen open, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(open);
        if (Session is not { } session) { await Show(State with { Status = "Codebase session is unavailable." }).ConfigureAwait(true); return; }
        var requested = !string.IsNullOrWhiteSpace(open.Repository)
            ? open.Repository.Trim()
            : (!string.IsNullOrWhiteSpace(open.Value) ? open.Value.Trim() : WorkspaceScreenSupport.ResolveDefaultWorkspacePath(_configuration));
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
    public Task OnRefresh(CodebaseRefresh refresh, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(refresh);
        return RefreshAsync("Refreshed", ct);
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
        if (Session is not { } session) { await Show(State with { Status = "Codebase session is unavailable." }).ConfigureAwait(true); return; }
        var latest = (State.RecentGiReceipts ?? []).LastOrDefault();
        var domain = !string.IsNullOrWhiteSpace(feedback.Domain) ? feedback.Domain! : (latest?.ActiveVennHeadId ?? "intochat/codebase-guardian");
        var contextText = !string.IsNullOrWhiteSpace(feedback.ContextText) ? feedback.ContextText! : (State.Selection?.Describe() ?? State.Repository ?? "codebase");
        var action = !string.IsNullOrWhiteSpace(feedback.Action)
            ? feedback.Action!
            : (latest?.SelectedRoute is { Length: > 0 } r && r != "none" ? r : (feedback.Score >= 0 ? "approve-clean-ddd-csharp" : "reject-swallow-catch"));
        var outcome = await session.RecordTurnOutcome(domain, contextText, action, feedback.Score, feedback.TurnId ?? latest?.TurnId, ct).ConfigureAwait(true);
        var recompileTag = outcome.TriggeredRecompile ? $" · recompiled v{outcome.AutoCompileVersion}" : string.Empty;
        await RefreshAsync($"GI feedback {(feedback.Score >= 0 ? "+1" : "-1")} recorded on {outcome.Domain}{recompileTag}.", ct).ConfigureAwait(true);
    }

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

    protected override Node Render(CodebaseScreenState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        return CodebaseSessionView.Render(state, _configuration, new CodebaseSessionView.ChildSlots(
            Child<ISearchBoxControl, SearchBoxProps>,
            Child<ITreeControl, TreeProps>,
            Child<IDiffControl, CodeDiffProps>,
            Child<IKanbanControl, KanbanProps>));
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

    private async Task FollowWorkOptionalAsync()
    {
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
    }

    private async Task SelectTaskAsync(string workId, CancellationToken ct)
    {
        if (Session is not { } session || string.IsNullOrWhiteSpace(workId)) { return; }
        var id = workId.StartsWith("task:", StringComparison.Ordinal) ? workId["task:".Length..] : workId;
        await session.Select("task", id, cancellationToken: ct).ConfigureAwait(true);
        await RefreshAsync($"Selected task {id}", ct).ConfigureAwait(true);
    }

    private async Task RefreshAsync(string status, CancellationToken ct, CodebaseTrashResult? trash = null)
    {
        if (Session is not { } session) { await Show(State with { Status = status }).ConfigureAwait(true); return; }
        var info = await session.State(ct).ConfigureAwait(true);
        var excerpt = info.Selection is { Kind: not CodebaseSelectionKind.None } selection ? await session.ReadLines(selection.Line, 20, ct).ConfigureAwait(true) : [];
        await Show(State.Snapshot(info) with
        {
            Status = status,
            Excerpt = excerpt,
            LastTrashPlanId = trash?.PlanId ?? State.LastTrashPlanId,
            LastTrashOutcome = trash?.Reason ?? State.LastTrashOutcome,
        }).ConfigureAwait(true);
    }

    private static (string Kind, string Path) ParseTreeNode(string id)
        => id.StartsWith("file:", StringComparison.Ordinal) ? ("file", id["file:".Length..])
            : id.StartsWith("symbol:", StringComparison.Ordinal) ? ("symbol", id["symbol:".Length..])
            : id.StartsWith("diag:", StringComparison.Ordinal) ? ("diagnostic", id["diag:".Length..])
            : id.StartsWith("hunk:", StringComparison.Ordinal) ? ("diff-hunk", id["hunk:".Length..])
            : id.StartsWith("task:", StringComparison.Ordinal) ? ("task", id["task:".Length..])
            : ("file", id);
}
