/*
# Engineer
Role: Engineering
Shipped: true
Operations: open, set-mode, select-story, approve-release, ask-engineer

Unified 3-pane Software Engineering workbench (`app.engineer`) projecting real Domain Twins (`ILinearTeam`,
`IWork`, `IWorkspaceFiles`) across Flow, Architecture, Code, and QA & Release lenses with `[PersonOnly]`
owner release sign-off.
*/
using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using DigitalBrain;
using DigitalBrain.Access;
using DigitalBrain.Contracts;
using DigitalBrain.Invocation;
using DigitalBrain.Neurons;
using DigitalBrain.Rules;
using DigitalBrain.UI;
using DigitalBrain.UI.Commands;
using DigitalBrain.Units;
using IntoChat.CiRunners;
using IntoChat.OS.Apps;
using IntoChat.OS.Modules.AI.Memory;
using IntoChat.OS.Modules.Apps;
using IntoChat.OS.Modules.Apps.Session;
using IntoChat.OS.Modules.Linear;
using IntoChat.OS.Modules.Linear.Signals;
using IntoChat.OS.Modules.UI.Controls;
using IntoChat.OS.UI;
using IntoChat.SoftwareEngineering.Contracts;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using static IntoChat.OS.UI.Kit;

namespace IntoChat.SoftwareEngineering;

public enum EngineerMode
{
    Flow,
    Architecture,
    Code,
    Qa,
}

[GenerateSerializer, Alias("swe.engineer-story")]
public sealed record EngineerStoryItem(
    [property: Id(0)] string Identifier,
    [property: Id(1)] string Title,
    [property: Id(2)] string Status = "Todo",
    [property: Id(3)] string? Milestone = null,
    [property: Id(4)] string? Assignee = null);

[GenerateSerializer, Alias("swe.engineer-work")]
public sealed record EngineerWorkItem(
    [property: Id(0)] string WorkId,
    [property: Id(1)] string Owner,
    [property: Id(2)] string Key,
    [property: Id(3)] string Title,
    [property: Id(4)] string Phase,
    [property: Id(5)] int Done,
    [property: Id(6)] int Total,
    [property: Id(7)] string? Error = null);

[GenerateSerializer, Alias("swe.engineer-state")]
public sealed record EngineerState(
    [property: Id(0)] EngineerMode Mode = EngineerMode.Flow,
    [property: Id(1)] string SelectedStoryId = "",
    [property: Id(2)] string StatusBanner = "Ready — 3 workers idle",
    [property: Id(3)] string MilestoneSlug = "",
    [property: Id(4)] string DevBoxId = SweExperienceDefaults.DefaultDevBoxKey,
    [property: Id(5)] string ReleaseBranch = "",
    [property: Id(6)] string? ReleaseCommitSha = null,
    [property: Id(7)] int PassedScenarios = 0,
    [property: Id(8)] int OTelErrorSpans = 0,
    [property: Id(9)] bool IsApproved = false,
    [property: Id(10)] string? SpecPreview = null,
    [property: Id(11)] string? ArchitecturePreview = null,
    [property: Id(12)] EngineerStoryItem[] Stories = null!,
    [property: Id(13)] EngineerWorkItem[] WorkRuns = null!,
    [property: Id(14)] string? Repository = null,
    [property: Id(15)] CiRunnerPoolSnapshot? CiRunnerSnapshot = null)
{
    public EngineerState()
        : this(
            EngineerMode.Flow,
            "",
            "Ready — 3 workers idle",
            "",
            SweExperienceDefaults.DefaultDevBoxKey,
            "",
            null,
            0,
            0,
            false,
            null,
            null,
            [],
            [],
            null,
            null)
    {
    }

    public EngineerStoryItem[] EffectiveStories => Stories ?? [];

    public EngineerWorkItem[] EffectiveWorkRuns => WorkRuns ?? [];
}

[Signal("engineer.open")]
public sealed record EngineerOpen(
    [property: Id(0)] string? StoryId = null,
    [property: Id(1)] string? MilestoneSlug = null,
    [property: Id(2)] EngineerMode? Mode = null,
    [property: Id(3)] string? DevBoxId = null) : Signal;

[Signal("swe.engineer.set-mode")]
public sealed record SetEngineerMode([property: Id(0)] EngineerMode Mode) : Signal;

[Signal("swe.engineer.select-story")]
public sealed record SelectEngineerStory([property: Id(0)] string StoryId) : Signal;

[Signal("swe.engineer.approve-release")]
public sealed record ApproveEngineerRelease(
    [property: Id(0)] string? StoryId = null,
    [property: Id(1)] string? MilestoneSlug = null,
    [property: Id(2)] string? ReleaseBranch = null,
    [property: Id(3)] string? DevBoxId = null,
    [property: Id(4)] string? ReleaseCommitSha = null,
    [property: Id(5)] string TargetBranch = "main") : Signal;

