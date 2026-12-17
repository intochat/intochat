using System.Globalization;
using DigitalBrain.Rules;
using DigitalBrain.UI;
using IntoChat.Markdraw.Screens;
using IntoChat.OS.Apps;
using IntoChat.OS.Modules.Apps;
using IntoChat.OS.Modules.UI.Controls;
using IntoChat.OS.UI;
using static IntoChat.OS.UI.Kit;

namespace IntoChat.Markdraw;

internal static class MarkdrawView
{
    public const string LensTabsKey = "markdraw-lens-tabs";
    public const string OutlineListKey = "markdraw-outline";

    public static Node Render(
        MarkdrawAppState state,
        Node? canvasNode,
        Rejected? lastRejection = null,
        ScreenControlKit? controls = null)
    {
        ArgumentNullException.ThrowIfNull(state);

        var isDslLens = string.Equals(state.ViewLens, "dsl", StringComparison.OrdinalIgnoreCase) || canvasNode is null;
        var shapeCount = state.Elements.Count(static e => e.Kind is not ("arrow" or "line"));
        var connectorCount = state.Elements.Count(static e => e.Kind is "arrow" or "line");
        var fileName = Path.GetFileName(state.ActiveDocument);
        var inoPrompt = $"@ino Co-draw on {state.ActiveDocument} in Markdraw";

        var lensItems = new TabStripItem[]
        {
            new("canvas", "Canvas", Icon: "pen-tool"),
            new("dsl", "DSL & Elements", Icon: "code", Badge: $"{state.Elements.Length}"),
        };

        Node lensSwitcher = controls is { } uiTabs
            ? uiTabs.Tabs(
                key: LensTabsKey,
                items: lensItems,
                selectedId: isDslLens ? "dsl" : "canvas",
                automationName: "Markdraw view mode",
                onSelect: Sends(new MarkdrawSetViewLens()))
            : HStack(Space.Xs)[
                (!isDslLens ? PrimaryButton("Canvas", "pen-tool") : GhostButton("Canvas", "pen-tool"))
                    .Key("lens-canvas")
                    .Small()
                    .Sends(new MarkdrawSetViewLens("canvas")),
                (isDslLens ? PrimaryButton($"DSL & Elements ({state.Elements.Length})", "code") : GhostButton($"DSL & Elements ({state.Elements.Length})", "code"))
                    .Key("lens-dsl")
                    .Small()
                    .Sends(new MarkdrawSetViewLens("dsl"))
            ];

        var summaryMeta = string.Create(
            CultureInfo.InvariantCulture,
            $"{shapeCount} shapes · {connectorCount} arrows · rev {state.Revision}");

        var toolbarActions = OverflowSafeActionRow(
            [
                GhostButton("CRM Lineage", "bar-chart-2")
                    .Key("diagram-crm-data")
                    .Small()
                    .Sends(new MarkdrawFromData("Pipeline Opportunities by Amount"))
                    .ToNode(),
                GhostButton(".svg", "image")
                    .Key("export-svg")
                    .Small()
                    .Sends(new MarkdrawExport("svg"))
                    .Guard(state.HasCanvasElements())
                    .ToNode(),
                GhostButton(".excalidraw", "file-json")
                    .Key("export-excalidraw")
                    .Small()
                    .Sends(new MarkdrawExport("excalidraw"))
                    .Guard(state.HasCanvasElements())
                    .ToNode(),
                GhostButton("Ask @ino ↗", Icons.Sparkles)
                    .Key("ask-ino")
                    .Small()
                    .WithIntent(IntentKind.OpenWindow, AppSignals.OpenApp("ino", inoPrompt).Arg)
                    .ToNode(),
                PrimaryButton("Save", "save")
                    .Key("save-to-files")
                    .Small()
                    .Shortcut("⌘S")
                    .Sends(new MarkdrawSave(state.ActiveDocument))
                    .ToNode(),
            ],
            maxVisible: 4,
            alignment: "end",
            automationName: "Markdraw canvas actions");

        var toolbar = HStack(Space.Sm)[
            Heading(fileName, level: 4),
            lensSwitcher,
            MutedText(summaryMeta).Tabular(),
            FlexSpacer(),
            toolbarActions
        ];

        var sidebar = RenderSidebar(state, shapeCount, connectorCount, controls);

        Node stage = isDslLens
            ? RenderDslAndElementsInspector(state)
            : canvasNode!;

        Node body = lastRejection is not null
            ? VStack(Space.Sm)[
                ErrorBoundaryCard(
                    "Canvas rule refused command",
                    string.Join(" ", lastRejection.Messages),
                    detail: $"Rule(s): {string.Join(", ", lastRejection.Rules)} · Document: {state.ActiveDocument}",
                    retryLabel: "Switch to DSL",
                    retryCommand: Sends(new MarkdrawSetViewLens("dsl"))),
                stage
            ]
            : stage;

        return AppShell(
            key: "markdraw-shell",
            sidebar: sidebar,
            body: body,
            toolbar: toolbar,
            inspector: null,
            automationName: $"Markdraw · {fileName}",
            edgeToEdge: !isDslLens && lastRejection is null,
            windowStatus: "ready",
            windowStatusLabel: state.Status);
    }

