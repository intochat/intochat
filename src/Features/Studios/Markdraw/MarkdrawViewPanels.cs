using System.Globalization;
using DigitalBrain.UI;
using IntoChat.Markdraw.Screens;
using IntoChat.OS.Modules.UI.Controls;
using IntoChat.OS.UI;
using static IntoChat.OS.UI.Kit;

namespace IntoChat.Markdraw;

internal static class MarkdrawViewPanels
{
    public static Node RenderSidebar(MarkdrawAppState state, int shapeCount, int connectorCount, ScreenControlKit? controls)
    {
        var nodes = new List<Node>
        {
            SectionHeader("Templates"),
            NavItem(key: "tpl-architecture", label: "System Architecture", icon: "layers", action: "architecture",
                selected: state.ActiveDocument.Contains("architecture", StringComparison.OrdinalIgnoreCase), badge: "11",
                command: Sends(new MarkdrawSwitchTemplate("architecture")), subtitle: "/work/architecture.markdraw"),
            NavItem(key: "tpl-pipeline", label: "Deal & Data Pipeline", icon: "git-branch", action: "pipeline",
                selected: state.ActiveDocument.Contains("pipeline", StringComparison.OrdinalIgnoreCase), badge: "9",
                command: Sends(new MarkdrawSwitchTemplate("pipeline")), subtitle: "/work/pipeline-flow.markdraw"),
        };

        AppendWorkspaceFiles(nodes, state);
        if (!string.IsNullOrWhiteSpace(state.LastExportPath))
        {
            nodes.Add(SectionHeader("Last Export"));
            nodes.Add(MutedText(state.LastExportPath!).Tabular());
        }

        nodes.Add(SectionHeader("Scene Outline", string.Create(CultureInfo.InvariantCulture, $"{shapeCount} shapes · {connectorCount} arrows")));
        nodes.Add(BuildOutlineNode(state, controls));
        return VStack(Space.Xs, [.. nodes]);
    }

    public static Node RenderDslAndElementsInspector(MarkdrawAppState state)
    {
        var rows = state.Elements.Select(static e => (IReadOnlyList<string>)
        [
            e.Id, e.Kind,
            e.Kind is "arrow" or "line" && !string.IsNullOrWhiteSpace(e.FromId) ? $"{e.FromId} -> {e.ToId}" + (string.IsNullOrWhiteSpace(e.Label) ? string.Empty : $" ({e.Label})") : e.Label,
            e.Kind is "arrow" or "line" ? "connector" : string.Create(CultureInfo.InvariantCulture, $"{e.X},{e.Y} ({e.Width}x{e.Height})"),
        ]).ToArray();

        var shapeCount = state.Elements.Count(static e => e.Kind is not ("arrow" or "line"));
        var connectorCount = state.Elements.Count(static e => e.Kind is "arrow" or "line");
        return WorkbenchPage(
            key: "markdraw-dsl-workbench", title: $"{Path.GetFileName(state.ActiveDocument)} · Source & Elements", subtitle: state.Status,
            headerActions: OverflowSafeActionRow([
                new TagPill($"{state.Format} · rev {state.Revision}", "done"),
                GhostButton("Back to Live Canvas", "pen-tool").Key("back-to-canvas").Small().Sends(new MarkdrawSetViewLens("canvas")).ToNode(),
            ], maxVisible: 2, alignment: "end", automationName: "Inspector actions"),
            stage: VStack(Space.Lg)[
                Grid(3, Space.Sm)[
                    MetricTile("md-shapes", "markdraw", "Shapes", shapeCount.ToString(CultureInfo.InvariantCulture), statusLabel: "Canvas", statusTone: "done"),
                    MetricTile("md-connectors", "markdraw", "Connectors", connectorCount.ToString(CultureInfo.InvariantCulture), statusLabel: "Edges", statusTone: "neutral"),
                    MetricTile("md-revision", "markdraw", "Revision", $"v{state.Revision}", delta: state.Format, deltaTone: "accent")
                ],
                SettingsSection(key: "markdraw-dsl-section", label: "Markdraw Source (.markdraw)", description: "Shared Markdown sketch document synchronized with the live canvas and Ino co-drawing patches.", flat: true,
                    children: [CodeFeatureBlock(state.ActiveDocument, state.Content, "markdown", true, true, 320)]),
                SettingsSection(key: "markdraw-elements-section", label: $"Scene Elements ({state.Elements.Length})", flat: true,
                    children: [Table("Markdraw Elements", ["Id", "Kind", "Label / Link", "Bounds"], rows)])
            ]);
    }