[Signal("swe.engineer.ask")]
public sealed record AskEngineer(
    [property: Id(0)] string? Prompt = null,
    [property: Id(1)] string? Role = null) : Signal;

[Signal("swe.engineer.open-repo")]
public sealed record EngineerOpenRepo(
    [property: Id(0)] string? Repository = null,
    [property: Id(1)] string? Value = null) : Signal;

[Signal("swe.engineer.ci-pause")]
public sealed record EngineerPauseCiRunners(
    [property: Id(0)] string? Reason = null) : Signal;

[Signal("swe.engineer.ci-resume")]
public sealed record EngineerResumeCiRunners : Signal;

[Signal("swe.engineer.ci-unlock")]
public sealed record EngineerUnlockCiRunners : Signal;

[JsonSourceGenerationOptions(JsonSerializerDefaults.Web)]
[JsonSerializable(typeof(EngineerState))]
[JsonSerializable(typeof(EngineerOpen))]
[JsonSerializable(typeof(SetEngineerMode))]
[JsonSerializable(typeof(SelectEngineerStory))]
[JsonSerializable(typeof(ApproveEngineerRelease))]
[JsonSerializable(typeof(AskEngineer))]
[JsonSerializable(typeof(EngineerOpenRepo))]
[JsonSerializable(typeof(EngineerPauseCiRunners))]
[JsonSerializable(typeof(EngineerResumeCiRunners))]
[JsonSerializable(typeof(EngineerUnlockCiRunners))]
public sealed partial class EngineerJsonContext : JsonSerializerContext;

/// <summary>
/// Unified 3-pane Software Engineering workbench (<c>app.engineer</c>) projecting real Domain Twins
/// (<see cref="ILinearTeam"/>, <see cref="IWork"/>, <see cref="IWorkspaceFiles"/>) across Flow, Architecture,
/// Code, and QA &amp; Telemetry lenses, with <c>[PersonOnly]</c> owner release sign-off.
/// </summary>
[Neuron("app.engineer")]
[OwnerSurface]
[Screen("app.engineer", Title = "Engineer", Icon = "code-2", Category = "Engineering", Launch = AppLaunch.Maximized)]
public sealed class EngineerScreen : AggregateScreen<EngineerState>
{
    public const string AppName = "engineer";
    public const string ApproveReleaseButtonKey = "engineer-approve-release";
    public const string ModeTabsKey = "engineer-mode-tabs";

    private static readonly KanbanColumnItem[] FlowColumns =
    [
        new("todo", "Todo", "circle-dot"),
        new("in-progress", "In Progress", "play", SweExperienceDefaults.DefaultMaxParallelWorkers),
        new("blocked", "Blocked", "octagon-alert"),
        new("done", "Done", "circle-check"),
    ];

    private static readonly QueryTableColumn[] QaColumns =
    [
        new("owner", "Skill"),
        new("key", "Target"),
        new("phase", "Phase"),
        new("progress", "Progress"),
    ];

    private readonly ILogger _logger;
    private readonly IConfiguration? _configuration;

    static EngineerScreen()
    {
        RuntimeProtocol.Register(EngineerJsonContext.Default);
    }

    [ActivatorUtilitiesConstructor]
    public EngineerScreen(ILogger<EngineerScreen> logger, IConfiguration? configuration = null)
    {
        _logger = logger;
        _configuration = configuration;
    }

    public static AppBundle Bundle => AppBundle.FromScreen<EngineerScreen>(
        AppName,
        "1.0.0",
        description: "Unified 3-pane Software Engineering workbench projecting Linear, IWork, and WorkspaceFiles across Flow, Architecture, Code, and QA & Release.",
        operations:
        [
            new("open", "Open Engineer and refresh projected Linear stories, durable work runs, and workspace specs."),
            new("open-repo", "Bind or open a local git repository in the Engineer workbench."),
            new("set-mode", "Switch the active workbench lens across Flow, Architecture, Code, and QA."),
            new("select-story", "Select a story in the scope rail and load its workspace spec artifact."),
            new("approve-release", "Owner-only sign-off to publish ReleaseApproved for a verified release branch."),
            new("ask-engineer", "Send a 1:1 prompt to an engineering role skill."),
        ],
        toolbar:
        [
            new("open", Icon: "refresh-cw", Label: "Refresh"),
            new("approve-release", Icon: "shield-check", Label: "Approve & Release"),
        ]);