    private static Node RenderSidebar(
        MarkdrawAppState state,
        int shapeCount,
        int connectorCount,
        ScreenControlKit? controls)
    {
        var isArchitecture = state.ActiveDocument.Contains("architecture", StringComparison.OrdinalIgnoreCase);
        var isPipeline = state.ActiveDocument.Contains("pipeline", StringComparison.OrdinalIgnoreCase);

        var extraWorkspaceFiles = (state.WorkspaceDrawings ?? [])
            .Where(static path => !string.IsNullOrWhiteSpace(path)
                && !string.Equals(path, "/work/architecture.markdraw", StringComparison.OrdinalIgnoreCase)
                && !string.Equals(path, "/work/pipeline-flow.markdraw", StringComparison.OrdinalIgnoreCase))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();

        var outlineItems = state.Elements
            .Select(static el =>
            {
                var isConnector = el.Kind is "arrow" or "line";
                var title = !string.IsNullOrWhiteSpace(el.Label)
                    ? el.Label
                    : isConnector && !string.IsNullOrWhiteSpace(el.FromId)
                        ? $"{el.FromId} → {el.ToId}"
                        : el.Id;
                var subtitle = isConnector && !string.IsNullOrWhiteSpace(el.FromId)
                    ? $"{el.FromId} → {el.ToId}"
                    : string.Create(CultureInfo.InvariantCulture, $"{el.X},{el.Y} · {el.Width}×{el.Height}");
                return new ListBoxItem(
                    Id: el.Id,
                    Title: title,
                    Subtitle: subtitle,
                    Group: isConnector ? "Connectors" : "Shapes",
                    Icon: IconForElementKind(el.Kind),
                    Badge: el.Kind,
                    BadgeTone: isConnector ? "done" : "neutral");
            })
            .ToArray();

        Node outlineNode = outlineItems.Length == 0
            ? MutedText("No elements on canvas.")
            : controls is { } uiList
                ? uiList.ListView(
                    key: OutlineListKey,
                    items: outlineItems,
                    selectedId: state.SelectedElementId,
                    automationName: "Canvas scene outline",
                    onSelect: Sends(new MarkdrawSelectElement()))
                : VStack(Space.Xs, [
                    .. outlineItems.Select(item => NavItem(
                        key: $"outline:{item.Id}",
                        label: item.Title,
                        icon: item.Icon ?? "square",
                        action: item.Id,
                        selected: string.Equals(item.Id, state.SelectedElementId, StringComparison.OrdinalIgnoreCase),
                        badge: item.Badge,
                        command: Sends(new MarkdrawSelectElement(item.Id)),
                        subtitle: item.Subtitle)),
                ]);

        var nodes = new List<Node>
        {
            SectionHeader("Templates"),
            NavItem(
                key: "tpl-architecture",
                label: "System Architecture",
                icon: "layers",
                action: "architecture",
                selected: isArchitecture,
                badge: "11",
                command: Sends(new MarkdrawSwitchTemplate("architecture")),
                subtitle: "/work/architecture.markdraw"),
            NavItem(
                key: "tpl-pipeline",
                label: "Deal & Data Pipeline",
                icon: "git-branch",
                action: "pipeline",
                selected: isPipeline,
                badge: "9",
                command: Sends(new MarkdrawSwitchTemplate("pipeline")),
                subtitle: "/work/pipeline-flow.markdraw"),
        };

        if (extraWorkspaceFiles.Length > 0)
        {
            nodes.Add(SectionHeader("Workspace Files", $"{extraWorkspaceFiles.Length}"));
            foreach (var filePath in extraWorkspaceFiles)
            {
                var name = Path.GetFileName(filePath);
                var isExport = !filePath.EndsWith(".markdraw", StringComparison.OrdinalIgnoreCase);
                nodes.Add(NavItem(
                    key: $"doc:{filePath}",
                    label: name,
                    icon: isExport ? "download" : "file-text",
                    action: filePath,
                    selected: string.Equals(state.ActiveDocument, filePath, StringComparison.OrdinalIgnoreCase),
                    command: Sends(new MarkdrawOpen(filePath)),
                    subtitle: filePath));
            }
        }

        if (!string.IsNullOrWhiteSpace(state.LastExportPath))
        {
            nodes.Add(SectionHeader("Last Export"));
            nodes.Add(MutedText(state.LastExportPath!).Tabular());
        }

        nodes.Add(SectionHeader(
            "Scene Outline",
            string.Create(CultureInfo.InvariantCulture, $"{shapeCount} shapes · {connectorCount} arrows")));
        nodes.Add(outlineNode);

        return VStack(Space.Xs, [.. nodes]);
    }

