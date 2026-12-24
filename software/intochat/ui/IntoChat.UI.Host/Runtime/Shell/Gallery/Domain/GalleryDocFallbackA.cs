using static IntoChat.UI.Kit;

namespace IntoChat.Apps.Gallery;

internal static class GalleryDocFallbackA
{
    internal static IReadOnlyList<Node>? TryPreview(string kind) => kind switch
    {
        "column" => [VStack(Space.Sm, new Card("Layer 1 — Sunk → Page → Card", "", [new Text("Vertical stack (`VStack(Space.Sm)`) spacing cards evenly on the window stage.") { Tone = "muted" }]), new Card("Layer 2 — Specular Top Edge", "", [new Text("Cards lift cleanly off `surfacePage` with a 1px top highlight.") { Tone = "muted" }]))],
        "row" => [HStack(Space.Sm, StatusPill(StatusKind.Done, "Synced"), StatusPill(StatusKind.Working, "Indexing"), StatusPill(StatusKind.NeedsYou, "Awaiting approval"))],
        "grid" => [Grid(3, Space.Md, new StatCardNode("m-neurons", "Active Neurons", "142", "+12%", BadgeTone.Accent, "cpu"), new StatCardNode("m-latency", "Turn Latency", "184 ms", "-22 ms", BadgeTone.Done, "zap"), new StatCardNode("m-studios", "ArtCraft Studios", "15 / 15", "Online", BadgeTone.Done, "palette"))],
        "splitPane" => [new SplitPane(new Card("Master Rail", "", [new Text("Leading navigation or filter pane (`240px`).") { Tone = "muted" }]), new Card("Detail Stage", "", [new Text("Primary workspace content expands to fill remaining width.")]), LeadingExtent: 220)],
        "surface" => [VStack(Space.Md, HStack(Space.Sm, StatusPill(StatusKind.Done, "FigCraft Connected"), new Spacer(0), Kit.Button("Inspect Tokens", LoggedExample("surface", "InspectTokens"), ButtonVariant.Ghost, "Sliders", small: true)), new CodeBlockNode("Sunk (#110F0B) -> Page (#17140F) -> Card (#211D17) -> Elevated (#2B261E)", "csharp", "Warm Ink & Paper Surface Ladder", MaxHeight: 140))],
        "divider" => [VStack(Space.Sm, new Text("Above the hairline section rule"), new Divider("SECTION BOUNDARY"), new Text("Below the labelled divider") { Tone = "muted" })],
        "spacer" => [HStack(Space.Sm, new Badge("Leading"), new Spacer(0), new Badge("Pushed to trailing edge via Spacer()", "accent"))],
        "collection" => [new Collection([new Entry("c-1", "FigCraft UI Kit", $"Mounted at {GalleryDocCatalog.FigCraftWorkspacePath}") { Trailing = "Tracked" }, new Entry("c-2", "VectorCraft Icons", "24x24 keylined SVG assets") { Trailing = "Ready" }])],
        "heading" => [VStack(Space.Sm, new Heading("Inter Display Headline", 2, " Crisp optical display typography for titles >= 17px."), new Heading("UPPERCASE EYEBROW GROUP HEADER", 4))],
        "text" => [VStack(Space.Xs, new Text("Primary body copy rendered in Inter 14px with warm high-contrast ink."), new Text("Secondary muted metadata line for supporting context and timestamps.") { Tone = "muted" })],
        "markdown" => [new Markdown("### Native Markdown Node\nSupports **strong emphasis**, inline `IntoChat.UI.Kit` code pills, and structured bullet lists:\n- **Zero raw CSS drift** across OS apps\n- **Tabular lining numerals** (`1,248.00 ms`)")],
        "badge" => [HStack(Space.Sm, new Badge("Default"), new Badge("Accent", "accent"), new Badge("Healthy", "done") { Word = true }, new Badge("Compiling", "working") { Word = true }, new Badge("Refused", "error") { Word = true })],
        "tagPill" => [HStack(Space.Sm, StatusPill(StatusKind.Done, "Verified"), StatusPill(StatusKind.Working, "Running"), StatusPill(StatusKind.NeedsYou, "Review"), StatusPill(StatusKind.Error, "Blocked"))],
        "keyCap" => [HStack(Space.Sm, new KeyCap("⌘K"), new KeyCap("⇧⌘P"), new KeyCap("Esc", Flat: true), new KeyCap("↵", Flat: true))],
        "field" => [VStack(Space.Md, (Field("Brain Endpoint", FieldKind.Text, "https://api.intochat.ai/v1") with { Value = "https://api.intochat.ai/v1" }).InlineSave("dirty").Sends(LoggedExample("field", "SaveEndpoint")), (Field("Synced Workspace", FieldKind.Text, GalleryDocCatalog.FigCraftWorkspacePath) with { Value = GalleryDocCatalog.FigCraftWorkspacePath }).InlineSave("saved").Sends(LoggedExample("field", "SaveWorkspace")))],
        "intent" => [HStack(Space.Sm, Kit.Button("Copy Design Path", new Intent(IntentKind.Copy, GalleryDocCatalog.FigCraftWorkspacePath), icon: "copy"), Kit.Button("Open FigCraft Studio", new Intent(IntentKind.OpenWindow, "os://window/open?app=figcraft&input=%2Fwork%2Fdesign%2Fintochat-ui-kit.figcraft"), ButtonVariant.Primary, "pen-tool"))],
        "progress" => [VStack(Space.Sm, new Progress("Extracting WASM Studio Bundle", 0.74), new Progress("Indexing Brain RelateDB Graph", 0.38))],
        "infoBar" => [new InfoBar("Design System Synced", $"intochat-ui-kit.figcraft is mounted in the Brain workspace at {GalleryDocCatalog.FigCraftWorkspacePath}.", "accent")],
        "toast" => [new Toast($"Saved to {GalleryDocCatalog.FigCraftWorkspacePath}")],
        "card" => [new Card("Elevated Warm Paper Card", "Lifted off surfacePage with a crisp 1px top specular highlight.", [HStack(Space.Sm, StatusPill(StatusKind.Done, "WCAG AA"), new Text("Zero muddy card-on-card blending") { Tone = "muted" })])],
        "dataTable" => [new DataTable("Surface Elevation Ladder", ["Tier", "Token", "Dark Hex", "Role"], [["0 · Sunk", "surfaceSunk", "#110F0B", "Docked sidebars & code wells"], ["1 · Page", "surfacePage", "#17140F", "OS window background canvas"], ["2 · Card", "surfaceCard", "#2A251E", "Cards & SettingsSections"], ["3 · Elevated", "surfaceElevated", "#332D25", "Menus, popovers & hover lift"]])],
        _ => null,
    };

    internal static Command LoggedExample(string kind, string signal, string argsJson = "{}")
        => Sends(new GalleryShowcaseCommand(kind, signal, argsJson));
}