    protected override async Task OnActivate(CancellationToken cancellationToken)
    {
        await base.OnActivate(cancellationToken);
        await FollowChild<ITabStripControl, SelectionChanged>(ModeTabsKey);
        await FollowOptionalAsync<IWork, WorkChanged>(IWork.DefaultKey, _logger);
        await FollowOptionalAsync<ILinearTeam, LinearIssueCreated>(SweExperienceDefaults.DefaultLinearTeam, _logger);
        await FollowOptionalAsync<ILinearTeam, LinearIssueTransitioned>(SweExperienceDefaults.DefaultLinearTeam, _logger);
        await FollowOptionalAsync<ICiRunnerPool, CiRunnerPoolStateChanged>(ICiRunnerPool.DefaultKey, _logger);
        await FollowOptionalAsync<ICiRunnerPool, CiJobStarted>(ICiRunnerPool.DefaultKey, _logger);
        await FollowOptionalAsync<ICiRunnerPool, CiJobCompleted>(ICiRunnerPool.DefaultKey, _logger);

        await RefreshFromTwinsAsync(State, cancellationToken);
    }

    [On]
    public Task OnModeTabChanged(SelectionChanged changed)
    {
        ArgumentNullException.ThrowIfNull(changed);
        if (SignalChild != ModeTabsKey || !Enum.TryParse<EngineerMode>(changed.Id, ignoreCase: true, out var parsed))
        {
            return Task.CompletedTask;
        }

        return Show(State with { Mode = parsed, StatusBanner = $"Switched to {parsed} mode." });
    }

    [On]
    public Task Open(EngineerOpen command, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(command);
        var next = State with
        {
            Mode = command.Mode ?? State.Mode,
            SelectedStoryId = string.IsNullOrWhiteSpace(command.StoryId) ? State.SelectedStoryId : command.StoryId.Trim(),
            MilestoneSlug = string.IsNullOrWhiteSpace(command.MilestoneSlug) ? State.MilestoneSlug : command.MilestoneSlug.Trim(),
            DevBoxId = string.IsNullOrWhiteSpace(command.DevBoxId) ? State.DevBoxId : command.DevBoxId.Trim(),
        };
        return RefreshFromTwinsAsync(next, ct);
    }

    [On]
    public async Task OnOpenRepo(EngineerOpenRepo command, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(command);
        var requested = !string.IsNullOrWhiteSpace(command.Repository)
            ? command.Repository.Trim()
            : (!string.IsNullOrWhiteSpace(command.Value) ? command.Value.Trim() : ResolveDefaultWorkspacePath(_configuration));

        if (TryResolveTwin<ICodebaseSession>(ICodebaseSession.DefaultKey) is { } session)
        {
            try
            {
                var info = await session.Open(requested, cancellationToken: ct);
                var bound = string.IsNullOrWhiteSpace(info.Repository) ? requested : info.Repository;
                await RefreshFromTwinsAsync(State with { Repository = bound, StatusBanner = $"Opened repository {bound}." }, ct);
            }
            catch (InvalidOperationException error)
            {
                await Show(State with { StatusBanner = error.Message });
            }

            return;
        }

        var resolved = Directory.Exists(requested) ? Path.GetFullPath(requested) : requested;
        await Show(State with { Repository = resolved, StatusBanner = $"Bound workspace {resolved}." });
    }

    [On]
    public Task OnSetMode(SetEngineerMode command)
    {
        ArgumentNullException.ThrowIfNull(command);
        return Show(State with { Mode = command.Mode, StatusBanner = $"Switched to {command.Mode} mode." });
    }

    [On]
    public Task OnSelectStory(SelectEngineerStory command, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(command);
        var storyId = string.IsNullOrWhiteSpace(command.StoryId) ? State.SelectedStoryId : command.StoryId.Trim();
        return RefreshFromTwinsAsync(State with { SelectedStoryId = storyId, StatusBanner = $"Focused {storyId}." }, ct);
    }

    [On]
    public async Task OnAskEngineer(AskEngineer command)
    {
        ArgumentNullException.ThrowIfNull(command);
        if (string.IsNullOrWhiteSpace(command.Prompt))
        {
            return;
        }

        var role = string.IsNullOrWhiteSpace(command.Role) ? RoleForMode(State.Mode) : command.Role.Trim();
        await Publish(new SweRolePromptRequested(role, command.Prompt.Trim(), State.MilestoneSlug, State.SelectedStoryId));
        await Show(State with { StatusBanner = $"Sent prompt to @{role} for {State.SelectedStoryId}." });
    }

