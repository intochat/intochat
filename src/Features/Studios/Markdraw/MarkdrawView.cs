using System.Globalization;
using DigitalBrain.Rules;
using DigitalBrain.UI;
using IntoChat.Features.Studios.Shared;
using IntoChat.Markdraw.Screens;
using IntoChat.OS.Modules.UI.Controls;
using IntoChat.OS.UI;
using static IntoChat.OS.UI.Kit;

namespace IntoChat.Markdraw;

internal static class MarkdrawView
{
    public const string LensTabsKey = "markdraw-lens-tabs";
    public const string OutlineListKey = "markdraw-outline";

    public static Node Render(MarkdrawAppState state, Node? canvasNode, Rejected? lastRejection = null, ScreenControlKit? controls = null)
    {
        ArgumentNullException.ThrowIfNull(state);
        var isDslLens = string.Equals(state.ViewLens, "dsl", StringComparison.OrdinalIgnoreCase) || canvasNode is null;
        var shapeCount = state.Elements.Count(static e => e.Kind is not ("arrow" or "line"));
        var connectorCount = state.Elements.Count(static e => e.Kind is "arrow" or "line");
        var fileName = Path.GetFileName(state.ActiveDocument);

        var toolbar = BuildToolbar(state, fileName, isDslLens, shapeCount, connectorCount, controls);
        var sidebar = MarkdrawViewPanels.RenderSidebar(state, shapeCount, connectorCount, controls);
        Node stage = isDslLens ? MarkdrawViewPanels.RenderDslAndElementsInspector(state) : canvasNode!;
        Node body = lastRejection is null ? stage : VStack(Space.Sm)[
            ErrorBoundaryCard("Canvas rule refused command", string.Join(" ", lastRejection.Messages),
                detail: $"Rule(s): {string.Join(", ", lastRejection.Rules)} · Document: {state.ActiveDocument}",
                retryLabel: "Switch to DSL", retryCommand: Sends(new MarkdrawSetViewLens("dsl"))),
            stage
        ];
        return AppShell(
            key: "markdraw-shell", sidebar: sidebar, body: body, toolbar: toolbar, inspector: null,
            automationName: $"Markdraw · {fileName}", edgeToEdge: !isDslLens && lastRejection is null,
            windowStatus: "ready", windowStatusLabel: state.Status);
    }

    private static Node BuildToolbar(MarkdrawAppState state, string fileName, bool isDslLens, int shapeCount, int connectorCount, ScreenControlKit? controls)
    {
        var inoPrompt = $"@ino Co-draw on {state.ActiveDocument} in Markdraw";
        var lensItems = new TabStripItem[] { new("canvas", "Canvas", Icon: "pen-tool"), new("dsl", "DSL & Elements", Icon: "code", Badge: $"{state.Elements.Length}") };
        Node lensSwitcher = controls is { } uiTabs
            ? uiTabs.Tabs(key: LensTabsKey, items: lensItems, selectedId: isDslLens ? "dsl" : "canvas", automationName: "Markdraw view mode", onSelect: Sends(new MarkdrawSetViewLens()))
            : HStack(Space.Xs)[
                (!isDslLens ? PrimaryButton("Canvas", "pen-tool") : GhostButton("Canvas", "pen-tool")).Key("lens-canvas").Small().Sends(new MarkdrawSetViewLens("canvas")),
                (isDslLens ? PrimaryButton($"DSL & Elements ({state.Elements.Length})", "code") : GhostButton($"DSL & Elements ({state.Elements.Length})", "code")).Key("lens-dsl").Small().Sends(new MarkdrawSetViewLens("dsl"))
            ];

        var toolbarActions = OverflowSafeActionRow(
            [
                GhostButton("CRM Lineage", "bar-chart-2").Key("diagram-crm-data").Small().Sends(new MarkdrawFromData("Pipeline Opportunities by Amount")).ToNode(),
                GhostButton(".svg", "image").Key("export-svg").Small().Sends(new MarkdrawExport("svg")).Guard(state.HasCanvasElements()).ToNode(),
                GhostButton(".excalidraw", "file-json").Key("export-excalidraw").Small().Sends(new MarkdrawExport("excalidraw")).Guard(state.HasCanvasElements()).ToNode(),
                GhostButton("Ask @ino ↗", Icons.Sparkles).Key("ask-ino").Small().WithIntent(IntentKind.OpenWindow, StudioWindowIntent.OpenApp("ino", inoPrompt).Arg).ToNode(),
                PrimaryButton("Save", "save").Key("save-to-files").Small().Shortcut("⌘S").Sends(new MarkdrawSave(state.ActiveDocument)).ToNode(),
            ],
            maxVisible: 4,
            alignment: "end",
            automationName: "Markdraw canvas actions");

        var summaryMeta = string.Create(CultureInfo.InvariantCulture, $"{shapeCount} shapes · {connectorCount} arrows · rev {state.Revision}");
        return HStack(Space.Sm)[Heading(fileName, level: 4), lensSwitcher, MutedText(summaryMeta).Tabular(), FlexSpacer(), toolbarActions];
    }
}
