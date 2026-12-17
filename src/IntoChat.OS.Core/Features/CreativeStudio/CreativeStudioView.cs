using DigitalBrain.UI;
using IntoChat.CreativeStudio.Screens;
using IntoChat.OS.Apps;
using IntoChat.OS.Modules.Apps;
using IntoChat.OS.Modules.ArtCraft;
using IntoChat.OS.Modules.UI.Controls;
using IntoChat.OS.UI;
using static IntoChat.OS.UI.Kit;

namespace IntoChat.CreativeStudio;

internal sealed record CreativeStudioCategoryGroup(
    string Id,
    string Title,
    string Subtitle,
    string[] StudioIds);

internal static class CreativeStudioView
{
    public static readonly IReadOnlyList<CreativeStudioCategoryGroup> CraftCategories =
    [
        new(
            "photo-raster",
            "Photo & Raster",
            "Layered photo editing, RAW grading, and procedural PBR textures",
            ["photocraft", "lightcraft", "texturecraft", "materialcraft"]),
        new(
            "video-audio",
            "Video & Audio",
            "Non-linear editing, motion compositing, and multi-track audio mastering",
            ["filmcraft", "effectcraft", "soundcraft"]),
        new(
            "vector-layout-ui",
            "Vector, Layout & UI",
            "Bézier illustration, UI design systems, editorial spreads, and slide decks",
            ["vectorcraft", "figcraft", "designcraft", "deckcraft"]),
        new(
            "3d-cad-documents",
            "3D, CAD & Documents",
            "Polygonal 3D scenes, parametric CAD solids, PDFs, docs, and spreadsheets",
            ["solidcraft", "cadcraft", "pdfcraft", "wordcraft", "gridcraft"]),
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

        return RenderMcpStudio(state, descriptor, mode);
    }

    public static Node RenderNativeHub(CreativeStudioAppState state, ScreenControlKit? controls = null, string title = "ArtCraft")
    {
        ArgumentNullException.ThrowIfNull(state);
        var query = (state.SearchQuery ?? string.Empty).Trim();
        var directorPrompt = $"@creative-director Help plan our creative workflow on {state.ActiveDocument}";

        Node searchNode = controls is { } uiSearch
            ? uiSearch.SearchBox("hub-search", "Filter 16 craft studios or extensions…", value: state.SearchQuery, onSearch: Sends(new CreativeStudioSearch()))
            : SearchField("Filter 16 craft studios or extensions…")
                .Key("hub-search")
                .NoLabel()
                .Value(state.SearchQuery)
                .SendsOnChange(new CreativeStudioSearch());

        var headerActions = OverflowSafeActionRow(
            [
                GhostButton("Agent Canvas", Icons.Sliders)
                    .Key("mode-mcp")
                    .Small()
                    .Sends(new CreativeStudioSwitchMode(CreativeStudioModes.McpMode))
                    .ToNode(),
                GhostButton("Ask @creative-director ↗", Icons.Sparkles)
                    .Key("ask-director")
                    .Small()
                    .WithIntent(IntentKind.OpenWindow, AppSignals.OpenApp("ino", directorPrompt).Arg)
                    .ToNode(),
            ],
            maxVisible: 2,
            alignment: "end",
            automationName: $"{title} actions");

        var sections = new List<Node>();
        if (!string.IsNullOrWhiteSpace(state.LastError))
        {
            sections.Add(ErrorBoundaryCard(
                "Studio bundle unavailable",
                state.LastError!,
                detail: $"Active studio: {state.ActiveStudioId} · Document: {state.ActiveDocument}",
                retryLabel: "Retry",
                retryCommand: Sends(new CreativeStudioEnsureBundle(state.ActiveStudioId))));
        }

        if (state.IsLoadingBundle)
        {
            sections.Add(Card("Preparing studio runtime", state.Status).Style(OsMixStyles.Card())[
                HStack(Space.Sm)[
                    Lottie(MotionAssets.LoadingOrbit, width: 32, height: 32, fallbackIcon: Icons.LoaderCircle, automationName: "Loading studio"),
                    MutedText("Downloading and verifying WASM studio bundle…")
                ]
            ].ToNode());
        }

        var totalMatched = 0;

        foreach (var group in CraftCategories)
        {
            var matchedStudios = group.StudioIds
                .Select(ArtCraftCatalog.Get)
                .Where(s => MatchesQuery(s, group.Title, query))
                .ToArray();

            if (matchedStudios.Length == 0)
            {
                continue;
            }

            totalMatched += matchedStudios.Length;
            sections.Add(SettingsSection(
                key: $"craft-group:{group.Id}",
                label: group.Title,
                description: group.Subtitle,
                flat: true,
                trailing: new TagPill($"{matchedStudios.Length}", "neutral"),
                children:
                [
                    Grid(4, Space.Sm, [.. matchedStudios.Select(RenderHubStudioTile)]),
                ]));
        }

        if (totalMatched == 0)
        {
            sections.Add(Empty(
                "No matching craft studios",
                $"No studio title, capability, or file extension matched \"{query}\".",
                GhostButton("Clear filter", "x")
                    .Key("hub-clear-search")
                    .Small()
                    .Sends(new CreativeStudioSearch(string.Empty))
                    .ToButton()));
        }

        var hubToolbar = AdaptiveToolbar(
            "All 16 Studios",
            subtitle: state.ActiveDocument,
            actions: [
                StatusPill(StatusKind.Done, "Independent OS Windows"),
                StatusPill(StatusKind.Idle, "WASM + MCP"),
            ],
            maxVisibleActions: 2,
            automationName: $"{title} Hub toolbar");

        var page = WorkbenchPage(
            key: "creative-studio-hub-page",
            title: title,
            subtitle: "16 craft applications — launch any studio in its own independent frameless OS window.",
            headerActions: headerActions,
            toolbar: VStack(Space.Sm)[hubToolbar, searchNode],
            stage: VStack(Space.Lg, [.. sections]));

        return AppShell(
            "creative-studio-shell",
            sidebar: null,
            body: page,
            toolbar: null,
            inspector: null,
            automationName: $"{title} Hub",
            paneToggles: false);
    }

