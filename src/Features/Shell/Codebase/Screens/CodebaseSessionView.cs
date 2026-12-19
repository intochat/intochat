using System.Globalization;
using DigitalBrain.UI;
using IntoChat.OS.Modules.Apps.Session;
using IntoChat.OS.Modules.UI.Controls;
using Microsoft.Extensions.Configuration;
using static IntoChat.OS.UI.Kit;

namespace IntoChat.OS.Apps.Codebase;

internal static class CodebaseSessionView
{
    private static readonly KanbanColumnItem[] TaskColumns =
    [
        new("active", "Active", "play"),
        new("blocked", "Blocked", "octagon-alert"),
        new("done", "Done", "circle-check"),
    ];

    internal sealed record ChildSlots(
        Func<string, SearchBoxProps, Node> Search,
        Func<string, TreeProps, Node> Tree,
        Func<string, CodeDiffProps, Node> Diff,
        Func<string, KanbanProps, Node> Kanban);

    public static Node Render(CodebaseScreenState state, IConfiguration? configuration, ChildSlots slots)
    {
        var selection = state.Selection ?? CodebaseSelection.None;
        var defaultRepo = WorkspaceScreenSupport.ResolveDefaultWorkspacePath(configuration);
        return AppShell(
            "codebase-shell",
            BuildSidebar(state, selection, slots),
            BuildStage(state, selection, defaultRepo, slots),
            BuildToolbar(state),
            BuildInspector(state, selection, slots),
            automationName: "Codebase");
    }

    private static Node BuildToolbar(CodebaseScreenState state)
    {
        var actions = new List<Node>();
        if (string.IsNullOrWhiteSpace(state.Repository))
        {
            actions.Add(PrimaryButton("Open Current Workspace", "folder-open").Key("codebase:open-workspace-toolbar").Small().Sends(new CodebaseOpen()).ToNode());
        }

        actions.Add(SoftButton("Refresh", "refresh-cw").Key("refresh").Small().Sends(new CodebaseRefresh()).ToNode());
        actions.Add(GhostButton("Trash selected", "trash-2").Key("trash").Small().Sends(new CodebaseTrash()).ToNode());
        return HStack(Space.Sm)[
            Heading("Codebase", 2, state.Repository ?? "No repository opened"),
            StatusWord(state.Repository is null ? StatusKind.Idle : StatusKind.Done, state.Repository is null ? "Closed" : "Open"),
            FlexSpacer(),
            OverflowSafeActionRow(actions, maxVisible: 3, automationName: "Codebase toolbar actions")
        ];
    }

    private static Node BuildSidebar(CodebaseScreenState state, CodebaseSelection selection, ChildSlots slots)
    {
        var tree = CodebaseTreeHelper.TreeFromRepository(state.Repository ?? "", state.TreeFiles ?? []);
        var treeProps = new TreeProps(tree, AutomationName: "Codebase tree", SelectedId: CodebaseTreeHelper.SelectedTreeNodeId(selection), ExpandedIds: CodebaseTreeHelper.ExpandedFolderIds(state.ExpandedPaths ?? []));
        return VStack(Space.Sm, [
            SectionHeader("Repository"),
            slots.Search(CodebaseSessionScreen.SearchKey, new SearchBoxProps("Search symbols and files", AutomationName: "Search codebase")),
            slots.Tree(CodebaseSessionScreen.TreeKey, treeProps),
        ]);
    }

    private static Node BuildStage(CodebaseScreenState state, CodebaseSelection selection, string defaultRepo, ChildSlots slots)
    {
        var excerpt = state.Excerpt ?? [];
        var symbols = state.Symbols ?? [];
        var openCard = string.IsNullOrWhiteSpace(state.Repository) ? BuildOpenWorkspaceCard(defaultRepo) : null;
        var diffNode = slots.Diff(CodebaseSessionScreen.DiffKey, new CodeDiffProps("Selected file", AutomationName: "Selected file view"));
        var excerptBlock = BuildExcerptBlock(selection, excerpt);
        var symbolsBlock = BuildSymbolsBlock(symbols);
        Node codePane = excerptBlock is not null || symbolsBlock is not null
            ? SplitPane(diffNode, VStack(Space.Sm, [excerptBlock, symbolsBlock]), leadingExtent: 480, sidebarCollapsible: true, minLeadingExtent: 280, maxLeadingExtent: 720, extentStorageKey: "codebase:diff-split")
            : diffNode;

        return VStack(Space.Sm, [
            openCard,
            AdaptiveToolbar("Selected file", subtitle: selection.Path ?? "Nothing selected", automationName: "Selected file header"),
            BuildGiReceiptStrip(state, selection),
            selection.Kind != CodebaseSelectionKind.None ? Banner("Selection", CodebaseTreeHelper.DescribeSelectionText(selection), tone: "neutral", key: "selection-banner") : null,
            codePane,
            selection.Kind == CodebaseSelectionKind.None && excerpt.Length == 0 && symbols.Length == 0 && !string.IsNullOrWhiteSpace(state.Repository)
                ? Empty("Select a file or symbol", "Choose any file in the repository tree or search symbols to inspect diffs and excerpts.")
                : null,
        ]);
    }

