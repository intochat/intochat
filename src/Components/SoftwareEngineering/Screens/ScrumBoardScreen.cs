/*
# SWE Scrum Board
Role: Engineering
Shipped: true
Operations: open, select-scope, move-card, set-wip-limit, ask-scrum-master

7-column Software Engineering Scrum Board (`app.swe-board`) with Area / Project / Milestone
scope switching, live parallel worker lanes (Workers 1..3 with owned-path fence badges),
RelateDB + Linear bidirectional card sync, and a 1:1 @scrum-master chat thread.
*/
using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using DigitalBrain;
using DigitalBrain.Contracts;
using DigitalBrain.Invocation;
using DigitalBrain.Neurons;
using DigitalBrain.Rules;
using DigitalBrain.UI;
using DigitalBrain.UI.Commands;
using IntoChat.OS.Host.Apps;
using IntoChat.OS.Host.Logging;
using IntoChat.OS.Modules.Apps;
using IntoChat.OS.UI;
using IntoChat.SoftwareEngineering;
using IntoChat.SoftwareEngineering.Contracts;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using static IntoChat.OS.UI.Kit;

namespace IntoChat.SoftwareEngineering.Screens;

[Signal("swe-board.open")]
public sealed record ScrumBoardOpen(string? ScopeId = null, string? MilestoneSlug = null) : Signal;

[Signal("swe-board.select-scope")]
public sealed record ScrumBoardSelectScope(string? ScopeId = null) : Signal;

[Signal("swe-board.move-card")]
public sealed record ScrumBoardMoveCard(string? CardId = null, string? ColumnId = null, int Index = 0) : Signal;

[Signal("swe-board.set-wip-limit")]
public sealed record ScrumBoardSetWipLimit(int WipLimit = SweExperienceDefaults.DefaultMaxParallelWorkers) : Signal;

[Signal("swe-board.ask-scrum-master")]
public sealed record ScrumBoardAskScrumMaster(string? Message = null) : Signal;

[JsonSourceGenerationOptions(JsonSerializerDefaults.Web)]
[JsonSerializable(typeof(ScrumBoardState))]
[JsonSerializable(typeof(ScrumBoardOpen))]
[JsonSerializable(typeof(ScrumBoardSelectScope))]
[JsonSerializable(typeof(ScrumBoardMoveCard))]
[JsonSerializable(typeof(ScrumBoardSetWipLimit))]
[JsonSerializable(typeof(ScrumBoardAskScrumMaster))]
public sealed partial class ScrumBoardJsonContext : JsonSerializerContext;

[Neuron("app.swe-board")]
[Screen("app.swe-board", Title = "SWE Scrum Board", Icon = "kanban", Category = "Engineering", Launch = AppLaunch.Maximized)]
[Reacts(typeof(object), typeof(IssueRefined))]
[Reacts(typeof(object), typeof(IssueDispatchedToDev))]
[Reacts(typeof(object), typeof(StoryPrOpened))]
[Reacts(typeof(object), typeof(MilestoneReadyForRelease))]
[Reacts(typeof(object), typeof(ReleaseSignOffRequested))]
public sealed class ScrumBoardScreen : AggregateScreen<ScrumBoardState>
{
    public const string AppName = SweExperienceDefaults.BoardAppKey;
    public const string ScopeSelectorKey = "scope-selector";
    public const string KanbanChildKey = "lifecycle-board";
    public const string ScrumChatKey = "scrum-chat";

    static ScrumBoardScreen()
    {
        RuntimeProtocol.Register(ScrumBoardJsonContext.Default);
    }

    private readonly ILogger<ScrumBoardScreen>? _logger;

    public ScrumBoardScreen() : this(null) { }

    [ActivatorUtilitiesConstructor]
    public ScrumBoardScreen(ILogger<ScrumBoardScreen>? logger = null)
    {
        _logger = logger;
    }

