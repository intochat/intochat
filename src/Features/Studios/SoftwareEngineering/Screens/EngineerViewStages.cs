using System.Globalization;
using DigitalBrain.Rules;
using DigitalBrain.UI;
using DigitalBrain.UI.Controls;
using IntoChat.CiRunners;
using IntoChat.Features.Studios.Shared;
using IntoChat.OS.UI;
using IntoChat.SoftwareEngineering.Contracts;
using static IntoChat.OS.UI.Kit;

namespace IntoChat.SoftwareEngineering;

internal static class EngineerViewStages
{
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

    public static Node BuildMainStage(
        EngineerState state,
        EngineerStoryItem[] stories,
        EngineerWorkItem[] runs,
        int activeRuns,
        bool hasReleaseCandidate,
        Rejected? lastRejection,
        Func<string, KanbanProps, Node> kanban,
        Func<string, CanvasProps, Node> canvas,
        Func<string, CodeDiffProps, Node> diff,
        Func<string, QueryTableProps, Node> queryTable)
        => state.Mode switch
        {
            EngineerMode.Flow => BuildFlowStage(state, stories, kanban),
            EngineerMode.Architecture => BuildArchitectureStage(state, canvas),
            EngineerMode.Code => BuildCodeStage(state, diff),
            _ => BuildQaStage(state, runs, activeRuns, hasReleaseCandidate, lastRejection, queryTable),
        };

    private static Node BuildFlowStage(EngineerState state, EngineerStoryItem[] stories, Func<string, KanbanProps, Node> kanban)
    {
        var cards = stories.Select(static s => new KanbanCardItem(s.Identifier, EngineerView.NormalizeFlowColumn(s.Status), s.Title, s.Milestone, s.Status, s.Assignee)).ToArray();
        return kanban("kanban-board", new KanbanProps("Flow", FlowColumns, cards, SelectedCardId: string.IsNullOrWhiteSpace(state.SelectedStoryId) ? null : state.SelectedStoryId));
    }

    private static Node BuildArchitectureStage(EngineerState state, Func<string, CanvasProps, Node> canvas)
    {
        var storyTitleSuffix = string.IsNullOrWhiteSpace(state.SelectedStoryId) ? string.Empty : $" · {state.SelectedStoryId}";
        var archCanvas = canvas("arch-canvas", new CanvasProps(Title: $"Architecture{storyTitleSuffix}"));
        Node archStage = !string.IsNullOrWhiteSpace(state.SpecPreview)
            ? SplitPane(
                CodeFeatureBlock(string.IsNullOrWhiteSpace(state.SelectedStoryId) ? "spec.md" : $"{state.SelectedStoryId}.md", state.SpecPreview!, language: "markdown", showLineNumbers: false, allowCopy: true, maxHeight: 480),
                archCanvas, leadingExtent: 380, sidebarCollapsible: true, minLeadingExtent: 260, maxLeadingExtent: 560, extentStorageKey: "engineer:arch-split")
            : archCanvas;

        return VStack(Space.Sm)[
            AdaptiveToolbar("Architecture",
                subtitle: string.IsNullOrWhiteSpace(state.SelectedStoryId) ? "Live Markdraw & Specification" : $"{state.SelectedStoryId} · Live Markdraw & Specification",
                actions: [new Button("open-markdraw", "Open in Markdraw ↗", Intent: StudioWindowIntent.OpenApp("markdraw")) { Small = true, Icon = "pen-tool", Style = OsMixStyles.LinkAction() }],
                maxVisibleActions: 1, automationName: "Architecture actions"),
            archStage
        ];
    }

    private static Node BuildCodeStage(EngineerState state, Func<string, CodeDiffProps, Node> diff)
        => VStack(Space.Sm)[
            AdaptiveToolbar("Semantic Diff", subtitle: string.IsNullOrWhiteSpace(state.SelectedStoryId) ? "Workspace Changes" : $"{state.SelectedStoryId} · Workspace Changes", automationName: "Semantic Diff toolbar"),
            diff("code-diff", new CodeDiffProps())
        ];