    private static void AppendWorkspaceFiles(List<Node> nodes, MarkdrawAppState state)
    {
        var extra = (state.WorkspaceDrawings ?? [])
            .Where(static path => !string.IsNullOrWhiteSpace(path)
                && !string.Equals(path, "/work/architecture.markdraw", StringComparison.OrdinalIgnoreCase)
                && !string.Equals(path, "/work/pipeline-flow.markdraw", StringComparison.OrdinalIgnoreCase))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();

        if (extra.Length == 0) { return; }
        nodes.Add(SectionHeader("Workspace Files", $"{extra.Length}"));
        foreach (var filePath in extra)
        {
            var isExport = !filePath.EndsWith(".markdraw", StringComparison.OrdinalIgnoreCase);
            nodes.Add(NavItem(
                key: $"doc:{filePath}", label: Path.GetFileName(filePath), icon: isExport ? "download" : "file-text",
                action: filePath, selected: string.Equals(state.ActiveDocument, filePath, StringComparison.OrdinalIgnoreCase),
                command: Sends(new MarkdrawOpen(filePath)), subtitle: filePath));
        }
    }

    private static Node BuildOutlineNode(MarkdrawAppState state, ScreenControlKit? controls)
    {
        var outlineItems = state.Elements.Select(static el =>
        {
            var isConnector = el.Kind is "arrow" or "line";
            var title = !string.IsNullOrWhiteSpace(el.Label) ? el.Label : isConnector && !string.IsNullOrWhiteSpace(el.FromId) ? $"{el.FromId} → {el.ToId}" : el.Id;
            var subtitle = isConnector && !string.IsNullOrWhiteSpace(el.FromId) ? $"{el.FromId} → {el.ToId}" : string.Create(CultureInfo.InvariantCulture, $"{el.X},{el.Y} · {el.Width}×{el.Height}");
            return new ListBoxItem(el.Id, title, subtitle, Group: isConnector ? "Connectors" : "Shapes", Icon: IconForElementKind(el.Kind), Badge: el.Kind, BadgeTone: isConnector ? "done" : "neutral");
        }).ToArray();

        if (outlineItems.Length == 0) { return MutedText("No elements on canvas."); }
        return controls is { } uiList
            ? uiList.ListView(key: MarkdrawView.OutlineListKey, items: outlineItems, selectedId: state.SelectedElementId, automationName: "Canvas scene outline", onSelect: Sends(new MarkdrawSelectElement()))
            : VStack(Space.Xs, [.. outlineItems.Select(item => NavItem(
                key: $"outline:{item.Id}", label: item.Title, icon: item.Icon ?? "square", action: item.Id,
                selected: string.Equals(item.Id, state.SelectedElementId, StringComparison.OrdinalIgnoreCase),
                badge: item.Badge, command: Sends(new MarkdrawSelectElement(item.Id)), subtitle: item.Subtitle))]);
    }

    private static string IconForElementKind(string? kind) => kind switch
    {
        "arrow" or "line" => "arrow-right",
        "diamond" => "diamond",
        "ellipse" => "circle",
        "frame" => "frame",
        "text" or "note" => "type",
        "freedraw" => "pen-tool",
        _ => "square",
    };
}