    [On]
    [PersonOnly("Merging a release branch to main requires owner sign-off.")]
    public async Task OnApproveRelease(ApproveEngineerRelease command, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(command);
        _ = ct;
        RequirePersonCaller();

        var milestoneSlug = !string.IsNullOrWhiteSpace(command.MilestoneSlug)
            ? command.MilestoneSlug.Trim()
            : (!string.IsNullOrWhiteSpace(State.MilestoneSlug) ? State.MilestoneSlug : (command.StoryId ?? State.SelectedStoryId));
        var releaseBranch = !string.IsNullOrWhiteSpace(command.ReleaseBranch)
            ? command.ReleaseBranch.Trim()
            : (!string.IsNullOrWhiteSpace(State.ReleaseBranch)
                ? State.ReleaseBranch
                : (string.IsNullOrWhiteSpace(milestoneSlug) ? string.Empty : $"release/{milestoneSlug}"));
        var devBoxId = string.IsNullOrWhiteSpace(command.DevBoxId) ? State.DevBoxId : command.DevBoxId.Trim();
        var releaseSha = string.IsNullOrWhiteSpace(command.ReleaseCommitSha) ? State.ReleaseCommitSha : command.ReleaseCommitSha.Trim();
        var targetBranch = string.IsNullOrWhiteSpace(command.TargetBranch) ? "main" : command.TargetBranch.Trim();

        var blocked = Decision.Check(
            "approve-release",
            Decision.Rule("release_branch_required", releaseBranch, static b => string.IsNullOrWhiteSpace(b), "No release branch is ready for approval."),
            Decision.Rule("otel_errors_present", State.OTelErrorSpans, static errs => errs > 0, "Cannot approve release while OTel error spans are non-zero."));
        if (blocked is not null)
        {
            await ApplyDecisionAsync(blocked);
            return;
        }

        await Publish(new ReleaseApproved(milestoneSlug, releaseBranch, devBoxId, releaseSha, targetBranch));
        await Show(State with
        {
            MilestoneSlug = milestoneSlug,
            ReleaseBranch = releaseBranch,
            DevBoxId = devBoxId,
            ReleaseCommitSha = releaseSha,
            IsApproved = true,
            StatusBanner = $"Approved & queued release {releaseBranch} -> {targetBranch}.",
        });
    }

    [On]
    public Task OnWorkChanged(WorkChanged? signal, CancellationToken ct = default)
        => signal is null ? Task.CompletedTask : RefreshFromTwinsAsync(State, ct);

    [On]
    public Task OnLinearIssueCreated(LinearIssueCreated? signal, CancellationToken ct = default)
        => signal is null ? Task.CompletedTask : RefreshFromTwinsAsync(State, ct);

    [On]
    public Task OnLinearIssueTransitioned(LinearIssueTransitioned? signal, CancellationToken ct = default)
        => signal is null ? Task.CompletedTask : RefreshFromTwinsAsync(State, ct);

    [On]
    public Task OnCiPoolStateChanged(CiRunnerPoolStateChanged? signal, CancellationToken ct = default)
        => signal is null ? Task.CompletedTask : RefreshFromTwinsAsync(State, ct);

    [On]
    public Task OnCiJobStarted(CiJobStarted? signal, CancellationToken ct = default)
        => signal is null ? Task.CompletedTask : RefreshFromTwinsAsync(State, ct);

    [On]
    public Task OnCiJobCompleted(CiJobCompleted? signal, CancellationToken ct = default)
        => signal is null ? Task.CompletedTask : RefreshFromTwinsAsync(State, ct);

    [On]
    public async Task OnPauseCiRunners(EngineerPauseCiRunners command, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(command);
        if (TryResolveTwin<ICiRunnerPool>(ICiRunnerPool.DefaultKey) is { } pool)
        {
            var snap = await pool.Pause(command.Reason, ct);
            await Show(State with { CiRunnerSnapshot = snap, StatusBanner = "Paused self-hosted CI runner pool." });
            return;
        }

        await Show(State with { StatusBanner = "Self-hosted CI runner pool is not connected." });
    }

    [On]
    public async Task OnResumeCiRunners(EngineerResumeCiRunners command, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(command);
        if (TryResolveTwin<ICiRunnerPool>(ICiRunnerPool.DefaultKey) is { } pool)
        {
            var snap = await pool.Resume(ct);
            await Show(State with { CiRunnerSnapshot = snap, StatusBanner = "Resumed self-hosted CI runner pool." });
            return;
        }

        await Show(State with { StatusBanner = "Self-hosted CI runner pool is not connected." });
    }

    [On]
    public async Task OnUnlockCiRunners(EngineerUnlockCiRunners command, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(command);
        if (TryResolveTwin<ICiRunnerPool>(ICiRunnerPool.DefaultKey) is { } pool)
        {
            var unlocked = await pool.TriggerGuiUnlock(ct);
            await RefreshFromTwinsAsync(
                State with
                {
                    StatusBanner = unlocked
                        ? "Unlocked CI runner token via pin-vault."
                        : "pin-vault GUI unlock did not complete.",
                },
                ct);
            return;
        }

        await Show(State with { StatusBanner = "Self-hosted CI runner pool is not connected." });
    }