    private static Node BuildOpenWorkspaceCard(string defaultRepo)
        => Card("Open Workspace or Repository", "No repository is currently bound. Open the current IntoChat workspace in one click or enter a local repository path.")[
            VStack(
                Space.Sm,
                HStack(
                    Space.Sm,
                    PrimaryButton("Open Current Workspace", "folder-open").Key("codebase:open-workspace").Small().Sends(new CodebaseOpen()).ToNode(),
                    TextField("Repository path", defaultRepo).Key("codebase:repo-input").NoLabel().Value(defaultRepo).Sends(new CodebaseOpen()).ToNode()))
        ].ToNode();

    private static Node BuildGiReceiptStrip(CodebaseScreenState state, CodebaseSelection selection)
    {
        var receipts = state.RecentGiReceipts ?? [];
        var latest = receipts.Length > 0 ? receipts[^1] : null;
        var domain = latest?.ActiveVennHeadId ?? "intochat/codebase-guardian";
        var context = selection.Kind != CodebaseSelectionKind.None ? CodebaseTreeHelper.DescribeSelectionText(selection) : (state.Repository ?? "codebase");
        var posAction = latest?.SelectedRoute is { Length: > 0 } pr && pr != "none" ? pr : "approve-clean-ddd-csharp";
        var negAction = latest?.SelectedRoute is { Length: > 0 } nr && nr != "none" ? nr : "reject-swallow-catch";
        var summary = latest is not null
            ? string.Create(CultureInfo.InvariantCulture, $"{(latest.UsedSystemOneFastPath ? "S1 Fast" : "S2 Assisted")} · {latest.DecisionGateMode} · {latest.ActiveVennHeadId ?? "base"} -> {latest.SelectedRoute} · {latest.WokenZettelCount} Zettels · {latest.GateLatencyMs:0.##} ms · {latest.EstimatedTokensOffloaded} tok offloaded · {latest.OutcomeStatus}")
            : "GI Turn Receipt · Standby (ready for S1/S2 telemetry)";

        return HStack(Space.Xs)[
            latest is not null
                ? MasteryBadge(latest.UsedSystemOneFastPath ? "S1 Fast Path" : "S2 Assisted", passRate: latest.Confidence, ece: 0.0, state: latest.UsedSystemOneFastPath ? "mastered" : "evaluating", automationName: "GI turn receipt badge")
                : StatusPill(StatusKind.Idle, "GI Standby"),
            Text(summary).Tabular(),
            FlexSpacer(),
            OverflowSafeActionRow(
            [
                SoftButton("+1", "thumbs-up").Key("codebase:gi-positive").Small().Sends(new CodebaseGiFeedback(latest?.TurnId, domain, context, posAction, 1.0)).ToNode(),
                GhostButton("-1", "thumbs-down").Key("codebase:gi-negative").Small().Sends(new CodebaseGiFeedback(latest?.TurnId, domain, context, negAction, -1.0)).ToNode(),
            ], maxVisible: 2, automationName: "GI feedback actions")
        ];
    }

    private static Node? BuildExcerptBlock(CodebaseSelection selection, CodebaseFileLine[] excerpt)
        => excerpt.Length == 0
            ? null
            : CodeFeatureBlock(
                selection.Path ?? "Excerpt",
                string.Join("\n", excerpt.Take(20).Select(static line => string.Create(CultureInfo.InvariantCulture, $"{line.Number,4} | {line.Text}"))),
                language: CodebaseTreeHelper.InferCodeLanguage(selection.Path),
                showLineNumbers: false,
                allowCopy: true,
                maxHeight: 260,
                automationName: "File excerpt");

    private static Node? BuildSymbolsBlock(CodebaseSymbolHit[] symbols)
        => symbols.Length == 0
            ? null
            : VStack(Space.Xs, [
                SectionHeader("Symbols"),
                .. symbols.Take(10).Select(static hit => (Node)Text(string.Create(CultureInfo.InvariantCulture, $"{hit.Kind} {hit.Name} — {hit.RelativePath}:{hit.Line}")).Tabular())
            ]).ToNode();

    private static Node BuildInspector(CodebaseScreenState state, CodebaseSelection selection, ChildSlots slots)
    {
        var tasks = state.Tasks ?? [];
        var kanbanProps = new KanbanProps(
            "Work tasks",
            TaskColumns,
            tasks.Select(static task => new KanbanCardItem("task:" + task.WorkId, CodebaseTreeHelper.TaskColumn(task), task.Title, $"{task.Owner} · {task.Done}/{task.Total}", CodebaseTreeHelper.TaskStatusLabel(task), task.Owner)).ToArray(),
            AutomationName: "IWork tasks",
            SelectedCardId: selection.Kind == CodebaseSelectionKind.Task ? "task:" + (selection.Path ?? selection.Detail) : null);
        var selectedTaskId = selection.Kind == CodebaseSelectionKind.Task ? selection.Path ?? selection.Detail : null;

        return VStack(Space.Sm, [
            SectionHeader("Tasks"),
            slots.Kanban(CodebaseSessionScreen.TasksKey, kanbanProps),
            selectedTaskId is { Length: > 0 }
                ? HStack(Space.Sm, [
                    SoftButton("Complete", "check").Key("complete-task").Small().Sends(new CodebaseCompleteTask(selectedTaskId)).ToNode(),
                    GhostButton("Cancel", "x").Key("cancel-task").Small().Sends(new CodebaseCancelTask(selectedTaskId)).ToNode(),
                ]).ToNode()
                : null,
            state.Status.Length > 0 ? Text(state.Status).ToNode() : null,
        ]);
    }
}