    public static Node RenderHubStudioTile(ArtCraftAppDescriptor studio)
    {
        ArgumentNullException.ThrowIfNull(studio);
        var formats = FormatExtensionsSummary(studio.SupportedExtensions);
        var openUri = $"os://window/open?app={studio.Id}";

        return new DigitalBrain.UI.Card(
            studio.Title,
            studio.Subtitle,
            [
                HStack(Space.Sm, new TagPill(formats, "neutral", studio.Icon)).ToNode(),
            ],
            Footer: PrimaryButton($"Open {studio.Title}", "external-link")
                .Key($"studio-{studio.Id}")
                .Small()
                .AutomationName($"Open {studio.Title}")
                .WithIntent(IntentKind.OpenWindow, openUri)
                .ToNode())
        {
            Style = OsMixStyles.Card().Build(),
        };
    }

    public static Node RenderFramelessWasmStudio(
        CreativeStudioAppState state,
        ArtCraftAppDescriptor descriptor,
        string mode)
    {
        ArgumentNullException.ThrowIfNull(state);
        ArgumentNullException.ThrowIfNull(descriptor);

        var safeWebUrl = CreativeStudioRuntime.BuildDocumentAwareWebUrl(descriptor, state.WebUrl, state.ActiveDocument);
        var browser = WebBrowser(
            safeWebUrl,
            $"{descriptor.Title} WASM Studio",
            $"studio-{descriptor.Id}-wasm",
            height: 920,
            executionMode: mode,
            automationName: $"{descriptor.Title} WASM Studio",
            chrome: "frameless");

        Node body = !string.IsNullOrWhiteSpace(state.LastError)
            ? VStack(Space.Sm)[
                ErrorBoundaryCard(
                    $"{descriptor.Title} bundle warning",
                    state.LastError!,
                    detail: $"Resolved URL: {safeWebUrl}",
                    retryLabel: "Retry",
                    retryCommand: Sends(new CreativeStudioEnsureBundle(descriptor.Id))),
                browser
            ]
            : browser;

        return AppShell(
            $"studio-{descriptor.Id}-shell",
            sidebar: null,
            body: body,
            toolbar: null,
            inspector: null,
            automationName: descriptor.Title,
            edgeToEdge: string.IsNullOrWhiteSpace(state.LastError),
            paneToggles: false);
    }