    protected override Node Render(EngineerState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        var stories = state.EffectiveStories;
        var runs = state.EffectiveWorkRuns;
        var activeRuns = runs.Count(static r => string.Equals(r.Phase, "running", StringComparison.OrdinalIgnoreCase));
        var hasReleaseCandidate = !string.IsNullOrWhiteSpace(state.ReleaseBranch) && !state.IsApproved;

        var modeTabs = Child<ITabStripControl, TabStripProps>(
            ModeTabsKey,
            new TabStripProps(
                [
                    new(nameof(EngineerMode.Flow), "Flow"),
                    new(nameof(EngineerMode.Architecture), "Architecture"),
                    new(nameof(EngineerMode.Code), "Code"),
                    new(nameof(EngineerMode.Qa), "QA & Telemetry"),
                ],
                AutomationName: "Engineering lens",
                SelectedId: state.Mode.ToString()));

        var defaultRepo = ResolveDefaultWorkspacePath(_configuration);
        var toolbarActions = new List<Node>();
        if (hasReleaseCandidate)
        {
            toolbarActions.Add(
                PrimaryButton($"Release {state.ReleaseBranch}", "shield-check")
                    .Key(ApproveReleaseButtonKey)
                    .Small()
                    .Sends(new ApproveEngineerRelease(
                        StoryId: state.SelectedStoryId,
                        MilestoneSlug: state.MilestoneSlug,
                        ReleaseBranch: state.ReleaseBranch,
                        DevBoxId: state.DevBoxId,
                        ReleaseCommitSha: state.ReleaseCommitSha))
                    .ToNode());
        }
        toolbarActions.Add(
            new Button("ask-ino-engineer", "Ask @ino ↗", Intent: AppSignals.OpenApp("ino"))
            {
                Small = true,
                Icon = Icons.Sparkles,
                Style = OsMixStyles.LinkAction(),
            });

        var toolbar = HStack(Space.Sm)[
            modeTabs,
            StatusWord(
                activeRuns > 0 ? StatusKind.Working : (state.IsApproved ? StatusKind.Done : StatusKind.Idle),
                activeRuns > 0
                    ? string.Create(CultureInfo.InvariantCulture, $"{activeRuns} active run(s)")
                    : (state.IsApproved
                        ? $"Released {state.ReleaseBranch}"
                        : (string.IsNullOrWhiteSpace(state.SelectedStoryId) ? "No story" : state.SelectedStoryId))),
            string.IsNullOrWhiteSpace(state.Repository)
                ? SoftButton("Open Current Workspace", "folder-open")
                    .Key("engineer:open-workspace-toolbar")
                    .Small()
                    .Sends(new EngineerOpenRepo())
                    .ToNode()
                : StatusPill(StatusKind.Done, FormatRepoBadge(state.Repository!)),
            FlexSpacer(),
            OverflowSafeActionRow(toolbarActions, maxVisible: 2, automationName: "Engineer actions")
        ];

        var leftRail = VStack(Space.Xs, [
            SectionHeader("Stories"),
            .. stories.Select(story => (Node)NavItem(
                key: $"story:{story.Identifier}",
                label: story.Title,
                icon: StoryIcon(story.Status),
                action: $"story:{story.Identifier}",
                badge: story.Status,
                subtitle: story.Identifier,
                selected: string.Equals(story.Identifier, state.SelectedStoryId, StringComparison.OrdinalIgnoreCase),
                command: Sends(new SelectEngineerStory(story.Identifier))))
        ]);

        var kanbanCards = stories.Select(static s => new KanbanCardItem(
            s.Identifier,
            NormalizeFlowColumn(s.Status),
            s.Title,
            s.Milestone,
            s.Status,
            s.Assignee)).ToArray();

        var qaRows = runs.Select(static r => new QueryTableRow(
            r.WorkId,
            [
                r.Owner,
                r.Key,
                r.Phase,
                string.Create(CultureInfo.InvariantCulture, $"{r.Done}/{r.Total}"),
            ])).ToArray();

        var storyTitleSuffix = string.IsNullOrWhiteSpace(state.SelectedStoryId) ? string.Empty : $" · {state.SelectedStoryId}";
        Node archCanvas = Child<IMarkdrawCanvas, CanvasProps>(
            "arch-canvas",
            new CanvasProps(Title: $"Architecture{storyTitleSuffix}"));
        Node archStage = !string.IsNullOrWhiteSpace(state.SpecPreview)
            ? SplitPane(
                CodeFeatureBlock(string.IsNullOrWhiteSpace(state.SelectedStoryId) ? "spec.md" : $"{state.SelectedStoryId}.md", state.SpecPreview!, language: "markdown", showLineNumbers: false, allowCopy: true, maxHeight: 480),
                archCanvas,
                leadingExtent: 380,
                sidebarCollapsible: true,
                minLeadingExtent: 260,
                maxLeadingExtent: 560,
                extentStorageKey: "engineer:arch-split")
            : archCanvas;

        Node mainStage = state.Mode switch
        {
            EngineerMode.Flow => Child<IKanbanControl, KanbanProps>(
                "kanban-board",
                new KanbanProps("Flow", FlowColumns, kanbanCards, SelectedCardId: string.IsNullOrWhiteSpace(state.SelectedStoryId) ? null : state.SelectedStoryId)),
            EngineerMode.Architecture => VStack(Space.Sm)[
                AdaptiveToolbar(
                    "Architecture",
                    subtitle: string.IsNullOrWhiteSpace(state.SelectedStoryId) ? "Live Markdraw & Specification" : $"{state.SelectedStoryId} · Live Markdraw & Specification",
                    actions:
                    [
                        new Button("open-markdraw", "Open in Markdraw ↗", Intent: AppSignals.OpenApp("markdraw"))
                        {
                            Small = true,
                            Icon = "pen-tool",
                            Style = OsMixStyles.LinkAction(),
                        },
                    ],
                    maxVisibleActions: 1,
                    automationName: "Architecture actions"),
                archStage
            ],
            EngineerMode.Code => VStack(Space.Sm)[
                AdaptiveToolbar("Semantic Diff", subtitle: string.IsNullOrWhiteSpace(state.SelectedStoryId) ? "Workspace Changes" : $"{state.SelectedStoryId} · Workspace Changes", automationName: "Semantic Diff toolbar"),
                Child<IDiffControl, CodeDiffProps>("code-diff", new CodeDiffProps())
            ],
            _ => VStack(Space.Sm)[
                AdaptiveToolbar(
                    "QA & Release",
                    subtitle: !string.IsNullOrWhiteSpace(state.ReleaseBranch)
                        ? $"Candidate {state.ReleaseBranch} · {state.OTelErrorSpans} error span(s)"
                        : (string.IsNullOrWhiteSpace(state.SelectedStoryId) ? "Verification & Work Runs" : $"{state.SelectedStoryId} · Verification & Work Runs"),
                    actions: !hasReleaseCandidate
                        ?
                        [
                            GhostButton("Approve & Release", "shield-check")
                                .Key(ApproveReleaseButtonKey)
                                .Small()
                                .Disabled(string.IsNullOrWhiteSpace(state.ReleaseBranch))
                                .Sends(new ApproveEngineerRelease(
                                    StoryId: state.SelectedStoryId,
                                    MilestoneSlug: state.MilestoneSlug,
                                    ReleaseBranch: state.ReleaseBranch,
                                    DevBoxId: state.DevBoxId,
                                    ReleaseCommitSha: state.ReleaseCommitSha))
                                .ToNode(),
                        ]
                        : null,
                    maxVisibleActions: 2,
                    automationName: "QA & Release actions"),
                Grid(3, Space.Sm)[
                    MetricTile("eng-qa-runs", "engineer", "Work Runs", $"{runs.Length}", delta: $"{activeRuns} active", deltaTone: activeRuns > 0 ? "accent" : "neutral"),
                    MetricTile("eng-qa-otel", "engineer", "OTel Errors", $"{state.OTelErrorSpans}", delta: state.OTelErrorSpans == 0 ? "Telemetry clean" : "Check traces", deltaTone: state.OTelErrorSpans == 0 ? "done" : "error"),
                    MetricTile("eng-qa-gate", "engineer", "Release Gate", state.IsApproved ? "Approved" : (string.IsNullOrWhiteSpace(state.ReleaseBranch) ? "Pending" : "Ready"), delta: state.ReleaseBranch is { Length: > 0 } ? state.ReleaseBranch : "No release branch", deltaTone: state.IsApproved ? "done" : "accent")
                ],
                BuildCiRunnerPoolCard(state.CiRunnerSnapshot),
                LastRejection is { } rejection
                    ? ErrorBoundaryCard(
                        "Release action refused",
                        string.Join(" ", rejection.Messages),
                        detail: $"Operation: {rejection.Operation} · Rule(s): {string.Join(", ", rejection.Rules)}",
                        automationName: "Release error")
                    : null,
                Child<IQueryTableControl, QueryTableProps>(
                    "qa-results",
                    new QueryTableProps("Verification & Work Runs", QaColumns, Rows: qaRows))
            ],
        };

        var body = string.IsNullOrWhiteSpace(state.Repository)
            ? VStack(
                Space.Sm,
                Card(
                    "Open Workspace or Repository",
                    "No repository is currently bound. Open the current IntoChat workspace in one click or enter a local repository path.")[
                    HStack(
                        Space.Sm,
                        PrimaryButton("Open Current Workspace", "folder-open")
                            .Key("engineer:open-current-workspace")
                            .Small()
                            .Sends(new EngineerOpenRepo())
                            .ToNode(),
                        TextField("Repository path", defaultRepo)
                            .Key("engineer:repo-input")
                            .NoLabel()
                            .Value(defaultRepo)
                            .Sends(new EngineerOpenRepo())
                            .ToNode())
                ].ToNode(),
                mainStage)
            : mainStage;

        return AppShell(
            "engineer-shell",
            sidebar: leftRail,
            body: body,
            toolbar: toolbar,
            inspector: null,
            automationName: "Engineer");
    }

