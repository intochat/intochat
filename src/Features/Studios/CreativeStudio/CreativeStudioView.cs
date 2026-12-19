using DigitalBrain.UI;
using IntoChat.CreativeStudio.Screens;
using IntoChat.Features.Studios.Shared;
using IntoChat.OS.Modules.ArtCraft;
using IntoChat.OS.Modules.UI.Controls;
using IntoChat.OS.UI;
using static IntoChat.OS.UI.Kit;

namespace IntoChat.CreativeStudio;

internal sealed record CreativeStudioCategoryGroup(string Id, string Title, string Subtitle, string[] StudioIds);

internal static class CreativeStudioView
{
    public static readonly IReadOnlyList<CreativeStudioCategoryGroup> CraftCategories =
    [
        new("photo-raster", "Photo & Raster", "Layered photo editing, RAW grading, and procedural PBR textures", ["photocraft", "lightcraft", "texturecraft", "materialcraft"]),
        new("video-audio", "Video & Audio", "Non-linear editing, motion compositing, and multi-track audio mastering", ["filmcraft", "effectcraft", "soundcraft"]),
        new("vector-layout-ui", "Vector, Layout & UI", "Bézier illustration, UI design systems, editorial spreads, and slide decks", ["vectorcraft", "figcraft", "designcraft", "deckcraft"]),
        new("3d-cad-documents", "3D, CAD & Documents", "Polygonal 3D scenes, parametric CAD solids, PDFs, docs, and spreadsheets", ["solidcraft", "cadcraft", "pdfcraft", "wordcraft", "gridcraft"]),
    ];

    public static Node Render(CreativeStudioAppState state, ScreenControlKit? controls = null)
    {
        ArgumentNullException.ThrowIfNull(state);
        var descriptor = ArtCraftCatalog.Get(state.ActiveStudioId);
        var mode = CreativeStudioModes.Normalize(state.ExecutionMode);
        if (mode == CreativeStudioModes.WasmUiMode)
        {
            return string.Equals(descriptor.Id, ArtCraftCatalog.HubId, StringComparison.OrdinalIgnoreCase)
                ? RenderNativeHub(state, controls)
                : RenderFramelessWasmStudio(state, descriptor, mode);
        }
        return CreativeStudioMcpView.RenderMcpStudio(state, descriptor, mode);
    }

    public static Node RenderNativeHub(CreativeStudioAppState state, ScreenControlKit? controls = null, string title = "ArtCraft")
    {
        ArgumentNullException.ThrowIfNull(state);
        var query = (state.SearchQuery ?? string.Empty).Trim();
        var searchNode = BuildHubSearchNode(state, controls);
        var headerActions = BuildHubHeaderActions(state, title);
        var (sections, totalMatched) = BuildHubSections(state, query);

        if (totalMatched == 0)
        {
            sections.Add(Empty("No matching craft studios", $"No studio title, capability, or file extension matched \"{query}\".",
                GhostButton("Clear filter", "x").Key("hub-clear-search").Small().Sends(new CreativeStudioSearch(string.Empty)).ToButton()));
        }

        var hubToolbar = AdaptiveToolbar("All 16 Studios", subtitle: state.ActiveDocument,
            actions: [StatusPill(StatusKind.Done, "Independent OS Windows"), StatusPill(StatusKind.Idle, "WASM + MCP")],
            maxVisibleActions: 2, automationName: $"{title} Hub toolbar");

        var page = WorkbenchPage(key: "creative-studio-hub-page", title: title,
            subtitle: "16 craft applications — launch any studio in its own independent frameless OS window.",
            headerActions: headerActions, toolbar: VStack(Space.Sm)[hubToolbar, searchNode], stage: VStack(Space.Lg, [.. sections]));

        return AppShell("creative-studio-shell", sidebar: null, body: page, toolbar: null, inspector: null, automationName: $"{title} Hub", paneToggles: false);
    }

    public static Node RenderHubStudioTile(ArtCraftAppDescriptor studio)
    {
        ArgumentNullException.ThrowIfNull(studio);
        var formats = FormatExtensionsSummary(studio.SupportedExtensions);
        return new DigitalBrain.UI.Card(studio.Title, studio.Subtitle, [HStack(Space.Sm, new TagPill(formats, "neutral", studio.Icon)).ToNode()],
            Footer: PrimaryButton($"Open {studio.Title}", "external-link").Key($"studio-{studio.Id}").Small().AutomationName($"Open {studio.Title}")
                .WithIntent(IntentKind.OpenWindow, $"os://window/open?app={studio.Id}").ToNode())
        { Style = OsMixStyles.Card().Build() };
    }