    public static AppBundle Bundle => AppBundle.FromScreen<ScrumBoardScreen>(
        AppName,
        "1.0.0",
        description: "7-column SWE Scrum Board with parallel WIP scheduling, zero-overlap path fences, Linear + RelateDB sync, and @scrum-master chat.",
        operations:
        [
            new("open", "Open the SWE Scrum Board, optionally focusing a scope or milestone."),
            new("select-scope", "Switch the board scope across Area, Project, or Milestone."),
            new("move-card", "Move a story card across the 7 lifecycle columns and sync Linear."),
            new("set-wip-limit", "Update the Deliver column parallel WIP limit (1..12)."),
            new("ask-scrum-master", "Send a message directly to @scrum-master in the 1:1 thread."),
        ],
        toolbar:
        [
            new("open", Icon: "kanban", Label: "Refresh Board"),
            new("set-wip-limit", Icon: "sliders-horizontal", Label: "WIP Limit"),
        ]);

    public new ScrumBoardState State => base.State;

    public View Render() => PreviewView(State);

    private ILogger Log => _logger ?? OsConsoleLog.For<ScrumBoardScreen>();

    protected override async Task OnActivate(CancellationToken cancellationToken)
    {
        AppActivationScope.Notify(this);
        await base.OnActivate(cancellationToken);
        await FollowChild<ISweComboBoxMount, SelectionChanged>(ScopeSelectorKey);
        await FollowChild<ISweKanbanMount, CardMoved>(KanbanChildKey);
        await FollowChild<ISweKanbanMount, SelectionChanged>(KanbanChildKey);
        await FollowChild<ISweChatThreadMount, Submitted>(ScrumChatKey);

        var hydrated = await ScrumMasterSupport.HydrateFromTwinsAsync(Brain, Context, State, cancellationToken);
        if (hydrated != State)
        {
            await Show(hydrated);
        }
    }

    [On]
    public async Task Open(ScrumBoardOpen request)
    {
        ArgumentNullException.ThrowIfNull(request);
        var basis = await ScrumMasterSupport.HydrateFromTwinsAsync(Brain, Context, State);
        var targetScope = !string.IsNullOrWhiteSpace(request.ScopeId)
            ? request.ScopeId
            : (!string.IsNullOrWhiteSpace(request.MilestoneSlug) ? $"milestone:{request.MilestoneSlug.Trim()}" : null);

        if (string.IsNullOrWhiteSpace(targetScope))
        {
            await Show(basis);
            return;
        }

        var decision = basis.SelectScope(targetScope);
        await ApplyDecisionAsync(decision);
    }

    [On]
    public Task SelectScope(ScrumBoardSelectScope request)
    {
        ArgumentNullException.ThrowIfNull(request);
        return ApplyDecisionAsync(State.SelectScope(request.ScopeId));
    }

    [On]
    public async Task MoveCard(ScrumBoardMoveCard request)
    {
        ArgumentNullException.ThrowIfNull(request);
        var decision = State.MoveCard(request.CardId, request.ColumnId, request.Index);
        await ApplyDecisionAsync(decision);

        if (decision.IsAccepted && !string.IsNullOrWhiteSpace(request.CardId) && !string.IsNullOrWhiteSpace(request.ColumnId))
        {
            await ScrumMasterSupport.SyncIssueColumnAsync(Brain, Context, request.CardId, ScrumBoardColumns.Normalize(request.ColumnId));
        }
    }

    [On]
    public Task SetWipLimit(ScrumBoardSetWipLimit request)
    {
        ArgumentNullException.ThrowIfNull(request);
        // ScreenBaseline sends {} which deserializes WipLimit = 0; treat <= 0 in empty-payload calls as default 3.
        var effectiveLimit = request.WipLimit == 0 && LastRejection is null
            ? SweExperienceDefaults.DefaultMaxParallelWorkers
            : request.WipLimit;
        return ApplyDecisionAsync(State.SetWipLimit(effectiveLimit));
    }

