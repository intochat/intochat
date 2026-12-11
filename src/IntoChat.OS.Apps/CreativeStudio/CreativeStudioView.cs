using DigitalBrain.UI;
using IntoChat.CreativeStudio.Screens;
using IntoChat.OS.Apps;
using IntoChat.OS.Modules.Apps;
using IntoChat.OS.Modules.ArtCraft;
using IntoChat.OS.UI;
using static IntoChat.OS.UI.Kit;

namespace IntoChat.CreativeStudio;

internal sealed record CreativeStudioChildren(
    Func<string, ComboBoxProps, Node> ComboBox);

internal sealed record CreativeStudioCategoryGroup(
    string Id,
    string Title,
    string Subtitle,
    string[] StudioIds);

internal static class CreativeStudioView
{
    public const string StudioPickerKey = "studio-picker";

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

    public static Node Render(CreativeStudioAppState state, CreativeStudioChildren? children = null)
    {
        ArgumentNullException.ThrowIfNull(state);
        var descriptor = ArtCraftCatalog.Get(state.ActiveStudioId);
        var mode = CreativeStudioModes.Normalize(state.ExecutionMode);

        if (mode == CreativeStudioModes.WasmUiMode)
        {
            return string.Equals(descriptor.Id, ArtCraftCatalog.HubId, StringComparison.OrdinalIgnoreCase)
                ? RenderNativeHub(state)
                : RenderFocusedWasmStudio(state, descriptor, mode, children);
        }

        return RenderMcpStudio(state, descriptor, mode);
    }

    private static Node RenderNativeHub(CreativeStudioAppState state)
    {
        var query = (state.SearchQuery ?? string.Empty).Trim();
        var directorPrompt = $"@creative-director Help plan our creative workflow on {state.ActiveDocument}";

        var topBar = HStack(Space.Sm)[
            Heading("Creative Studio", level: 4),
            SearchField("Filter 16 craft studios or extensions…")
                .Key("hub-search")
                .NoLabel()
                .Value(state.SearchQuery)
                .SendsOnChange(new CreativeStudioSearch()),
            MutedText(state.ActiveDocument).Tabular(),
            FlexSpacer(),
            GhostButton("Agent Canvas", Icons.Sliders)
                .Key("mode-mcp")
                .Small()
                .Sends(new CreativeStudioSwitchMode(CreativeStudioModes.McpMode)),
            GhostButton("Ask @creative-director ↗", Icons.Sparkles)
                .Key("ask-director")
                .Small()
                .WithIntent(IntentKind.OpenWindow, AppSignals.OpenApp("ino", directorPrompt).Arg)
        ];

        var sections = new List<Node>();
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
            sections.Add(VStack(Space.Sm)[
                SectionHeader(group.Title, group.Subtitle),
                Grid(4, Space.Sm, [.. matchedStudios.Select(RenderHubStudioTile)])
            ]);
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

        var body = VStack(Space.Lg, [.. sections]);

        return AppShell(
            "creative-studio-shell",
            sidebar: null,
            body: body,
            toolbar: topBar,
            inspector: null,
            automationName: "Creative Studio Hub",
            paneToggles: false);
    }

    private static Node RenderHubStudioTile(ArtCraftAppDescriptor studio)
    {
        var formats = FormatExtensionsSummary(studio.SupportedExtensions);
        return Card(studio.Title, studio.Subtitle)
            .Style(OsMixStyles.Card())
            .Footer(HStack(Space.Xs)[
                MutedText(formats).Tabular(),
                FlexSpacer(),
                GhostButton($"Open {studio.Title}", "arrow-right")
                    .Key($"studio-{studio.Id}")
                    .Small()
                    .Sends(new CreativeStudioSwitchStudio(studio.Id))
            ]);
    }