    public static Node RenderMcpStudio(
        CreativeStudioAppState state,
        ArtCraftAppDescriptor descriptor,
        string mode,
        bool standaloneStudioWindow = false)
    {
        var hidden = (state.HiddenLayerIndices ?? []).ToHashSet();
        var layers = state.LayersOrTracks is { Length: > 0 } ? state.LayersOrTracks : descriptor.DefaultLayersOrTracks;
        var history = state.History ?? [];
        var directorPrompt = $"@creative-director Review {descriptor.Title} canvas on {state.ActiveDocument}";

        var mcpActions = new List<Node>();
        if (state.BundleStatus == WasmBundleStatus.OnDemand)
        {
            mcpActions.Add(
                Button("Download Bundle", "download")
                    .Key("ensure-bundle")
                    .Small()
                    .Sends(new CreativeStudioEnsureBundle(descriptor.Id))
                    .ToNode());
        }

        mcpActions.Add(
            GhostButton("Switch to Studio UI", "monitor")
                .Key("mode-wasm-ui")
                .Small()
                .Sends(new CreativeStudioSwitchMode(CreativeStudioModes.WasmUiMode))
                .ToNode());
        mcpActions.Add(
            GhostButton("Ask @director ↗", Icons.Sparkles)
                .Key("ask-director")
                .Small()
                .WithIntent(IntentKind.OpenWindow, AppSignals.OpenApp("ino", directorPrompt).Arg)
                .ToNode());

        var toolbar = AdaptiveToolbar(
            descriptor.Title,
            subtitle: $"{state.ActiveDocument} -> {state.OutputDocument} · {CreativeStudioModes.FormatModeLabel(descriptor, mode)}",
            actions: mcpActions,
            maxVisibleActions: 3,
            automationName: $"{descriptor.Title} MCP toolbar");

        var sidebarItems = new List<Node>();
        if (!standaloneStudioWindow)
        {
            sidebarItems.Add(NavItem(
                $"switch-studio-{ArtCraftCatalog.HubId}",
                "All Studios",
                "grid",
                "switch-studio",
                selected: string.Equals(descriptor.Id, ArtCraftCatalog.HubId, StringComparison.OrdinalIgnoreCase),
                command: Sends(new CreativeStudioSwitchStudio(ArtCraftCatalog.HubId))));

            foreach (var group in CraftCategories)
            {
                sidebarItems.Add(SectionHeader(group.Title));
                foreach (var studioId in group.StudioIds)
                {
                    var s = ArtCraftCatalog.Get(studioId);
                    sidebarItems.Add(NavItem(
                        $"switch-studio-{s.Id}",
                        s.Title,
                        s.Icon,
                        "switch-studio",
                        selected: string.Equals(s.Id, descriptor.Id, StringComparison.OrdinalIgnoreCase),
                        command: Sends(new CreativeStudioSwitchStudio(s.Id))));
                }
            }
        }
        else
        {
            sidebarItems.Add(NavItem(
                "open-artcraft-hub",
                "ArtCraft Suite Hub ↗",
                "grid",
                "open-hub",
                selected: false,
                command: null));
        }

        if (layers.Length > 0)
        {
            sidebarItems.Add(SectionHeader("Layers & Tracks", $"{layers.Length} item(s)"));
            for (var idx = 0; idx < layers.Length; idx++)
            {
                var layer = layers[idx];
                var cleanLayer = layer.StartsWith("[Hidden] ", StringComparison.Ordinal)
                    ? layer["[Hidden] ".Length..]
                    : layer;
                var shortLabel = cleanLayer.Length > 28 ? cleanLayer[..25] + "…" : cleanLayer;
                var isHidden = hidden.Contains(idx);

                sidebarItems.Add(NavItem(
                    $"toggle-layer-{idx}",
                    shortLabel,
                    isHidden ? "eye-off" : "eye",
                    "toggle-layer",
                    selected: !isHidden,
                    badge: isHidden ? "Off" : null,
                    command: Sends(new CreativeStudioToggleLayer(idx)),
                    automationName: isHidden ? $"Show {cleanLayer}" : $"Hide {cleanLayer}"));
            }
        }

        Node? sidebar = sidebarItems.Count > 0
            ? new Column([.. sidebarItems]) { Gap = Space.Xs, Padding = Space.Sm }
            : null;
        var body = BuildMcpCanvasBody(descriptor, state, layers, history, mode);

        return AppShell(
            standaloneStudioWindow ? $"studio-{descriptor.Id}-shell" : "creative-studio-shell",
            sidebar: sidebar,
            body: body,
            toolbar: toolbar,
            inspector: null,
            automationName: standaloneStudioWindow ? descriptor.Title : $"Creative Studio · {descriptor.Title}");
    }

