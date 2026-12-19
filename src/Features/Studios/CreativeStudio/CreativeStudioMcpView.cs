using DigitalBrain.UI;
using IntoChat.CreativeStudio.Screens;
using IntoChat.Features.Studios.Shared;
using IntoChat.OS.Modules.Apps;
using IntoChat.OS.Modules.ArtCraft;
using IntoChat.OS.UI;
using static IntoChat.OS.UI.Kit;

namespace IntoChat.CreativeStudio;

internal static class CreativeStudioMcpView
{
    public static Node RenderMcpStudio(CreativeStudioAppState state, ArtCraftAppDescriptor descriptor, string mode, bool standaloneStudioWindow = false)
    {
        var layers = state.LayersOrTracks is { Length: > 0 } ? state.LayersOrTracks : descriptor.DefaultLayersOrTracks;
        var toolbar = BuildMcpToolbar(state, descriptor, mode);
        var sidebar = BuildMcpSidebar(state, descriptor, layers, standaloneStudioWindow);
        var body = BuildMcpCanvasBody(descriptor, state, layers, state.History ?? [], mode);

        return AppShell(
            standaloneStudioWindow ? $"studio-{descriptor.Id}-shell" : "creative-studio-shell",
            sidebar: sidebar,
            body: body,
            toolbar: toolbar,
            inspector: null,
            automationName: standaloneStudioWindow ? descriptor.Title : $"Creative Studio · {descriptor.Title}");
    }

    private static Node BuildMcpToolbar(CreativeStudioAppState state, ArtCraftAppDescriptor descriptor, string mode)
    {
        var directorPrompt = $"@creative-director Review {descriptor.Title} canvas on {state.ActiveDocument}";
        var actions = new List<Node>();
        if (state.BundleStatus == WasmBundleStatus.OnDemand)
        {
            actions.Add(Button("Download Bundle", "download").Key("ensure-bundle").Small().Sends(new CreativeStudioEnsureBundle(descriptor.Id)).ToNode());
        }
        actions.Add(GhostButton("Switch to Studio UI", "monitor").Key("mode-wasm-ui").Small().Sends(new CreativeStudioSwitchMode(CreativeStudioModes.WasmUiMode)).ToNode());
        actions.Add(GhostButton("Ask @director ↗", Icons.Sparkles).Key("ask-director").Small().WithIntent(IntentKind.OpenWindow, StudioWindowIntent.OpenApp("ino", directorPrompt).Arg).ToNode());

        return AdaptiveToolbar(descriptor.Title, subtitle: $"{state.ActiveDocument} -> {state.OutputDocument} · {CreativeStudioModes.FormatModeLabel(descriptor, mode)}", actions: actions, maxVisibleActions: 3, automationName: $"{descriptor.Title} MCP toolbar");
    }

    private static Node? BuildMcpSidebar(CreativeStudioAppState state, ArtCraftAppDescriptor descriptor, string[] layers, bool standaloneStudioWindow)
    {
        var items = new List<Node>();
        if (!standaloneStudioWindow)
        {
            items.Add(NavItem($"switch-studio-{ArtCraftCatalog.HubId}", "All Studios", "grid", "switch-studio", selected: string.Equals(descriptor.Id, ArtCraftCatalog.HubId, StringComparison.OrdinalIgnoreCase), command: Sends(new CreativeStudioSwitchStudio(ArtCraftCatalog.HubId))));
            foreach (var group in CreativeStudioView.CraftCategories)
            {
                items.Add(SectionHeader(group.Title));
                foreach (var studioId in group.StudioIds)
                {
                    var s = ArtCraftCatalog.Get(studioId);
                    items.Add(NavItem($"switch-studio-{s.Id}", s.Title, s.Icon, "switch-studio", selected: string.Equals(s.Id, descriptor.Id, StringComparison.OrdinalIgnoreCase), command: Sends(new CreativeStudioSwitchStudio(s.Id))));
                }
            }
        }
        else
        {
            items.Add(NavItem("open-artcraft-hub", "ArtCraft Suite Hub ↗", "grid", "open-hub", selected: false, command: null));
        }

        AppendLayerSidebarItems(items, state, layers);
        return items.Count > 0 ? new Column([.. items]) { Gap = Space.Xs, Padding = Space.Sm } : null;
    }