    [On]
    public async Task AskScrumMaster(ScrumBoardAskScrumMaster request)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (string.IsNullOrWhiteSpace(request.Message))
        {
            await Show(State);
            return;
        }

        await RouteMessageToScrumMasterAsync(request.Message.Trim());
    }

    [On]
    public Task OnSelectionChanged(SelectionChanged signal)
    {
        ArgumentNullException.ThrowIfNull(signal);
        if (string.IsNullOrWhiteSpace(signal.Id))
        {
            return Task.CompletedTask;
        }

        if (string.Equals(SignalChild, ScopeSelectorKey, StringComparison.Ordinal))
        {
            return ApplyDecisionAsync(State.SelectScope(signal.Id));
        }

        if (string.Equals(SignalChild, KanbanChildKey, StringComparison.Ordinal))
        {
            return string.Equals(State.SelectedCardId, signal.Id, StringComparison.OrdinalIgnoreCase)
                ? Task.CompletedTask
                : Show(State with { SelectedCardId = signal.Id });
        }

        return Task.CompletedTask;
    }

    [On]
    public async Task OnCardMoved(CardMoved moved)
    {
        ArgumentNullException.ThrowIfNull(moved);
        if (SignalChild is not null && !string.Equals(SignalChild, KanbanChildKey, StringComparison.Ordinal))
        {
            return;
        }

        if (string.IsNullOrWhiteSpace(moved.CardId) || string.IsNullOrWhiteSpace(moved.ColumnId))
        {
            return;
        }

        var decision = State.MoveCard(moved.CardId, moved.ColumnId, moved.Index);
        await ApplyDecisionAsync(decision);

        if (decision.IsAccepted)
        {
            await ScrumMasterSupport.SyncIssueColumnAsync(Brain, Context, moved.CardId, ScrumBoardColumns.Normalize(moved.ColumnId));
        }
    }

    [On]
    public async Task OnSubmitted(Submitted submitted)
    {
        ArgumentNullException.ThrowIfNull(submitted);
        if (SignalChild is not null && !string.Equals(SignalChild, ScrumChatKey, StringComparison.Ordinal))
        {
            return;
        }

        if (submitted.Values is null)
        {
            return;
        }

        var text = submitted.Values.GetValueOrDefault("text")
            ?? submitted.Values.GetValueOrDefault("message")
            ?? submitted.Values.Values.FirstOrDefault();

        if (string.IsNullOrWhiteSpace(text))
        {
            return;
        }

        await RouteMessageToScrumMasterAsync(text.Trim());
    }

    [On]
    public Task OnIssueRefined(IssueRefined signal)
    {
        ArgumentNullException.ThrowIfNull(signal);
        return string.IsNullOrWhiteSpace(signal.LinearIssueId)
            ? Task.CompletedTask
            : Show(State.ApplyIssueRefined(signal));
    }

    [On]
    public Task OnIssueDispatchedToDev(IssueDispatchedToDev signal)
    {
        ArgumentNullException.ThrowIfNull(signal);
        return string.IsNullOrWhiteSpace(signal.LinearIssueId)
            ? Task.CompletedTask
            : Show(State.ApplyIssueDispatchedToDev(signal));
    }

    [On]
    public Task OnStoryPrOpened(StoryPrOpened signal)
    {
        ArgumentNullException.ThrowIfNull(signal);
        return string.IsNullOrWhiteSpace(signal.LinearIssueId)
            ? Task.CompletedTask
            : Show(State.ApplyStoryPrOpened(signal));
    }

    [On]
    public Task OnMilestoneReadyForRelease(MilestoneReadyForRelease signal)
    {
        ArgumentNullException.ThrowIfNull(signal);
        return string.IsNullOrWhiteSpace(signal.MilestoneSlug)
            ? Task.CompletedTask
            : Show(State.ApplyMilestoneReadyForRelease(signal));
    }

    [On]
    public Task OnReleaseSignOffRequested(ReleaseSignOffRequested signal)
    {
        ArgumentNullException.ThrowIfNull(signal);
        return string.IsNullOrWhiteSpace(signal.MilestoneSlug)
            ? Task.CompletedTask
            : Show(State.ApplyReleaseSignOffRequested(signal));
    }

    protected override Node Render(ScrumBoardState state)
    {
        ArgumentNullException.ThrowIfNull(state);

        var health = state.ComputeFenceHealth();
        var scopedCards = state.ScopedCards();
        var scopeOptions = state.EffectiveScopes
            .Select(static s => new ComboBoxOption(s.Id, s.Label))
            .ToArray();

        var columns = ScrumBoardColumns.All
            .Select(col => new KanbanColumnItem(
                col.Id,
                col.Title,
                col.Icon,
                col.Id == ScrumBoardColumns.Deliver ? state.WipLimit : null))
            .ToArray();

        var kanbanCards = scopedCards
            .Select(c => new KanbanCardItem(
                c.Id,
                ScrumBoardColumns.Normalize(c.ColumnId),
                c.Title,
                c.Subtitle ?? (c.OwnedPaths.Length > 0 ? string.Join(", ", c.OwnedPaths) : null),
                c.WorkerSlot is { } slot ? $"W{slot}" : c.MilestoneSlug,
                c.Assignee))
            .ToArray();

        var scopeSelector = Child<ISweComboBoxMount, ComboBoxProps>(
            ScopeSelectorKey,
            new ComboBoxProps(
                "Area / Project / Milestone",
                scopeOptions,
                SelectedId: state.SelectedScopeId,
                AutomationName: "Board Scope Selector"));

        var kpiStrip = Grid(3, Space.Sm)[
            StatCard(
                "kpi-milestone-branch",
                "Active Milestone Branch",
                $"milestone/{state.ActiveMilestoneSlug}",
                state.MilestoneStatus,
                BadgeTone.Accent,
                "git-branch"),
            StatCard(
                "kpi-parallel-wip",
                "Parallel WIP",
                string.Create(CultureInfo.InvariantCulture, $"{health.ActiveLanes}/{state.WipLimit}"),
                health.ActiveLanes == 0 ? "All lanes idle" : $"{health.ActiveLanes} lane(s) delivering",
                health.ActiveLanes >= state.WipLimit ? BadgeTone.Working : BadgeTone.Done,
                "cpu"),
            StatCard(
                "kpi-fence-health",
                "Zero-Overlap Fence",
                health.IsHealthy ? "Healthy (0 overlaps)" : $"{health.ConflictCount} conflict(s)",
                string.Create(CultureInfo.InvariantCulture, $"{health.FencedPathCount} active path fence(s)"),
                health.IsHealthy ? BadgeTone.Done : BadgeTone.Error,
                "shield-check")
        ];

        var kanbanBoard = Child<ISweKanbanMount, KanbanProps>(
            KanbanChildKey,
            new KanbanProps(
                $"Lifecycle Board · milestone/{state.ActiveMilestoneSlug}",
                columns,
                kanbanCards,
                AutomationName: "SWE 7-Column Lifecycle Board",
                SelectedCardId: state.SelectedCardId));

        var lanesStrip = VStack(Space.Xs)[
            SectionHeader("Active Parallel Worker Lanes", $"Slots 1..{SweExperienceDefaults.DefaultMaxParallelWorkers}"),
            Grid(3, Space.Sm, [.. state.EffectiveWorkerLanes.Select(RenderWorkerLaneCard)])
        ];

        var body = VStack(Space.Md)[
            LastRejection is not null
                ? Banner("Scrum Board rule refused action", string.Join(" ", LastRejection.Messages), tone: "error")
                : null,
            HStack(Space.Md)[
                scopeSelector,
                FlexSpacer(),
                StatusPill(health.IsHealthy ? StatusKind.Done : StatusKind.Error, health.IsHealthy ? "Fences Disjoint" : "Fence Conflict"),
                Button("-1 WIP").Key("wip-dec").Small().Sends(new ScrumBoardSetWipLimit(Math.Max(1, state.WipLimit - 1))).Disabled(state.WipLimit <= 1),
                Button("+1 WIP").Key("wip-inc").Small().Sends(new ScrumBoardSetWipLimit(Math.Min(12, state.WipLimit + 1))).Disabled(state.WipLimit >= 12)
            ],
            kpiStrip,
            kanbanBoard,
            lanesStrip
        ];

        var toolbar = HeaderBar(
            "SWE Scrum Board",
            state.Status,
            StatusPill(health.ActiveLanes > 0 ? StatusKind.Working : StatusKind.Idle, $"{health.ActiveLanes}/{state.WipLimit} WIP"),
            PrimaryButton("Refresh", "refresh-cw").Key("swe-board-refresh").Small().Sends(new ScrumBoardOpen()));

        var chatInspector = VStack(Space.Sm)[
            SectionHeader("@scrum-master", "1:1 Orchestration Thread"),
            Child<ISweChatThreadMount, ChatThreadProps>(
                ScrumChatKey,
                new ChatThreadProps(
                    Placeholder: "Message @scrum-master…",
                    Status: "ready",
                    EmptyText: "Ask @scrum-master about parallel WIP, path fences, or milestone readiness.",
                    AutomationName: "@scrum-master Chat Thread",
                    Title: "@scrum-master",
                    Presence: "online",
                    AvatarKind: "agent"))
        ];

        return AppShell(
            "swe-board-shell",
            sidebar: null,
            body: body,
            toolbar: toolbar,
            inspector: chatInspector,
            automationName: "SWE Scrum Board",
            transition: state.LastTransition);
    }

    private static Node RenderWorkerLaneCard(ScrumWorkerLane lane)
    {
        var active = !string.IsNullOrWhiteSpace(lane.IssueId);
        var branch = active ? (lane.BranchName ?? $"feat/{lane.IssueId}") : "—";
        var paths = lane.OwnedPaths is { Length: > 0 } ? lane.OwnedPaths : [];

        return Card(
            string.Create(CultureInfo.InvariantCulture, $"Worker {lane.Slot}"),
            active ? $"{lane.IssueId} · {branch}" : "Idle slot")[
            VStack(Space.Xs)[
                HStack(Space.Xs)[
                    StatusPill(active ? StatusKind.Working : StatusKind.Idle, lane.Status),
                    active ? MutedText(branch).Tabular().ToNode() : MutedText("Available for dispatch").ToNode()
                ],
                paths.Length > 0
                    ? HStack(Space.Xs, [.. paths.Select(p => (Node)new TagPill(p, "accent", "folder"))])
                    : MutedText("No active path fence").ToNode()
            ]
        ];
    }

    private async Task RouteMessageToScrumMasterAsync(string text)
    {
        var reply = await ScrumMasterSupport.SendToScrumMasterAsync(Brain, Context, State, text);
        var nextIndex = State.EffectiveChatMessages.Length + 1;
        var userEntry = new ScrumChatEntry($"u-{nextIndex}", "user", text);
        var assistantEntry = new ScrumChatEntry($"a-{nextIndex}", "assistant", reply);

        await Show(State with
        {
            ChatMessages = [.. State.EffectiveChatMessages, userEntry, assistantEntry],
            Status = reply,
        });

        await TryAppendThreadMessageAsync(new ThreadMessage(userEntry.Id, "user", userEntry.Text));
        await TryAppendThreadMessageAsync(new ThreadMessage(assistantEntry.Id, "assistant", assistantEntry.Text));
    }

    private async Task TryAppendThreadMessageAsync(ThreadMessage message)
    {
        if (Context.ClassOf("control.chatThread") is null)
        {
            return;
        }

        try
        {
            await Send(new Command(
                ScrumChatKey,
                "control.appendMessage",
                RuntimeProtocol.SerializeToElement(new AppendMessage(message), typeof(AppendMessage))));
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            Log.LogDebug(error, "Optional control.chatThread append skipped.");
        }
    }
}