    private static Node BuildMcpCanvasBody(
        ArtCraftAppDescriptor descriptor,
        CreativeStudioAppState state,
        string[] layers,
        CreativeStudioHistoryEntry[] history,
        string mode)
    {
        Node studioTools = descriptor.Id switch
        {
            "photocraft" => Card("PhotoCraft Presets", "Instant color grading and background cutout")[
                OverflowSafeActionRow(
                    [
                        (state.ActivePreset == "warm" ? PrimaryButton("Warm Cinema") : Button("Warm Cinema")).Key("preset-warm").Small().Sends(new CreativeStudioApplyPreset("warm", descriptor.Id, state.ActiveDocument, mode)).ToNode(),
                        (state.ActivePreset == "vivid" ? PrimaryButton("Vivid Pop") : Button("Vivid Pop")).Key("preset-vivid").Small().Sends(new CreativeStudioApplyPreset("vivid", descriptor.Id, state.ActiveDocument, mode)).ToNode(),
                        (state.ActivePreset == "monochrome" ? PrimaryButton("Monochrome") : Button("Monochrome")).Key("preset-mono").Small().Sends(new CreativeStudioApplyPreset("monochrome", descriptor.Id, state.ActiveDocument, mode)).ToNode(),
                        (state.ActivePreset == "gradient" ? PrimaryButton("Gradient Canvas") : Button("Gradient Canvas")).Key("preset-gradient").Small().Sends(new CreativeStudioApplyPreset("gradient", descriptor.Id, state.ActiveDocument, mode)).ToNode(),
                        PrimaryButton("Remove Background", "wand-sparkles").Key("preset-cutout").Small().Sends(new CreativeStudioApplyPreset("cutout", descriptor.Id, state.ActiveDocument, mode)).ToNode(),
                    ],
                    maxVisible: 5,
                    automationName: "PhotoCraft preset actions")
            ].ToNode(),
            "filmcraft" => Card("FilmCraft Timeline", "Non-linear edit & Lumetri mastering actions")[
                OverflowSafeActionRow(
                    [
                        Button("Razor Split", "scissors").Key("tool-razor").Small().Sends(new CreativeStudioRunCommand("timeline.razor", null, descriptor.Id, state.ActiveDocument, mode)).ToNode(),
                        Button("Ripple Trim (-24f)").Key("tool-trim").Small().Sends(new CreativeStudioRunCommand("timeline.rippleTrim", null, descriptor.Id, state.ActiveDocument, mode)).ToNode(),
                        Button("Lumetri Grade").Key("tool-lumetri").Small().Sends(new CreativeStudioRunCommand("color.lumetri.auto", null, descriptor.Id, state.ActiveDocument, mode)).ToNode(),
                        PrimaryButton("Export MP4", "film").Key("export-mp4").Small().Sends(new CreativeStudioRunCommand("sequence.exportMp4", null, descriptor.Id, state.ActiveDocument, mode)).ToNode(),
                    ],
                    maxVisible: 4,
                    automationName: "FilmCraft timeline actions")
            ].ToNode(),
            _ => Card($"{descriptor.Title} Actions", descriptor.DefaultCommandTitle)[
                OverflowSafeActionRow(
                    [
                        PrimaryButton(descriptor.DefaultCommandTitle, "play").Key("studio-primary-action").Small().Sends(
                            new CreativeStudioRunCommand(descriptor.DefaultCommandId, descriptor.DefaultParametersJson, descriptor.Id, state.ActiveDocument, mode)).ToNode(),
                    ],
                    maxVisible: 2,
                    automationName: $"{descriptor.Title} actions")
            ].ToNode(),
        };

        var bodyStack = VStack(
            Space.Md,
            HStack(Space.Sm, [
                MutedText(descriptor.Subtitle).ToNode(),
                .. RenderToolsetBadges(descriptor),
                FlexSpacer(),
                MutedText(state.Status).ToNode(),
            ]),
            !string.IsNullOrWhiteSpace(state.LastError)
                ? ErrorBoundaryCard(
                    $"{descriptor.Title} error",
                    state.LastError!,
                    retryLabel: "Retry",
                    retryCommand: Sends(new CreativeStudioRunCommand(descriptor.DefaultCommandId, descriptor.DefaultParametersJson, descriptor.Id, state.ActiveDocument, mode)))
                : null,
            studioTools,
            !string.IsNullOrWhiteSpace(state.PreviewDataUrl)
                ? Image(state.PreviewDataUrl, $"{descriptor.Title} Preview ({state.ActiveDocument} -> {state.OutputDocument})", height: 320)
                : Card($"{descriptor.Title} Agent Canvas", $"Ready on {state.ActiveDocument} -> {state.OutputDocument}").Style(OsMixStyles.Card())[
                    HStack(Space.Md)[
                        Lottie(MotionAssets.LoadingOrbit, width: 40, height: 40, loop: state.IsLoadingBundle, autoplay: state.IsLoadingBundle, fallbackIcon: Icons.Sparkles, automationName: $"{descriptor.Title} canvas status"),
                        Empty(
                            $"{descriptor.Title} Agent Canvas",
                            $"Ready on {state.ActiveDocument} -> {state.OutputDocument} ({CreativeStudioModes.FormatModeLabel(descriptor, mode)}). Run a quick action above or switch to Studio UI for interactive editing.")
                    ]
                ].ToNode(),
            layers.Length > 0
                ? Table(
                    "Layers & Timeline Tracks",
                    ["#", "Layer / Track"],
                    [.. layers.Select((item, idx) => (IReadOnlyList<string>)[$"{idx + 1}", item])])
                : null,
            history.Length > 0
                ? Table(
                    $"Edit History ({history.Length}/10)",
                    ["Step", "Studio", "Operation", "Output"],
                    [.. history.Select(h => (IReadOnlyList<string>)[h.Id, h.StudioId, h.Title, h.OutputDocument])])
                : null);

        return (Column)bodyStack.ToNode() with { Padding = Space.Lg };
    }