    private static void AppendLayerSidebarItems(List<Node> items, CreativeStudioAppState state, string[] layers)
    {
        if (layers.Length == 0) { return; }
        var hidden = (state.HiddenLayerIndices ?? []).ToHashSet();
        items.Add(SectionHeader("Layers & Tracks", $"{layers.Length} item(s)"));
        for (var idx = 0; idx < layers.Length; idx++)
        {
            var layer = layers[idx];
            var cleanLayer = layer.StartsWith("[Hidden] ", StringComparison.Ordinal) ? layer["[Hidden] ".Length..] : layer;
            var shortLabel = cleanLayer.Length > 28 ? cleanLayer[..25] + "…" : cleanLayer;
            var isHidden = hidden.Contains(idx);
            items.Add(NavItem($"toggle-layer-{idx}", shortLabel, isHidden ? "eye-off" : "eye", "toggle-layer", selected: !isHidden, badge: isHidden ? "Off" : null, command: Sends(new CreativeStudioToggleLayer(idx)), automationName: isHidden ? $"Show {cleanLayer}" : $"Hide {cleanLayer}"));
        }
    }

    private static Node BuildMcpCanvasBody(ArtCraftAppDescriptor descriptor, CreativeStudioAppState state, string[] layers, CreativeStudioHistoryEntry[] history, string mode)
    {
        var studioTools = BuildStudioToolsCard(descriptor, state, mode);
        var previewNode = !string.IsNullOrWhiteSpace(state.PreviewDataUrl)
            ? Image(state.PreviewDataUrl, $"{descriptor.Title} Preview ({state.ActiveDocument} -> {state.OutputDocument})", height: 320)
            : Card($"{descriptor.Title} Agent Canvas", $"Ready on {state.ActiveDocument} -> {state.OutputDocument}").Style(OsMixStyles.Card())[
                HStack(Space.Md)[
                    Lottie(MotionAssets.LoadingOrbit, width: 40, height: 40, loop: state.IsLoadingBundle, autoplay: state.IsLoadingBundle, fallbackIcon: Icons.Sparkles, automationName: $"{descriptor.Title} canvas status"),
                    Empty($"{descriptor.Title} Agent Canvas", $"Ready on {state.ActiveDocument} -> {state.OutputDocument} ({CreativeStudioModes.FormatModeLabel(descriptor, mode)}). Run a quick action above or switch to Studio UI for interactive editing.")
                ]
            ].ToNode();

        var bodyStack = VStack(
            Space.Md,
            HStack(Space.Sm, [MutedText(descriptor.Subtitle).ToNode(), .. RenderToolsetBadges(descriptor), FlexSpacer(), MutedText(state.Status).ToNode()]),
            !string.IsNullOrWhiteSpace(state.LastError)
                ? ErrorBoundaryCard($"{descriptor.Title} error", state.LastError!, retryLabel: "Retry", retryCommand: Sends(new CreativeStudioRunCommand(descriptor.DefaultCommandId, descriptor.DefaultParametersJson, descriptor.Id, state.ActiveDocument, mode)))
                : null,
            studioTools,
            previewNode,
            layers.Length > 0 ? Table("Layers & Timeline Tracks", ["#", "Layer / Track"], [.. layers.Select((item, idx) => (IReadOnlyList<string>)[$"{idx + 1}", item])]) : null,
            history.Length > 0 ? Table($"Edit History ({history.Length}/10)", ["Step", "Studio", "Operation", "Output"], [.. history.Select(h => (IReadOnlyList<string>)[h.Id, h.StudioId, h.Title, h.OutputDocument])]) : null);

        return (Column)bodyStack.ToNode() with { Padding = Space.Lg };
    }

