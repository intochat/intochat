using System.Globalization;
using System.Text.RegularExpressions;
using IntoChat.Confirmation;
using IntoChat.Rules;
using IntoChat.Host.Visuals;
using IntoChat.Modules.Apps.Approvals;
using static IntoChat.UI.Kit;
using TaskStatus = IntoChat.Modules.Apps.Tasks.TaskStatus;

namespace IntoChat.Apps.Tasks;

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
            sections.Add(new ErrorBoundaryNode(
                "That change was not allowed",
                string.Join(" ", lastRejection.Messages),
                $"Operation: {lastRejection.Operation} · Rule(s): {string.Join(", ", lastRejection.Rules)}",
                AutomationName: "Approval rule rejection"));
        }

        sections.Add(RenderApprovalMetrics(board.Items, approvals.Length + confirmations.Length));
        sections.Add(new InfoBar(
            "Only you can confirm these",
            "Pull request approvals and new capabilities wait here until you, signed in, say yes.",
            "neutral"));

        if (confirmations.Length > 0 || approvals.Length > 0)
        {
            var gateCards = BuildApprovalGateCards("tab", approvals, confirmations, focusedConfirmationId: null, includeBadges: false);
            sections.Add(new Surface(
                [VStack(Space.Sm, [.. gateCards])],
                SurfaceKind.Elevated,
                "Pending Confirmations",
                string.Create(CultureInfo.InvariantCulture, $"{gateCards.Count} item(s)")));
        }

        sections.Add(RenderSelectedTaskSurface(state, board));
        return VStack(Space.Md, [.. sections]);
    }

    private static Node RenderApprovalMetrics(TaskWorkItem[] items, int waitingCount) => Grid(
        3,
        Space.Sm,
        new MetricTileNode("tasks-tab-total", "tasks", "Total Tasks", $"{items.Length}", Delta: $"{items.Count(static t => t.Stage == "in-progress")} in progress", DeltaTone: "accent"),
        new MetricTileNode("tasks-tab-gates", "tasks", "Waiting Approvals", $"{waitingCount}", Delta: "Person-only sign-off", DeltaTone: waitingCount > 0 ? "working" : "done"),
        new MetricTileNode("tasks-tab-done", "tasks", "Completed", $"{items.Count(static t => t.Stage == "done")}", Delta: "Ready to archive", DeltaTone: "done"));

    private static Node RenderSelectedTaskSurface(TasksWorkspaceState state, TaskBoard board)
    {
        if (board.Find(state.SelectedTaskId) is not { } selected)
        {
            return VStack(
                Space.Sm,
                new LottieNode(MotionAssets.EmptyBrain, Width: 48, Height: 48, FallbackIcon: Icons.LayoutGrid, AutomationName: "No task selected"),
                new EmptyStateNode("No task selected.", "Select any card on the Kanban board or row in the list to inspect its details."));
        }

        List<Node?> detailNodes =
        [
            HStack(
                Space.Sm,
                StatusPill(CardStatusKind(selected), TaskBoard.StatusTitle(selected)),
                StatusPill(StatusKind.Idle, $"Owner: {selected.Owner}"),
                StatusPill(StatusKind.Idle, $"Kind: {selected.Tag}")),
            !string.IsNullOrWhiteSpace(selected.Description)
                ? new Text(selected.Description)
                : new Text("No additional task description recorded.") { Tone = "muted" },
        ];

        if (state.Source is { Length: > 0 } src)
        {
            detailNodes.Add(new CodeBlockNode(src, "csharp", "Deployed / Staged Unit Source", MaxHeight: 260));
        }

        return new Surface([VStack(Space.Sm, [.. detailNodes])], SurfaceKind.Elevated, $"Task Details · {selected.Title}", $"ID: {selected.Id}");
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
            coveredPlans.Add(conf.Request.Id);
            var sha = ExtractBoundSha(conf.Request.Id, conf.Request.Subject, conf.Request.Body);
            if (includeBadges)
            {
                var shaBadge = sha is not null ? $"SHA {sha[..Math.Min(8, sha.Length)]}" : "Person Gate";
                var isFocused = string.Equals(focusedConfirmationId, conf.Request.Id, StringComparison.Ordinal);
                cards.Add(HStack(
                    Space.Xs,
                    StatusPill(isFocused ? StatusKind.Working : StatusKind.NeedsYou, shaBadge),
                    new Text(conf.Request.Title) { Tone = "muted" }));
            }

            cards.Add(MakeApprovalCard($"{prefix}:confirm:{conf.Request.Id}", conf.Request.Id, conf.Request.Subject, conf.Request.Title, conf.Request.Body, sha));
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