    private static Node RenderFocusedWasmStudio(
        CreativeStudioAppState state,
        ArtCraftAppDescriptor descriptor,
        string mode,
        CreativeStudioChildren? children)
    {
        var directorPrompt = $"@creative-director Review {descriptor.Title} work on {state.ActiveDocument}";
        var pickerProps = BuildStudioComboProps(descriptor.Id);

        var slimBar = HStack(Space.Sm)[
            GhostButton("Studios", "grid")
                .Key("studio-artcraft")
                .Small()
                .Sends(new CreativeStudioSwitchStudio(ArtCraftCatalog.HubId)),
            children?.ComboBox(StudioPickerKey, pickerProps),
            MutedText(state.ActiveDocument).Tabular(),
            FlexSpacer(),
            state.BundleStatus == WasmBundleStatus.OnDemand
                ? Button("Download Bundle", "download")
                    .Key("ensure-bundle")
                    .Small()
                    .Sends(new CreativeStudioEnsureBundle(descriptor.Id))
                    .ToNode()
                : null,
            GhostButton("Agent Canvas", "sliders")
                .Key("mode-mcp")
                .Small()
                .Sends(new CreativeStudioSwitchMode(CreativeStudioModes.McpMode)),
            GhostButton("Ask @director ↗", Icons.Sparkles)
                .Key("ask-director")
                .Small()
                .WithIntent(IntentKind.OpenWindow, AppSignals.OpenApp("ino", directorPrompt).Arg)
        ];

        var browser = WebBrowser(
            CreativeStudioModes.ResolveEmbeddedWebUrl(descriptor, state.WebUrl),
            $"{descriptor.Title} WASM Studio",
            $"creative-studio-{descriptor.Id}-wasm",
            height: 920,
            executionMode: mode,
            automationName: $"{descriptor.Title} WASM Studio",
            chrome: "frameless");

        return AppShell(
            "creative-studio-shell",
            sidebar: null,
            body: browser,
            toolbar: slimBar,
            inspector: null,
            automationName: $"Creative Studio · {descriptor.Title}",
            edgeToEdge: true,
            paneToggles: false);
    }