    public static Node RenderFramelessWasmStudio(CreativeStudioAppState state, ArtCraftAppDescriptor descriptor, string mode)
    {
        ArgumentNullException.ThrowIfNull(state);
        ArgumentNullException.ThrowIfNull(descriptor);
        var safeWebUrl = CreativeStudioRuntime.BuildDocumentAwareWebUrl(descriptor, state.WebUrl, state.ActiveDocument);
        var browser = WebBrowser(safeWebUrl, $"{descriptor.Title} WASM Studio", $"studio-{descriptor.Id}-wasm", height: 920, executionMode: mode, automationName: $"{descriptor.Title} WASM Studio", chrome: "frameless");

        Node body = !string.IsNullOrWhiteSpace(state.LastError)
            ? VStack(Space.Sm)[
                ErrorBoundaryCard($"{descriptor.Title} bundle warning", state.LastError!, detail: $"Resolved URL: {safeWebUrl}", retryLabel: "Retry", retryCommand: Sends(new CreativeStudioEnsureBundle(descriptor.Id))),
                browser
            ]
            : browser;

        return AppShell($"studio-{descriptor.Id}-shell", sidebar: null, body: body, toolbar: null, inspector: null, automationName: descriptor.Title, edgeToEdge: string.IsNullOrWhiteSpace(state.LastError), paneToggles: false);
    }

    public static Node RenderMcpStudio(CreativeStudioAppState state, ArtCraftAppDescriptor descriptor, string mode, bool standaloneStudioWindow = false)
        => CreativeStudioMcpView.RenderMcpStudio(state, descriptor, mode, standaloneStudioWindow);

    private static Node BuildHubSearchNode(CreativeStudioAppState state, ScreenControlKit? controls)
        => controls is { } uiSearch
            ? uiSearch.SearchBox("hub-search", "Filter 16 craft studios or extensions…", value: state.SearchQuery, onSearch: Sends(new CreativeStudioSearch()))
            : SearchField("Filter 16 craft studios or extensions…").Key("hub-search").NoLabel().Value(state.SearchQuery).SendsOnChange(new CreativeStudioSearch());

    private static Node BuildHubHeaderActions(CreativeStudioAppState state, string title)
    {
        var directorPrompt = $"@creative-director Help plan our creative workflow on {state.ActiveDocument}";
        return OverflowSafeActionRow([
            GhostButton("Agent Canvas", Icons.Sliders).Key("mode-mcp").Small().Sends(new CreativeStudioSwitchMode(CreativeStudioModes.McpMode)).ToNode(),
            GhostButton("Ask @creative-director ↗", Icons.Sparkles).Key("ask-director").Small().WithIntent(IntentKind.OpenWindow, StudioWindowIntent.OpenApp("ino", directorPrompt).Arg).ToNode(),
        ], maxVisible: 2, alignment: "end", automationName: $"{title} actions");
    }

    private static (List<Node> Sections, int TotalMatched) BuildHubSections(CreativeStudioAppState state, string query)
    {
        var sections = new List<Node>();
        if (!string.IsNullOrWhiteSpace(state.LastError))
        {
            sections.Add(ErrorBoundaryCard("Studio bundle unavailable", state.LastError!, detail: $"Active studio: {state.ActiveStudioId} · Document: {state.ActiveDocument}", retryLabel: "Retry", retryCommand: Sends(new CreativeStudioEnsureBundle(state.ActiveStudioId))));
        }
        if (state.IsLoadingBundle)
        {
            sections.Add(Card("Preparing studio runtime", state.Status).Style(OsMixStyles.Card())[
                HStack(Space.Sm)[Lottie(MotionAssets.LoadingOrbit, width: 32, height: 32, fallbackIcon: Icons.LoaderCircle, automationName: "Loading studio"), MutedText("Downloading and verifying WASM studio bundle…")]
            ].ToNode());
        }

        var totalMatched = 0;
        foreach (var group in CraftCategories)
        {
            var matchedStudios = group.StudioIds.Select(ArtCraftCatalog.Get).Where(s => MatchesQuery(s, group.Title, query)).ToArray();
            if (matchedStudios.Length == 0) { continue; }
            totalMatched += matchedStudios.Length;
            sections.Add(SettingsSection(key: $"craft-group:{group.Id}", label: group.Title, description: group.Subtitle, flat: true, trailing: new TagPill($"{matchedStudios.Length}", "neutral"), children: [Grid(4, Space.Sm, [.. matchedStudios.Select(RenderHubStudioTile)])]));
        }
        return (sections, totalMatched);
    }

    private static bool MatchesQuery(ArtCraftAppDescriptor studio, string categoryTitle, string query)
        => string.IsNullOrWhiteSpace(query)
            || studio.Title.Contains(query, StringComparison.OrdinalIgnoreCase)
            || studio.Subtitle.Contains(query, StringComparison.OrdinalIgnoreCase)
            || studio.Id.Contains(query, StringComparison.OrdinalIgnoreCase)
            || categoryTitle.Contains(query, StringComparison.OrdinalIgnoreCase)
            || studio.SupportedExtensions.Any(ext => ext.Contains(query, StringComparison.OrdinalIgnoreCase));

    private static string FormatExtensionsSummary(string[] extensions)
    {
        if (extensions is not { Length: > 0 }) { return "—"; }
        const int maxShown = 4;
        return extensions.Length <= maxShown ? string.Join(" ", extensions) : $"{string.Join(" ", extensions.Take(maxShown))} +{extensions.Length - maxShown}";
    }
}