    private static Node RenderDslAndElementsInspector(MarkdrawAppState state)
    {
        var rows = state.Elements
            .Select(static e => (IReadOnlyList<string>)
            [
                e.Id,
                e.Kind,
                e.Kind is "arrow" or "line" && !string.IsNullOrWhiteSpace(e.FromId)
                    ? $"{e.FromId} -> {e.ToId}" + (string.IsNullOrWhiteSpace(e.Label) ? string.Empty : $" ({e.Label})")
                    : e.Label,
                e.Kind is "arrow" or "line"
                    ? "connector"
                    : string.Create(CultureInfo.InvariantCulture, $"{e.X},{e.Y} ({e.Width}x{e.Height})"),
            ])
            .ToArray();

        var shapeCount = state.Elements.Count(static e => e.Kind is not ("arrow" or "line"));
        var connectorCount = state.Elements.Count(static e => e.Kind is "arrow" or "line");
        return WorkbenchPage(
            key: "markdraw-dsl-workbench",
            title: $"{Path.GetFileName(state.ActiveDocument)} · Source & Elements",
            subtitle: state.Status,
            headerActions: OverflowSafeActionRow(
                [
                    new TagPill($"{state.Format} · rev {state.Revision}", "done"),
                    GhostButton("Back to Live Canvas", "pen-tool")
                        .Key("back-to-canvas")
                        .Small()
                        .Sends(new MarkdrawSetViewLens("canvas"))
                        .ToNode(),
                ],
                maxVisible: 2,
                alignment: "end",
                automationName: "Inspector actions"),
            stage: VStack(Space.Lg)[
                Grid(3, Space.Sm)[
                    MetricTile("md-shapes", "markdraw", "Shapes", shapeCount.ToString(CultureInfo.InvariantCulture), statusLabel: "Canvas", statusTone: "done"),
                    MetricTile("md-connectors", "markdraw", "Connectors", connectorCount.ToString(CultureInfo.InvariantCulture), statusLabel: "Edges", statusTone: "neutral"),
                    MetricTile("md-revision", "markdraw", "Revision", $"v{state.Revision}", delta: state.Format, deltaTone: "accent")
                ],
                SettingsSection(
                    key: "markdraw-dsl-section",
                    label: "Markdraw Source (.markdraw)",
                    description: "Shared Markdown sketch document synchronized with the live canvas and Ino co-drawing patches.",
                    flat: true,
                    children:
                    [
                        CodeFeatureBlock(state.ActiveDocument, state.Content, language: "markdown", showLineNumbers: true, allowCopy: true, maxHeight: 320),
                    ]),
                SettingsSection(
                    key: "markdraw-elements-section",
                    label: $"Scene Elements ({state.Elements.Length})",
                    flat: true,
                    children:
                    [
                        Table(
                            $"Canvas Elements ({state.Elements.Length} items in {state.ActiveDocument})",
                            ["ID", "Kind", "Label / Connection", "Geometry"],
                            rows,
                            sourceNeuronUri: "neuron://local/apps/markdraw#elements") with
                        { From = "Markdraw" },
                    ])
            ]);
    }

    private static string IconForElementKind(string kind) => (kind ?? string.Empty).Trim().ToLowerInvariant() switch
    {
        "frame" => "layout",
        "diamond" => "git-commit",
        "ellipse" or "circle" => "circle",
        "arrow" or "line" => "arrow-right",
        "text" or "note" => "type",
        "freedraw" => "edit-3",
        _ => "square",
    };
}