    private static Node RenderMcpStudio(
        CreativeStudioAppState state,
        ArtCraftAppDescriptor descriptor,
        string mode)
    {
        var hidden = (state.HiddenLayerIndices ?? []).ToHashSet();
        var layers = state.LayersOrTracks is { Length: > 0 } ? state.LayersOrTracks : descriptor.DefaultLayersOrTracks;
        var history = state.History ?? [];
        var directorPrompt = $"@creative-director Review {descriptor.Title} canvas on {state.ActiveDocument}";

        var toolbar = HStack(Space.Sm)[
            Heading(descriptor.Title, level: 4),
            MutedText($"{state.ActiveDocument} -> {state.OutputDocument}").Tabular(),
            MutedText(CreativeStudioModes.FormatModeLabel(descriptor, mode)),
            FlexSpacer(),
            state.BundleStatus == WasmBundleStatus.OnDemand
                ? Button("Download Bundle", "download")
                    .Key("ensure-bundle")
                    .Small()
                    .Sends(new CreativeStudioEnsureBundle(descriptor.Id))
                    .ToNode()
                : null,
            GhostButton("Switch to Studio UI", "monitor")
                .Key("mode-wasm-ui")
                .Small()
                .Sends(new CreativeStudioSwitchMode(CreativeStudioModes.WasmUiMode)),
            GhostButton("Ask @director ↗", Icons.Sparkles)
                .Key("ask-director")
                .Small()
                .WithIntent(IntentKind.OpenWindow, AppSignals.OpenApp("ino", directorPrompt).Arg)
        ];

        var sidebarItems = new List<Node>
        {
            NavItem(
                $"switch-studio-{ArtCraftCatalog.HubId}",
                "Creative Hub",
                "grid",
                "switch-studio",
                selected: string.Equals(descriptor.Id, ArtCraftCatalog.HubId, StringComparison.OrdinalIgnoreCase),
                command: Sends(new CreativeStudioSwitchStudio(ArtCraftCatalog.HubId))),
        };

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

        var sidebar = VStack(Space.Xs, [.. sidebarItems]);
        var body = BuildMcpCanvasBody(descriptor, state, layers, history, mode);

        return AppShell(
            "creative-studio-shell",
            sidebar: sidebar,
            body: body,
            toolbar: toolbar,
            inspector: null,
            automationName: $"Creative Studio · {descriptor.Title}");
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
            "photocraft" => Toolbar(
                SectionHeader("PhotoCraft Presets"),
                (state.ActivePreset == "warm" ? PrimaryButton("Warm Cinema") : Button("Warm Cinema")).Key("preset-warm").Small().Sends(new CreativeStudioApplyPreset("warm", descriptor.Id, state.ActiveDocument, mode)),
                (state.ActivePreset == "vivid" ? PrimaryButton("Vivid Pop") : Button("Vivid Pop")).Key("preset-vivid").Small().Sends(new CreativeStudioApplyPreset("vivid", descriptor.Id, state.ActiveDocument, mode)),
                (state.ActivePreset == "monochrome" ? PrimaryButton("Monochrome") : Button("Monochrome")).Key("preset-mono").Small().Sends(new CreativeStudioApplyPreset("monochrome", descriptor.Id, state.ActiveDocument, mode)),
                (state.ActivePreset == "gradient" ? PrimaryButton("Gradient Canvas") : Button("Gradient Canvas")).Key("preset-gradient").Small().Sends(new CreativeStudioApplyPreset("gradient", descriptor.Id, state.ActiveDocument, mode)),
                PrimaryButton("Remove Background", "wand-sparkles").Key("preset-cutout").Small().Sends(new CreativeStudioApplyPreset("cutout", descriptor.Id, state.ActiveDocument, mode))),
            "filmcraft" => Toolbar(
                SectionHeader("FilmCraft Timeline"),
                Button("Razor Split", "scissors").Key("tool-razor").Small().Sends(new CreativeStudioRunCommand("timeline.razor", null, descriptor.Id, state.ActiveDocument, mode)),
                Button("Ripple Trim (-24f)").Key("tool-trim").Small().Sends(new CreativeStudioRunCommand("timeline.rippleTrim", null, descriptor.Id, state.ActiveDocument, mode)),
                Button("Lumetri Grade").Key("tool-lumetri").Small().Sends(new CreativeStudioRunCommand("color.lumetri.auto", null, descriptor.Id, state.ActiveDocument, mode)),
                PrimaryButton("Export MP4", "film").Key("export-mp4").Small().Sends(new CreativeStudioRunCommand("sequence.exportMp4", null, descriptor.Id, state.ActiveDocument, mode))),
            _ => Toolbar(
                SectionHeader($"{descriptor.Title} Actions"),
                PrimaryButton(descriptor.DefaultCommandTitle, "play").Key("studio-primary-action").Small().Sends(
                    new CreativeStudioRunCommand(descriptor.DefaultCommandId, descriptor.DefaultParametersJson, descriptor.Id, state.ActiveDocument, mode))),
        };

        return VStack(Space.Md)[
            HStack(Space.Sm)[
                MutedText(descriptor.Subtitle),
                FlexSpacer(),
                MutedText(state.Status)
            ],
            studioTools,
            !string.IsNullOrWhiteSpace(state.PreviewDataUrl)
                ? Image(state.PreviewDataUrl, $"{descriptor.Title} Preview ({state.ActiveDocument} -> {state.OutputDocument})", height: 320)
                : Empty(
                    $"{descriptor.Title} Agent Canvas",
                    $"Ready on {state.ActiveDocument} -> {state.OutputDocument} ({CreativeStudioModes.FormatModeLabel(descriptor, mode)}). Run a quick action above or switch to Studio UI for interactive editing."),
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
                : null
        ];
    }

    private static ComboBoxProps BuildStudioComboProps(string activeStudioId)
    {
        var options = ArtCraftCatalog.All
            .Select(static s => new ComboBoxOption(s.Id, s.Title))
            .ToArray();

        return new ComboBoxProps(
            string.Empty,
            options,
            IsEnabled: true,
            AutomationName: "Active Studio",
            SelectedId: activeStudioId);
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
}