    private async Task RefreshFromTwinsAsync(EngineerState seed, CancellationToken ct)
    {
        var next = seed;
        if (ResolveBrainId() is null)
        {
            await Show(next);
            return;
        }

        if (TryResolveTwin<ILinearTeam>(SweExperienceDefaults.DefaultLinearTeam) is { } team)
        {
            try
            {
                var teamState = await team.State(ct);
                if (teamState.Issues is { Length: > 0 })
                {
                    var stories = teamState.Issues
                        .Select(static i => new EngineerStoryItem(i.Identifier, i.Title, i.Status, i.Milestone, i.Assignee))
                        .ToArray();
                    var selected = stories.Any(s => string.Equals(s.Identifier, next.SelectedStoryId, StringComparison.OrdinalIgnoreCase))
                        ? next.SelectedStoryId
                        : stories[0].Identifier;
                    var milestone = !string.IsNullOrWhiteSpace(next.MilestoneSlug)
                        ? next.MilestoneSlug
                        : (stories.FirstOrDefault(s => !string.IsNullOrWhiteSpace(s.Milestone))?.Milestone ?? string.Empty);
                    next = next with { Stories = stories, SelectedStoryId = selected, MilestoneSlug = milestone };
                }
            }
            catch (InvalidOperationException error)
            {
                _logger.LogDebug(error, "Linear team twin '{Team}' not populated in standalone host.", SweExperienceDefaults.DefaultLinearTeam);
            }
        }

        if (TryResolveTwin<IWork>(IWork.DefaultKey) is { } work)
        {
            try
            {
                var snapshots = await work.List(ct);
                var sweRuns = snapshots
                    .Where(static w => w.Owner.StartsWith("swe:", StringComparison.OrdinalIgnoreCase))
                    .Select(static w => new EngineerWorkItem(w.WorkId, w.Owner, w.Key, w.Title, w.Phase, w.Done, w.Total, w.Error))
                    .ToArray();
                var qaRun = sweRuns.LastOrDefault(static r => string.Equals(r.Owner, "swe:qa", StringComparison.OrdinalIgnoreCase));
                var releaseBranch = qaRun is not null && string.Equals(qaRun.Phase, "completed", StringComparison.OrdinalIgnoreCase)
                    ? $"release/{qaRun.Key}"
                    : next.ReleaseBranch;
                var qaErrors = qaRun is not null && string.Equals(qaRun.Phase, "failed", StringComparison.OrdinalIgnoreCase) ? 1 : 0;
                next = next with
                {
                    WorkRuns = sweRuns,
                    MilestoneSlug = string.IsNullOrWhiteSpace(next.MilestoneSlug) && qaRun is not null ? qaRun.Key : next.MilestoneSlug,
                    ReleaseBranch = releaseBranch,
                    OTelErrorSpans = qaRun is not null ? qaErrors : next.OTelErrorSpans,
                };
            }
            catch (InvalidOperationException error)
            {
                _logger.LogDebug(error, "IWork twin unavailable in standalone host.");
            }
        }

        if (TryResolveTwin<IWorkspaceFiles>(WorkspaceFilesDefaults.Key) is { } files)
        {
            try
            {
                if (!string.IsNullOrWhiteSpace(next.SelectedStoryId)
                    && await files.Read($"/work/specs/{next.SelectedStoryId}.md") is { Length: > 0 } specBytes)
                {
                    next = next with { SpecPreview = Encoding.UTF8.GetString(specBytes) };
                }

                if (!string.IsNullOrWhiteSpace(next.MilestoneSlug)
                    && await files.Read($"/work/arch/{next.MilestoneSlug}.markdraw") is { Length: > 0 } archBytes)
                {
                    next = next with { ArchitecturePreview = Encoding.UTF8.GetString(archBytes) };
                }
            }
            catch (InvalidOperationException error)
            {
                _logger.LogDebug(error, "WorkspaceFiles twin unavailable in standalone host.");
            }
        }

        if (string.IsNullOrWhiteSpace(next.Repository) && TryResolveTwin<ICodebaseSession>(ICodebaseSession.DefaultKey) is { } codebase)
        {
            try
            {
                var info = await codebase.State(ct);
                if (!string.IsNullOrWhiteSpace(info.Repository))
                {
                    next = next with { Repository = info.Repository };
                }
            }
            catch (Exception error) when (error is InvalidOperationException or BindingException)
            {
                _logger.LogDebug(error, "Codebase session twin unavailable in standalone host.");
            }
        }

        if (TryResolveTwin<ICiRunnerPool>(ICiRunnerPool.DefaultKey) is { } ciPool)
        {
            try
            {
                var ciSnap = await ciPool.Status(ct);
                next = next with { CiRunnerSnapshot = ciSnap };
            }
            catch (Exception error) when (error is InvalidOperationException or BindingException)
            {
                _logger.LogDebug(error, "ICiRunnerPool twin unavailable in standalone host.");
            }
        }

        await Show(next);
    }

