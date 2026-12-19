using System.Globalization;
using System.Text.RegularExpressions;
using DigitalBrain.Confirmation;
using DigitalBrain.Rules;
using DigitalBrain.UI;
using IntoChat.OS.Host.Visuals;
using IntoChat.OS.Modules.Apps.Approvals;
using IntoChat.OS.UI;
using static IntoChat.OS.UI.Kit;
using TaskStatus = IntoChat.OS.Modules.Apps.Tasks.TaskStatus;

namespace IntoChat.OS.Apps.Tasks;

internal static partial class TasksApprovalViews
{
    internal static Node RenderApprovalsAndDetailsTab(
        TasksWorkspaceState state,
        TaskBoard board,
        Rejected? lastRejection,
        Approval[] approvals,
        ConfirmationRequested[] confirmations)
    {
        List<Node?> sections = [];
        if (lastRejection is not null)
        {
            sections.Add(ErrorBoundaryCard(
                "That change was not allowed",
                string.Join(" ", lastRejection.Messages),
                detail: $"Operation: {lastRejection.Operation} · Rule(s): {string.Join(", ", lastRejection.Rules)}",
                automationName: "Approval rule rejection"));
        }

        sections.Add(RenderApprovalMetrics(board.Items, approvals.Length + confirmations.Length));
        sections.Add(Banner(
            "Only you can confirm these",
            "Pull request approvals and new capabilities wait here until you, signed in, say yes.",
            tone: "neutral"));

        if (confirmations.Length > 0 || approvals.Length > 0)
        {
            var gateCards = BuildApprovalGateCards("tab", approvals, confirmations, focusedConfirmationId: null, includeBadges: false);
            sections.Add(Surface(SurfaceKind.Elevated, "Pending Confirmations", string.Create(CultureInfo.InvariantCulture, $"{gateCards.Count} item(s)"))
                .Style(OsMixStyles.Surface(SurfaceKind.Elevated))[
                VStack(Space.Sm, [.. gateCards])
            ]);
        }

        sections.Add(RenderSelectedTaskSurface(state, board));
        return VStack(Space.Md, [.. sections]);
    }

    private static Node RenderApprovalMetrics(TaskWorkItem[] items, int waitingCount) => Grid(3, Space.Sm)[
        MetricTile("tasks-tab-total", "tasks", "Total Tasks", $"{items.Length}", delta: $"{items.Count(static t => t.Stage == "in-progress")} in progress", deltaTone: "accent"),
        MetricTile("tasks-tab-gates", "tasks", "Waiting Approvals", $"{waitingCount}", delta: "Person-only sign-off", deltaTone: waitingCount > 0 ? "working" : "done"),
        MetricTile("tasks-tab-done", "tasks", "Completed", $"{items.Count(static t => t.Stage == "done")}", delta: "Ready to archive", deltaTone: "done")
    ];

    private static Node RenderSelectedTaskSurface(TasksWorkspaceState state, TaskBoard board)
    {
        if (board.Find(state.SelectedTaskId) is not { } selected)
        {
            return VStack(Space.Sm)[
                Lottie(MotionAssets.EmptyBrain, width: 48, height: 48, fallbackIcon: Icons.LayoutGrid, automationName: "No task selected"),
                Empty("No task selected.", "Select any card on the Kanban board or row in the list to inspect its details.")
            ];
        }

        List<Node?> detailNodes =
        [
            HStack(Space.Sm)[
                StatusPill(CardStatusKind(selected), TaskBoard.StatusTitle(selected)),
                StatusPill(StatusKind.Idle, $"Owner: {selected.Owner}"),
                StatusPill(StatusKind.Idle, $"Kind: {selected.Tag}")
            ],
            !string.IsNullOrWhiteSpace(selected.Description)
                ? Text(selected.Description)
                : MutedText("No additional task description recorded."),
        ];

        if (state.Source is { Length: > 0 } src)
        {
            detailNodes.Add(CodeFeatureBlock("Deployed / Staged Unit Source", src, language: "csharp", maxHeight: 260));
        }

        return Surface(SurfaceKind.Elevated, $"Task Details · {selected.Title}", $"ID: {selected.Id}")
            .Style(OsMixStyles.Surface(SurfaceKind.Elevated))[
            VStack(Space.Sm, [.. detailNodes])
        ];
    }

    internal static List<Node?> BuildApprovalGateCards(
        string prefix,
        Approval[] approvals,
        ConfirmationRequested[] confirmations,
        string? focusedConfirmationId,
        bool includeBadges)
    {
        List<Node?> cards = [];
        var coveredPlans = new HashSet<string>(StringComparer.Ordinal);
        foreach (var conf in confirmations)
        {
            coveredPlans.Add(conf.PlanId);
            var sha = ExtractBoundSha(conf.PlanId, conf.Plan.TargetLabel, conf.Plan.Body);
            if (includeBadges)
            {
                var shaBadge = sha is not null ? $"SHA {sha[..Math.Min(8, sha.Length)]}" : "Person Gate";
                var isFocused = string.Equals(focusedConfirmationId, conf.PlanId, StringComparison.Ordinal);
                cards.Add(HStack(Space.Xs)[
                    StatusPill(isFocused ? StatusKind.Working : StatusKind.NeedsYou, shaBadge),
                    MutedText(conf.Plan.RequiresPerson ? "Only you can confirm this" : conf.Plan.Title)
                ]);
            }

            cards.Add(MakeApprovalCard($"{prefix}:confirm:{conf.PlanId}", conf.PlanId, conf.Plan.TargetLabel, conf.Plan.Title, conf.Plan.Body, sha));
        }

        foreach (var apprv in approvals.Where(a => !coveredPlans.Contains(a.PlanId)))
        {
            cards.Add(MakeApprovalCard($"{prefix}:approval:{apprv.PlanId}", apprv.PlanId, apprv.Subject, apprv.Title, apprv.Detail, ExtractBoundSha(apprv.PlanId, apprv.Subject, apprv.Detail)));
        }

        return cards;
    }

    private static ApprovalCardNode MakeApprovalCard(string key, string planId, string? targetLabel, string title, string body, string? sha)
    {
        var visual = VisualCatalog.ForApproval(targetLabel);
        return new ApprovalCardNode(key, planId, title, body, sha is not null ? [new ApprovalRowNode("Bound SHA", "HEAD", sha)] : [], Icon: visual.IconKey, CapabilityLabel: visual.Label);
    }

    private static string? ExtractBoundSha(params string?[] candidates)
    {
        foreach (var candidate in candidates)
        {
            if (!string.IsNullOrWhiteSpace(candidate) && HexShaRegex().Match(candidate) is { Success: true } match)
            {
                return match.Groups["sha"].Value;
            }
        }

        return null;
    }

    [GeneratedRegex(@"(?<![A-Fa-f0-9])(?<sha>[a-fA-F0-9]{40}|[a-fA-F0-9]{12,39})(?![A-Fa-f0-9])", RegexOptions.CultureInvariant)]
    private static partial Regex HexShaRegex();

    internal static StatusKind CardStatusKind(TaskWorkItem card) => card.Status is TaskStatus.Failed ? StatusKind.Error : StageStatusKind(card.Stage);

    private static StatusKind StageStatusKind(string stage) => TasksWorkspaceState.NormalizeStage(stage) switch
    {
        "done" => StatusKind.Done,
        "in-progress" => StatusKind.Working,
        "review" => StatusKind.NeedsYou,
        _ => StatusKind.Idle,
    };
}