    private static Node BuildStudioToolsCard(ArtCraftAppDescriptor descriptor, CreativeStudioAppState state, string mode)
        => descriptor.Id switch
        {
            "photocraft" => Card("PhotoCraft Presets", "Instant color grading and background cutout")[
                OverflowSafeActionRow([
                    (state.ActivePreset == "warm" ? PrimaryButton("Warm Cinema") : Button("Warm Cinema")).Key("preset-warm").Small().Sends(new CreativeStudioApplyPreset("warm", descriptor.Id, state.ActiveDocument, mode)).ToNode(),
                    (state.ActivePreset == "vivid" ? PrimaryButton("Vivid Pop") : Button("Vivid Pop")).Key("preset-vivid").Small().Sends(new CreativeStudioApplyPreset("vivid", descriptor.Id, state.ActiveDocument, mode)).ToNode(),
                    (state.ActivePreset == "monochrome" ? PrimaryButton("Monochrome") : Button("Monochrome")).Key("preset-mono").Small().Sends(new CreativeStudioApplyPreset("monochrome", descriptor.Id, state.ActiveDocument, mode)).ToNode(),
                    (state.ActivePreset == "gradient" ? PrimaryButton("Gradient Canvas") : Button("Gradient Canvas")).Key("preset-gradient").Small().Sends(new CreativeStudioApplyPreset("gradient", descriptor.Id, state.ActiveDocument, mode)).ToNode(),
                    PrimaryButton("Remove Background", "wand-sparkles").Key("preset-cutout").Small().Sends(new CreativeStudioApplyPreset("cutout", descriptor.Id, state.ActiveDocument, mode)).ToNode(),
                ], maxVisible: 5, automationName: "PhotoCraft preset actions")
            ].ToNode(),
            "filmcraft" => Card("FilmCraft Timeline", "Non-linear edit & Lumetri mastering actions")[
                OverflowSafeActionRow([
                    Button("Razor Split", "scissors").Key("tool-razor").Small().Sends(new CreativeStudioRunCommand("timeline.razor", null, descriptor.Id, state.ActiveDocument, mode)).ToNode(),
                    Button("Ripple Trim (-24f)").Key("tool-trim").Small().Sends(new CreativeStudioRunCommand("timeline.rippleTrim", null, descriptor.Id, state.ActiveDocument, mode)).ToNode(),
                    Button("Lumetri Grade").Key("tool-lumetri").Small().Sends(new CreativeStudioRunCommand("color.lumetri.auto", null, descriptor.Id, state.ActiveDocument, mode)).ToNode(),
                    PrimaryButton("Export MP4", "film").Key("export-mp4").Small().Sends(new CreativeStudioRunCommand("sequence.exportMp4", null, descriptor.Id, state.ActiveDocument, mode)).ToNode(),
                ], maxVisible: 4, automationName: "FilmCraft timeline actions")
            ].ToNode(),
            _ => Card($"{descriptor.Title} Actions", descriptor.DefaultCommandTitle)[
                OverflowSafeActionRow([
                    PrimaryButton(descriptor.DefaultCommandTitle, "play").Key("studio-primary-action").Small().Sends(new CreativeStudioRunCommand(descriptor.DefaultCommandId, descriptor.DefaultParametersJson, descriptor.Id, state.ActiveDocument, mode)).ToNode(),
                ], maxVisible: 2, automationName: $"{descriptor.Title} actions")
            ].ToNode(),
        };

    private static IReadOnlyList<Node> RenderToolsetBadges(ArtCraftAppDescriptor descriptor)
    {
        var badges = new List<Node>();
        if (descriptor.Capabilities.HasFlag(ArtCraftCapabilities.WasmUi)) { badges.Add(new TagPill("WASM UI", "accent", "monitor")); }
        if (descriptor.Capabilities.HasFlag(ArtCraftCapabilities.McpServer)) { badges.Add(new TagPill("MCP", "done", "cpu")); }
        if (descriptor.Capabilities.HasFlag(ArtCraftCapabilities.NativeCli)) { badges.Add(new TagPill("Native Engine", "neutral", "layers")); }
        return badges;
    }
}