    private static Node BuildCiRunnerPoolCard(CiRunnerPoolSnapshot? ci)
    {
        var tiers = ci?.Tiers is { Length: > 0 }
            ? ci.Tiers
            :
            [
                new(CiRunnerSlotTier.Little, 2, 0, 0, 4096),
                new(CiRunnerSlotTier.Big, 1, 0, 0, 12288),
                new(CiRunnerSlotTier.Mega, 1, 0, 0, 24576),
            ];
        var pods = ci?.Pods ?? [];
        var activePods = pods.Count(static p => p.State is CiRunnerPodState.RunningJob or CiRunnerPodState.Booting);
        var tierSummary = string.Join(
            " · ",
            tiers.Select(static t => string.Create(
                CultureInfo.InvariantCulture,
                $"{t.Tier.ToString().ToLowerInvariant()} {t.ActivePods}/{t.ConfiguredSlots}")));
        var reachable = ci?.DaemonReachable ?? false;
        var paused = ci?.Paused ?? false;
        var unlocked = ci?.TokenUnlockedInRam ?? false;

        var statusPill = StatusPill(
            reachable ? (paused ? StatusKind.NeedsYou : (activePods > 0 ? StatusKind.Working : StatusKind.Done)) : StatusKind.Idle,
            reachable ? (paused ? "Paused" : $"{activePods} pod(s) active") : "On-demand (Idle)");
        var vaultPill = StatusPill(
            unlocked ? StatusKind.Done : StatusKind.Idle,
            unlocked ? "pin-vault unlocked" : "pin-vault locked");

        var toggleBtn = paused
            ? PrimaryButton("Resume Pool", "play")
                .Key("engineer:ci:resume")
                .Small()
                .Sends(new EngineerResumeCiRunners())
                .ToNode()
            : SoftButton("Pause Pool", "pause")
                .Key("engineer:ci:pause")
                .Small()
                .Sends(new EngineerPauseCiRunners("operator_pause"))
                .ToNode();

        var unlockBtn = SoftButton("Unlock via pin-vault", Icons.KeyRound)
            .Key("engineer:ci:unlock")
            .Small()
            .Sends(new EngineerUnlockCiRunners())
            .ToNode();

        var subtitle = reachable
            ? $"Shared Moby/{ci!.IsolationBackend} · Tiers: {tierSummary}"
            : $"Zero-container idle · Tiers: {tierSummary}";

        return Card("Self-Hosted CI Runner Pool", subtitle)[
            HStack(
                Space.Sm,
                statusPill,
                vaultPill,
                FlexSpacer(),
                OverflowSafeActionRow([toggleBtn, unlockBtn], maxVisible: 2, automationName: "CI Runner Pool actions"))
        ].ToNode();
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

    private static string FormatRepoBadge(string repository)
    {
        var trimmed = repository.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        var leaf = Path.GetFileName(trimmed);
        return string.IsNullOrWhiteSpace(leaf) ? repository : leaf;
    }

    private T? TryResolveTwin<T>(string key) where T : class
    {
        try
        {
            var type = DefaultNeuronTypeAttribute.Of(typeof(T));
            return type is not null && Context.ClassOf(type) is not null ? Get<T>(key) : null;
        }
        catch (InvalidOperationException error)
        {
            _logger.LogDebug(error, "Optional twin {Contract} ({Key}) unavailable.", typeof(T).Name, key);
            return null;
        }
    }

    private void RequirePersonCaller()
    {
        Caller? caller = null;
        try
        {
            caller = Context.Caller;
        }
        catch (InvalidOperationException error)
        {
            _logger.LogDebug(error, "Skipping caller check in detached ScreenBaseline preview.");
        }

        if (caller is { Actor: not Actor.Person })
        {
            throw new UnauthorizedAccessException("Merging a release branch to main requires a signed-in person.");
        }
    }

    private static string NormalizeFlowColumn(string? status)
        => (status ?? string.Empty).Trim().ToLowerInvariant() switch
        {
            "in progress" or "in-progress" or "deliver" or "review" => "in-progress",
            "blocked" or "canceled" or "cancelled" => "blocked",
            "done" or "completed" or "released" => "done",
            _ => "todo",
        };

    private static string RoleForMode(EngineerMode mode) => mode switch
    {
        EngineerMode.Architecture => "architect",
        EngineerMode.Code => "developer",
        EngineerMode.Qa => "qa",
        _ => "scrum-master",
    };

    private static string StoryIcon(string? status)
        => NormalizeFlowColumn(status) switch
        {
            "in-progress" => "play",
            "blocked" => "octagon-alert",
            "done" => "circle-check",
            _ => "circle-dot",
        };
}