    private static bool MatchesQuery(ArtCraftAppDescriptor studio, string categoryTitle, string query)
    {
        if (string.IsNullOrWhiteSpace(query))
        {
            return true;
        }

        return studio.Title.Contains(query, StringComparison.OrdinalIgnoreCase)
            || studio.Subtitle.Contains(query, StringComparison.OrdinalIgnoreCase)
            || studio.Id.Contains(query, StringComparison.OrdinalIgnoreCase)
            || categoryTitle.Contains(query, StringComparison.OrdinalIgnoreCase)
            || studio.SupportedExtensions.Any(ext => ext.Contains(query, StringComparison.OrdinalIgnoreCase));
    }

    private static string FormatExtensionsSummary(string[] extensions)
    {
        if (extensions is not { Length: > 0 })
        {
            return "—";
        }

        const int maxShown = 4;
        if (extensions.Length <= maxShown)
        {
            return string.Join(" ", extensions);
        }

        return $"{string.Join(" ", extensions.Take(maxShown))} +{extensions.Length - maxShown}";
    }

    private static IReadOnlyList<Node> RenderToolsetBadges(ArtCraftAppDescriptor descriptor)
    {
        var badges = new List<Node>();
        if (descriptor.Capabilities.HasFlag(ArtCraftCapabilities.WasmUi))
        {
            badges.Add(new TagPill("WASM UI", "accent", "monitor"));
        }

        if (descriptor.Capabilities.HasFlag(ArtCraftCapabilities.McpServer))
        {
            badges.Add(new TagPill("MCP", "done", "cpu"));
        }

        if (descriptor.Capabilities.HasFlag(ArtCraftCapabilities.NativeCli))
        {
            badges.Add(new TagPill("Native Engine", "neutral", "layers"));
        }

        return badges;
    }
}
