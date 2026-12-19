using System.Globalization;
using DigitalBrain.Rules;
using DigitalBrain.UI;
using DigitalBrain.UI.Controls;
using IntoChat.Features.Studios.Shared;
using IntoChat.OS.Modules.UI.Controls;
using IntoChat.OS.UI;
using static IntoChat.OS.UI.Kit;

namespace IntoChat.SoftwareEngineering;

internal static class EngineerView
{
    public static Node Render(
        EngineerState state,
        string defaultRepo,
        Rejected? lastRejection,
        Func<string, TabStripProps, Node> tabStrip,
        Func<string, KanbanProps, Node> kanban,
        Func<string, CanvasProps, Node> canvas,
        Func<string, CodeDiffProps, Node> diff,
        Func<string, QueryTableProps, Node> queryTable)
    {
        ArgumentNullException.ThrowIfNull(state);
        var stories = state.EffectiveStories;
        var runs = state.EffectiveWorkRuns;
        var activeRuns = runs.Count(static r => string.Equals(r.Phase, "running", StringComparison.OrdinalIgnoreCase));
        var hasReleaseCandidate = !string.IsNullOrWhiteSpace(state.ReleaseBranch) && !state.IsApproved;

        var toolbar = BuildToolbar(state, activeRuns, hasReleaseCandidate, tabStrip);
        var leftRail = BuildLeftRail(state, stories);
        var mainStage = EngineerViewStages.BuildMainStage(state, stories, runs, activeRuns, hasReleaseCandidate, lastRejection, kanban, canvas, diff, queryTable);
        var body = string.IsNullOrWhiteSpace(state.Repository) ? BuildRepoPromptBody(defaultRepo, mainStage) : mainStage;

        return AppShell("engineer-shell", sidebar: leftRail, body: body, toolbar: toolbar, inspector: null, automationName: "Engineer");
    }

    private static Node BuildToolbar(EngineerState state, int activeRuns, bool hasReleaseCandidate, Func<string, TabStripProps, Node> tabStrip)
    {
        var modeTabs = tabStrip(EngineerScreen.ModeTabsKey, new TabStripProps(
            [new(nameof(EngineerMode.Flow), "Flow"), new(nameof(EngineerMode.Architecture), "Architecture"), new(nameof(EngineerMode.Code), "Code"), new(nameof(EngineerMode.Qa), "QA & Telemetry")],
            AutomationName: "Engineering lens", SelectedId: state.Mode.ToString()));

        var toolbarActions = new List<Node>();
        if (hasReleaseCandidate)
        {
            toolbarActions.Add(PrimaryButton($"Release {state.ReleaseBranch}", "shield-check").Key(EngineerScreen.ApproveReleaseButtonKey).Small()
                .Sends(new ApproveEngineerRelease(state.SelectedStoryId, state.MilestoneSlug, state.ReleaseBranch, state.DevBoxId, state.ReleaseCommitSha)).ToNode());
        }
        toolbarActions.Add(new Button("ask-ino-engineer", "Ask @ino ↗", Intent: StudioWindowIntent.OpenApp("ino")) { Small = true, Icon = Icons.Sparkles, Style = OsMixStyles.LinkAction() });

        var statusLabel = activeRuns > 0
            ? string.Create(CultureInfo.InvariantCulture, $"{activeRuns} active run(s)")
            : (state.IsApproved ? $"Released {state.ReleaseBranch}" : (string.IsNullOrWhiteSpace(state.SelectedStoryId) ? "No story" : state.SelectedStoryId));

        return HStack(Space.Sm)[
            modeTabs,
            StatusWord(activeRuns > 0 ? StatusKind.Working : (state.IsApproved ? StatusKind.Done : StatusKind.Idle), statusLabel),
            string.IsNullOrWhiteSpace(state.Repository)
                ? SoftButton("Open Current Workspace", "folder-open").Key("engineer:open-workspace-toolbar").Small().Sends(new EngineerOpenRepo()).ToNode()
                : StatusPill(StatusKind.Done, FormatRepoBadge(state.Repository!)),
            FlexSpacer(),
            OverflowSafeActionRow(toolbarActions, maxVisible: 2, automationName: "Engineer actions")
        ];
    }

    private static Node BuildLeftRail(EngineerState state, EngineerStoryItem[] stories) => VStack(Space.Xs, [
        SectionHeader("Stories"),
        .. stories.Select(story => (Node)NavItem(
            key: $"story:{story.Identifier}", label: story.Title, icon: StoryIcon(story.Status), action: $"story:{story.Identifier}",
            badge: story.Status, subtitle: story.Identifier,
            selected: string.Equals(story.Identifier, state.SelectedStoryId, StringComparison.OrdinalIgnoreCase),
            command: Sends(new SelectEngineerStory(story.Identifier))))
    ]);

    private static Node BuildRepoPromptBody(string defaultRepo, Node mainStage) => VStack(
        Space.Sm,
        Card("Open Workspace or Repository", "No repository is currently bound. Open the current IntoChat workspace in one click or enter a local repository path.")[
            HStack(
                Space.Sm,
                PrimaryButton("Open Current Workspace", "folder-open").Key("engineer:open-current-workspace").Small().Sends(new EngineerOpenRepo()).ToNode(),
                TextField("Repository path", defaultRepo).Key("engineer:repo-input").NoLabel().Value(defaultRepo).Sends(new EngineerOpenRepo()).ToNode())
        ].ToNode(),
        mainStage);

    public static string RoleForMode(EngineerMode mode) => mode switch
    {
        EngineerMode.Architecture => "architect",
        EngineerMode.Code => "developer",
        EngineerMode.Qa => "qa",
        _ => "scrum-master",
    };

    private static string FormatRepoBadge(string repository)
    {
        var trimmed = repository.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        var leaf = Path.GetFileName(trimmed);
        return string.IsNullOrWhiteSpace(leaf) ? repository : leaf;
    }

    private static string StoryIcon(string? status) => NormalizeFlowColumn(status) switch
    {
        "in-progress" => "play",
        "blocked" => "octagon-alert",
        "done" => "circle-check",
        _ => "circle-dot",
    };

    public static string NormalizeFlowColumn(string? status) => (status ?? string.Empty).Trim().ToLowerInvariant() switch
    {
        "in progress" or "in-progress" or "deliver" or "review" => "in-progress",
        "blocked" or "canceled" or "cancelled" => "blocked",
        "done" or "completed" or "released" => "done",
        _ => "todo",
    };
}