    private static Node BuildQaStage(
        EngineerState state,
        EngineerWorkItem[] runs,
        int activeRuns,
        bool hasReleaseCandidate,
        Rejected? lastRejection,
        Func<string, QueryTableProps, Node> queryTable)
    {
        var qaRows = runs.Select(static r => new QueryTableRow(r.WorkId, [r.Owner, r.Key, r.Phase, string.Create(CultureInfo.InvariantCulture, $"{r.Done}/{r.Total}")])).ToArray();
        var subtitle = !string.IsNullOrWhiteSpace(state.ReleaseBranch)
            ? $"Candidate {state.ReleaseBranch} · {state.OTelErrorSpans} error span(s)"
            : (string.IsNullOrWhiteSpace(state.SelectedStoryId) ? "Verification & Work Runs" : $"{state.SelectedStoryId} · Verification & Work Runs");
        Node[]? qaActions = !hasReleaseCandidate
            ? [GhostButton("Approve & Release", "shield-check").Key(EngineerScreen.ApproveReleaseButtonKey).Small().Disabled(string.IsNullOrWhiteSpace(state.ReleaseBranch))
                .Sends(new ApproveEngineerRelease(state.SelectedStoryId, state.MilestoneSlug, state.ReleaseBranch, state.DevBoxId, state.ReleaseCommitSha)).ToNode()]
            : null;

        return VStack(Space.Sm)[
            AdaptiveToolbar("QA & Release", subtitle: subtitle, actions: qaActions, maxVisibleActions: 2, automationName: "QA & Release actions"),
            BuildQaMetrics(state, runs.Length, activeRuns),
            BuildCiRunnerPoolCard(state.CiRunnerSnapshot),
            lastRejection is { } r ? ErrorBoundaryCard("Release action refused", string.Join(" ", r.Messages), detail: $"Operation: {r.Operation} · Rule(s): {string.Join(", ", r.Rules)}", automationName: "Release error") : null,
            queryTable("qa-results", new QueryTableProps("Verification & Work Runs", QaColumns, Rows: qaRows))
        ];
    }

    private static Node BuildQaMetrics(EngineerState state, int runCount, int activeRuns)
        => Grid(3, Space.Sm)[
            MetricTile("eng-qa-runs", "engineer", "Work Runs", $"{runCount}", delta: $"{activeRuns} active", deltaTone: activeRuns > 0 ? "accent" : "neutral"),
            MetricTile("eng-qa-otel", "engineer", "OTel Errors", $"{state.OTelErrorSpans}", delta: state.OTelErrorSpans == 0 ? "Telemetry clean" : "Check traces", deltaTone: state.OTelErrorSpans == 0 ? "done" : "error"),
            MetricTile("eng-qa-gate", "engineer", "Release Gate", state.IsApproved ? "Approved" : (string.IsNullOrWhiteSpace(state.ReleaseBranch) ? "Pending" : "Ready"), delta: state.ReleaseBranch is { Length: > 0 } ? state.ReleaseBranch : "No release branch", deltaTone: state.IsApproved ? "done" : "accent")
        ];

    private static Node BuildCiRunnerPoolCard(CiRunnerPoolSnapshot? ci)
    {
        var tiers = ci?.Tiers is { Length: > 0 } ? ci.Tiers : [new(CiRunnerSlotTier.Little, 2, 0, 0, 4096), new(CiRunnerSlotTier.Big, 1, 0, 0, 12288), new(CiRunnerSlotTier.Mega, 1, 0, 0, 24576)];
        var pods = ci?.Pods ?? [];
        var activePods = pods.Count(static p => p.State is CiRunnerPodState.RunningJob or CiRunnerPodState.Booting);
        var tierSummary = string.Join(" · ", tiers.Select(static t => string.Create(CultureInfo.InvariantCulture, $"{t.Tier.ToString().ToLowerInvariant()} {t.ActivePods}/{t.ConfiguredSlots}")));
        var (reachable, paused, unlocked) = (ci?.DaemonReachable ?? false, ci?.Paused ?? false, ci?.TokenUnlockedInRam ?? false);

        var statusPill = StatusPill(reachable ? (paused ? StatusKind.NeedsYou : (activePods > 0 ? StatusKind.Working : StatusKind.Done)) : StatusKind.Idle, reachable ? (paused ? "Paused" : $"{activePods} pod(s) active") : "On-demand (Idle)");
        var vaultPill = StatusPill(unlocked ? StatusKind.Done : StatusKind.Idle, unlocked ? "pin-vault unlocked" : "pin-vault locked");
        var toggleBtn = paused
            ? PrimaryButton("Resume Pool", "play").Key("engineer:ci:resume").Small().Sends(new EngineerResumeCiRunners()).ToNode()
            : SoftButton("Pause Pool", "pause").Key("engineer:ci:pause").Small().Sends(new EngineerPauseCiRunners("operator_pause")).ToNode();
        var unlockBtn = SoftButton("Unlock via pin-vault", Icons.KeyRound).Key("engineer:ci:unlock").Small().Sends(new EngineerUnlockCiRunners()).ToNode();
        var subtitle = reachable ? $"Shared Moby/{ci!.IsolationBackend} · Tiers: {tierSummary}" : $"Zero-container idle · Tiers: {tierSummary}";

        return Card("Self-Hosted CI Runner Pool", subtitle)[
            HStack(Space.Sm, statusPill, vaultPill, FlexSpacer(), OverflowSafeActionRow([toggleBtn, unlockBtn], maxVisible: 2, automationName: "CI Runner Pool actions"))
        ].ToNode();
    }
}
