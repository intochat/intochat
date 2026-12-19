using DigitalBrain.UI;
using static IntoChat.OS.UI.Kit;

namespace IntoChat.OS.Apps.Gallery;

internal static class GalleryDocFallbackA
{
    internal static IReadOnlyList<Node>? TryPreview(string kind) => kind switch
    {
        "column" => [VStack(Space.Sm)[Card("Layer 1 — Sunk → Page → Card")[MutedText("Vertical stack (`VStack(Space.Sm)`) spacing cards evenly on the window stage.")], Card("Layer 2 — Specular Top Edge")[MutedText("Cards lift cleanly off `surfacePage` with a 1px top highlight.")]].ToNode()],
        "row" => [HStack(Space.Sm)[StatusPill(StatusKind.Done, "Synced"), StatusPill(StatusKind.Working, "Indexing"), StatusPill(StatusKind.NeedsYou, "Awaiting approval")].ToNode()],
        "grid" => [Grid(3, Space.Md)[Metric("Active Neurons", "142", "+12%", BadgeTone.Accent, "cpu"), Metric("Turn Latency", "184 ms", "-22 ms", BadgeTone.Done, "zap"), Metric("ArtCraft Studios", "15 / 15", "Online", BadgeTone.Done, "palette")].ToNode()],
        "splitPane" => [Split(Card("Master Rail")[MutedText("Leading navigation or filter pane (`240px`).")], Card("Detail Stage")[Text("Primary workspace content expands to fill remaining width.")], leadingExtent: 220)],
        "surface" => [VStack(Space.Md)[Toolbar(StatusPill(StatusKind.Done, "FigCraft Connected"), FlexSpacer(), GhostButton("Inspect Tokens", "Sliders").Small().Sends(LoggedExample("surface", "InspectTokens"))), CodeFeatureBlock("Warm Ink & Paper Surface Ladder", "Sunk (#110F0B) -> Page (#17140F) -> Card (#211D17) -> Elevated (#2B261E)", "csharp", maxHeight: 140)].ToNode()],
        "divider" => [VStack(Space.Sm)[Text("Above the hairline section rule"), Divider("SECTION BOUNDARY"), MutedText("Below the labelled divider")].ToNode()],
        "spacer" => [Toolbar(new Badge("Leading"), FlexSpacer(), new Badge("Pushed to trailing edge via FlexSpacer()", "accent"))],
        "collection" => [new Collection([new Entry("c-1", "FigCraft UI Kit", $"Mounted at {GalleryDocCatalog.FigCraftWorkspacePath}") { Trailing = "Tracked" }, new Entry("c-2", "VectorCraft Icons", "24x24 keylined SVG assets") { Trailing = "Ready" }])],
        "heading" => [VStack(Space.Sm)[Heading("Inter Display Headline", 2, " Crisp optical display typography for titles >= 17px."), SectionHeader("UPPERCASE EYEBROW GROUP HEADER")].ToNode()],
        "text" => [VStack(Space.Xs)[Text("Primary body copy rendered in Inter 14px with warm high-contrast ink."), MutedText("Secondary muted metadata line for supporting context and timestamps.")].ToNode()],
        "markdown" => [Markdown("### Native Markdown Node\nSupports **strong emphasis**, inline `IntoChat.OS.UI.Kit` code pills, and structured bullet lists:\n- **Zero raw CSS drift** across OS apps\n- **Tabular lining numerals** (`1,248.00 ms`)")],
        "badge" => [HStack(Space.Sm)[new Badge("Default"), new Badge("Accent", "accent"), StatusWord(StatusKind.Done, "Healthy"), StatusWord(StatusKind.Working, "Compiling"), StatusWord(StatusKind.Error, "Refused")].ToNode()],
        "tagPill" => [HStack(Space.Sm)[StatusPill(StatusKind.Done, "Verified"), StatusPill(StatusKind.Working, "Running"), StatusPill(StatusKind.NeedsYou, "Review"), StatusPill(StatusKind.Error, "Blocked")].ToNode()],
        "keyCap" => [HStack(Space.Sm)[KeyCap("⌘K"), KeyCap("⇧⌘P"), KeyCap("Esc", flat: true), KeyCap("↵", flat: true)].ToNode()],
        "field" => [VStack(Space.Md)[InlineSaveField("Brain Endpoint", "https://api.intochat.ai/v1", state: "dirty").Value("https://api.intochat.ai/v1").Sends(LoggedExample("field", "SaveEndpoint")), InlineSaveField("Synced Workspace", GalleryDocCatalog.FigCraftWorkspacePath, state: "saved").Value(GalleryDocCatalog.FigCraftWorkspacePath).Sends(LoggedExample("field", "SaveWorkspace"))].ToNode()],
        "intent" => [HStack(Space.Sm)[Button("Copy Design Path", "copy").WithIntent(IntentKind.Copy, GalleryDocCatalog.FigCraftWorkspacePath), PrimaryButton("Open FigCraft Studio", "pen-tool").WithIntent(IntentKind.OpenWindow, "os://window/open?app=figcraft&input=%2Fwork%2Fdesign%2Fintochat-ui-kit.figcraft")].ToNode()],
        "progress" => [VStack(Space.Sm)[new Progress("Extracting WASM Studio Bundle", 0.74), new Progress("Indexing Brain RelateDB Graph", 0.38)].ToNode()],
        "infoBar" => [Banner("Design System Synced", $"intochat-ui-kit.figcraft is mounted in the Brain workspace at {GalleryDocCatalog.FigCraftWorkspacePath}.", "accent")],
        "toast" => [new Toast($"Saved to {GalleryDocCatalog.FigCraftWorkspacePath}")],
        "card" => [Card("Elevated Warm Paper Card", "Lifted off surfacePage with a crisp 1px top specular highlight.")[HStack(Space.Sm)[StatusPill(StatusKind.Done, "WCAG AA"), MutedText("Zero muddy card-on-card blending")]].ToNode()],
        "dataTable" => [Table("Surface Elevation Ladder", ["Tier", "Token", "Dark Hex", "Role"], [["0 · Sunk", "surfaceSunk", "#110F0B", "Docked sidebars & code wells"], ["1 · Page", "surfacePage", "#17140F", "OS window background canvas"], ["2 · Card", "surfaceCard", "#2A251E", "Cards & SettingsSections"], ["3 · Elevated", "surfaceElevated", "#332D25", "Menus, popovers & hover lift"]])],
        _ => null,
    };

    internal static Command LoggedExample(string kind, string signal, string argsJson = "{}")
        => Sends(new GalleryShowcaseCommand(kind, signal, argsJson));
}
