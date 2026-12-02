/*
# Creative Studio
Role: Default
Shipped: true
Operations: open, switch-studio, edit, run-command, apply-preset, toggle-layer, switch-mode, ensure-bundle

Unified on-demand studio multiplexing all 17 ArtCraft studios (ArtCraft, PhotoCraft, FilmCraft, VectorCraft,
LightCraft, EffectCraft, DesignCraft, PdfCraft, WordCraft, SoundCraft, DeckCraft, CADCraft, GridCraft,
FigCraft, TextureCraft, MaterialCraft, SolidCraft) without polluting the fresh Brain dock or launcher.
*/
using DigitalBrain;
using DigitalBrain.Capabilities.Http;
using DigitalBrain.Neurons;
using DigitalBrain.UI;
using IntoChat.CreativeStudio;
using IntoChat.OS.Host.Apps;
using IntoChat.OS.Modules.Apps;
using IntoChat.OS.UI;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using static IntoChat.OS.UI.Kit;

namespace IntoChat.CreativeStudio.Screens;

[Signal("creative-studio.open")]
public sealed record CreativeStudioOpen(string? StudioId = null, string? Document = null, string? Mode = null) : Signal;

[Signal("creative-studio.switch-studio")]
public sealed record CreativeStudioSwitchStudio(string? StudioId = null, string? Document = null) : Signal;

[Signal("creative-studio.edit")]
public sealed record CreativeStudioEdit(string? Prompt = null, string? StudioId = null, string? Document = null, string? Mode = null) : Signal;

[Signal("creative-studio.run-command")]
public sealed record CreativeStudioRunCommand(string? CommandId = null, string? ParametersJson = null, string? StudioId = null, string? Document = null, string? Mode = null) : Signal;

[Signal("creative-studio.apply-preset")]
public sealed record CreativeStudioApplyPreset(string? Preset = null, string? StudioId = null, string? Document = null, string? Mode = null) : Signal;

[Signal("creative-studio.toggle-layer")]
public sealed record CreativeStudioToggleLayer(int? LayerIndex = null, string? LayerName = null) : Signal;

[Signal("creative-studio.switch-mode")]
public sealed record CreativeStudioSwitchMode(string? Mode = null) : Signal;

[Signal("creative-studio.ensure-bundle")]
public sealed record CreativeStudioEnsureBundle(string? StudioId = null) : Signal;

[Neuron("app.creative-studio")]
[Screen("app.creative-studio", Title = "Creative Studio", Icon = "artcraft:artcraft", Category = "Studio", Launch = AppLaunch.Maximized)]
public sealed class CreativeStudioApp : AggregateScreen<CreativeStudioAppState>
{
    private readonly IEgress? _egress;

    public CreativeStudioApp() : this(null, null) { }

    [ActivatorUtilitiesConstructor]
    public CreativeStudioApp(ILogger<CreativeStudioApp>? logger = null, IEgress? egress = null)
    {
        _ = logger;
        _egress = egress;
    }

    public const string AppName = "creative-studio";

    public static AppBundle Bundle => AppBundle.FromScreen<CreativeStudioApp>(
        AppName,
        "1.0.0",
        description: "Unified on-demand Creative Studio multiplexing all 17 ArtCraft studios (PhotoCraft, FilmCraft, VectorCraft, DeckCraft, GridCraft, and more).",
        operations:
        [
            new("open", "Open Creative Studio on a workspace document or studio profile (auto-detects studio by file extension)."),
            new("switch-studio", "Switch the active studio across all 17 ArtCraft profiles on demand."),
            new("edit", "Edit the active studio document from natural language or command instructions."),
            new("run-command", "Execute a studio engine command ID on the active ArtCraft MCP server."),
            new("apply-preset", "Apply a PhotoCraft filter preset or FilmCraft grading/timeline preset."),
            new("toggle-layer", "Toggle visibility of a raster/adjustment layer or track by index or name."),
            new("switch-mode", "Switch between wasm-ui (studio web UI) and mcp (native studio canvas)."),
            new("ensure-bundle", "Inspect or download an on-demand studio WASM bundle over IEgress."),
        ],
        studio: true,
        toolbar:
        [
            new("open", Icon: "link", Label: "Open Studio"),
            new("switch-studio", Icon: "layers", Label: "Switch Studio"),
            new("run-command", Icon: "play", Label: "Run Command"),
        ]);

    public new CreativeStudioAppState State => base.State;
    public View Render() => PreviewView(State);
    public CreativeStudioDescriptor ActiveDescriptor => CreativeStudioCatalog.Get(State.ActiveStudioId);

    protected override async Task OnActivate(CancellationToken cancellationToken)
    {
        AppActivationScope.Notify(this);
        await base.OnActivate(cancellationToken);
        var preferredMode = await CreativeStudioBridge.ResolvePreferredModeAsync(Brain, Context);
        var descriptor = CreativeStudioCatalog.Get(State.ActiveStudioId);
        var resolvedUrl = CreativeStudioBridge.ResolveEmbeddedWebUrl(descriptor, State.WebUrl);
        if (!string.Equals(State.ExecutionMode, preferredMode, StringComparison.Ordinal)
            || !string.Equals(State.WebUrl, resolvedUrl, StringComparison.Ordinal))
        {
            await Show(State with
            {
                ExecutionMode = preferredMode,
                WebUrl = resolvedUrl,
                BundleStatus = descriptor.GetBundleStatus(),
                Status = $"{descriptor.Title} ({CreativeStudioBridge.FormatModeLabel(descriptor, preferredMode)}) · Active: {State.ActiveDocument}",
            });
        }
    }

    [On]
    public async Task Open(CreativeStudioOpen request)
    {
        ArgumentNullException.ThrowIfNull(request);
        var targetStudioId = CreativeStudioBridge.ResolveTargetStudioId(request.StudioId, request.Document, State.ActiveStudioId);
        var switched = !string.Equals(targetStudioId, State.ActiveStudioId, StringComparison.OrdinalIgnoreCase);
        var descriptor = CreativeStudioCatalog.Get(targetStudioId);
        var currentDoc = switched && string.IsNullOrWhiteSpace(request.Document)
            ? descriptor.DefaultDocument
            : State.ActiveDocument;

        var opened = await CreativeStudioBridge.OpenSessionAsync(
            Brain,
            Context,
            targetStudioId,
            request.Document,
            request.Mode,
            State.ExecutionMode,
            currentDoc);

        await Show(State with
        {
            ActiveStudioId = opened.StudioId,
            ExecutionMode = opened.Mode,
            ActiveDocument = opened.Document,
            OutputDocument = switched ? descriptor.DefaultOutputDocument : State.OutputDocument,
            LastCommandId = switched ? descriptor.DefaultCommandId : State.LastCommandId,
            LastCommandTitle = switched ? $"Ready · {descriptor.Title}" : State.LastCommandTitle,
            LayersOrTracks = switched ? descriptor.DefaultLayersOrTracks : State.LayersOrTracks,
            HiddenLayerIndices = switched ? [] : State.HiddenLayerIndices,
            ActivePreset = switched ? null : State.ActivePreset,
            WebUrl = opened.WebUrl,
            McpEndpointUri = opened.McpUri,
            BundleStatus = opened.BundleStatus,
            Status = opened.Status,
        });
    }

    [On]
    public Task SwitchStudio(CreativeStudioSwitchStudio request)
    {
        ArgumentNullException.ThrowIfNull(request);
        var targetId = CreativeStudioBridge.ResolveTargetStudioId(request.StudioId, request.Document, State.ActiveStudioId);
        var decision = State.SwitchStudio(targetId);
        if (decision.IsRefused)
        {
            return ApplyDecisionAsync(decision);
        }

        var next = decision.Next!;
        if (!string.IsNullOrWhiteSpace(request.Document))
        {
            next = next with
            {
                ActiveDocument = request.Document.Trim(),
                Status = $"{CreativeStudioCatalog.Get(next.ActiveStudioId).Title} opened {request.Document.Trim()}.",
            };
        }

        return Show(next);
    }

    [On]
    public async Task Edit(CreativeStudioEdit request)
    {
        ArgumentNullException.ThrowIfNull(request);
        var studioId = CreativeStudioBridge.ResolveTargetStudioId(request.StudioId, request.Document, State.ActiveStudioId);
        var descriptor = CreativeStudioCatalog.Get(studioId);
        var doc = string.IsNullOrWhiteSpace(request.Document)
            ? (string.Equals(studioId, State.ActiveStudioId, StringComparison.OrdinalIgnoreCase) ? State.ActiveDocument : descriptor.DefaultDocument)
            : request.Document.Trim();
        var mode = string.IsNullOrWhiteSpace(request.Mode) ? State.ExecutionMode : CreativeStudioModes.Normalize(request.Mode);
        var prompt = string.IsNullOrWhiteSpace(request.Prompt) ? descriptor.DefaultCommandId : request.Prompt.Trim();

        var outcome = await CreativeStudioBridge.ExecuteCommandAsync(Brain, Context, studioId, prompt, null, doc, mode);
        await Show(State.ApplyCommandOutcome(outcome));
    }

    [On]
    public async Task RunCommand(CreativeStudioRunCommand request)
    {
        ArgumentNullException.ThrowIfNull(request);
        var studioId = CreativeStudioBridge.ResolveTargetStudioId(request.StudioId, request.Document, State.ActiveStudioId);
        var descriptor = CreativeStudioCatalog.Get(studioId);
        var doc = string.IsNullOrWhiteSpace(request.Document)
            ? (string.Equals(studioId, State.ActiveStudioId, StringComparison.OrdinalIgnoreCase) ? State.ActiveDocument : descriptor.DefaultDocument)
            : request.Document.Trim();
        var mode = string.IsNullOrWhiteSpace(request.Mode) ? State.ExecutionMode : CreativeStudioModes.Normalize(request.Mode);
        var commandId = string.IsNullOrWhiteSpace(request.CommandId) ? descriptor.DefaultCommandId : request.CommandId.Trim();

        var outcome = await CreativeStudioBridge.ExecuteCommandAsync(Brain, Context, studioId, commandId, request.ParametersJson, doc, mode);
        await Show(State.ApplyCommandOutcome(outcome));
    }

    [On]
    public async Task ApplyPreset(CreativeStudioApplyPreset request)
    {
        ArgumentNullException.ThrowIfNull(request);
        var studioId = CreativeStudioBridge.ResolveTargetStudioId(request.StudioId, request.Document, State.ActiveStudioId);
        var preset = string.IsNullOrWhiteSpace(request.Preset) ? "warm" : request.Preset.Trim().ToLowerInvariant();
        var command = preset switch
        {
            "vivid" or "pop" => "preset.vivid",
            "mono" or "monochrome" or "grayscale" or "bw" => "image.adjustments.desaturate",
            "gradient" or "poster" => "layer.newFillLayer.gradient",
            "cutout" or "nobg" or "remove-background" => "layer.removeBackground",
            "levels" or "auto" => "adjust levels photo",
            "lumetri" or "grade" => "color.lumetri.auto",
            "razor" or "split" => "timeline.razor",
            "trim" or "ripple" => "timeline.rippleTrim",
            "export" or "mp4" => "sequence.exportMp4",
            _ => "preset.warm",
        };

        var descriptor = CreativeStudioCatalog.Get(studioId);
        var doc = string.IsNullOrWhiteSpace(request.Document)
            ? (string.Equals(studioId, State.ActiveStudioId, StringComparison.OrdinalIgnoreCase) ? State.ActiveDocument : descriptor.DefaultDocument)
            : request.Document.Trim();
        var mode = string.IsNullOrWhiteSpace(request.Mode) ? State.ExecutionMode : CreativeStudioModes.Normalize(request.Mode);

        var outcome = await CreativeStudioBridge.ExecuteCommandAsync(Brain, Context, studioId, command, null, doc, mode);
        await Show(State.ApplyCommandOutcome(outcome, preset));
    }

    [On]
    public Task ToggleLayer(CreativeStudioToggleLayer request)
    {
        ArgumentNullException.ThrowIfNull(request);
        var descriptor = ActiveDescriptor;
        var baseLayers = State.LayersOrTracks is { Length: > 0 } ? State.LayersOrTracks : descriptor.DefaultLayersOrTracks;
        var index = request.LayerIndex ?? 0;
        if (request.LayerIndex is null && !string.IsNullOrWhiteSpace(request.LayerName))
        {
            var found = Array.FindIndex(baseLayers, l => l.Contains(request.LayerName.Trim(), StringComparison.OrdinalIgnoreCase));
            if (found >= 0) { index = found; }
        }

        return ApplyDecisionAsync(State.ToggleLayerByIndex(Math.Clamp(index, 0, Math.Max(0, baseLayers.Length - 1))));
    }

    [On]
    public Task SwitchMode(CreativeStudioSwitchMode request)
    {
        ArgumentNullException.ThrowIfNull(request);
        return ApplyDecisionAsync(State.SwitchExecutionMode(CreativeStudioModes.Normalize(request.Mode)));
    }

    [On]
    public async Task EnsureBundle(CreativeStudioEnsureBundle request)
    {
        ArgumentNullException.ThrowIfNull(request);
        var targetId = string.IsNullOrWhiteSpace(request.StudioId) ? State.ActiveStudioId : CreativeStudioCatalog.NormalizeStudioId(request.StudioId);
        var descriptor = CreativeStudioCatalog.Get(targetId);
        var result = await CreativeStudioBridge.EnsureWasmBundleAsync(targetId, egress: _egress);

        await Show(State with
        {
            BundleStatus = result.Status,
            Status = result.Installed
                ? $"{descriptor.Title} WASM bundle ready ({result.Status})."
                : result.Error ?? $"{descriptor.Title} WASM bundle unavailable.",
        });
    }

    protected override Node Render(CreativeStudioAppState state)
    {
        var descriptor = CreativeStudioCatalog.Get(state.ActiveStudioId);
        var mode = CreativeStudioModes.Normalize(state.ExecutionMode);
        var hidden = (state.HiddenLayerIndices ?? []).ToHashSet();
        var layers = state.LayersOrTracks ?? descriptor.DefaultLayersOrTracks;
        var history = state.History ?? [];

        var studioSwitcher = HStack(
            Space.Xs,
            [
                .. CreativeStudioCatalog.All.Select(s =>
                    (string.Equals(s.Id, descriptor.Id, StringComparison.OrdinalIgnoreCase)
                        ? PrimaryButton(s.Title)
                        : GhostButton(s.Title))
                    .Key($"studio-{s.Id}")
                    .Small()
                    .Sends(new CreativeStudioSwitchStudio(s.Id))
                    .ToNode()),
            ]);

        Node?[] rawHeaderActions =
        [
            StatusPill(
                state.BundleStatus == WasmBundleStatus.Cached ? StatusKind.Done : StatusKind.Working,
                $"Bundle: {state.BundleStatus}"),
            (mode == CreativeStudioModes.McpMode ? Button("MCP") : GhostButton("MCP"))
                .Key("mode-mcp").Small().Sends(new CreativeStudioSwitchMode(CreativeStudioModes.McpMode)).ToNode(),
            (mode == CreativeStudioModes.WasmUiMode ? Button("WASM") : GhostButton("WASM"))
                .Key("mode-wasm-ui").Small().Sends(new CreativeStudioSwitchMode(CreativeStudioModes.WasmUiMode)).ToNode(),
            state.BundleStatus == WasmBundleStatus.OnDemand
                ? GhostButton("Fetch WASM", "download").Key("ensure-bundle").Small().Sends(new CreativeStudioEnsureBundle(descriptor.Id)).ToNode()
                : null,
            PrimaryButton(descriptor.DefaultCommandTitle, "play")
                .Key("run-default")
                .Small()
                .Sends(new CreativeStudioRunCommand(descriptor.DefaultCommandId, descriptor.DefaultParametersJson, descriptor.Id, state.ActiveDocument, mode))
                .ToNode(),
        ];
        Node[] headerActions = [.. rawHeaderActions.OfType<Node>()];

        var toolbar = HeaderBar(
            $"Creative Studio · {descriptor.Title}",
            state.Status,
            [
                StatusPill(mode == CreativeStudioModes.WasmUiMode ? StatusKind.Working : StatusKind.Done, CreativeStudioBridge.FormatModeLabel(descriptor, mode)),
                .. headerActions,
            ]);

        if (mode == CreativeStudioModes.WasmUiMode)
        {
            var wasmToolbar = VStack(Space.Xs)[
                HStack(Space.Xs, [
                    StatusPill(StatusKind.Working, $"{descriptor.Title} · WASM"),
                    MutedText(state.ActiveDocument).Tabular().ToNode(),
                    FlexSpacer(),
                    .. headerActions,
                ]),
                studioSwitcher
            ];

            var browser = WebBrowser(
                CreativeStudioBridge.ResolveEmbeddedWebUrl(descriptor, state.WebUrl),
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
                toolbar: wasmToolbar,
                inspector: null,
                automationName: $"Creative Studio · {descriptor.Title}",
                edgeToEdge: true);
        }

        var sidebar = VStack(Space.Md)[
            SectionHeader("Studios", $"{CreativeStudioCatalog.All.Count} on demand"),
            VStack(Space.Xs, [
                .. CreativeStudioCatalog.All.Select(s =>
                    (string.Equals(s.Id, descriptor.Id, StringComparison.OrdinalIgnoreCase)
                        ? Button(s.Title, s.Icon)
                        : GhostButton(s.Title, s.Icon))
                    .Key($"switch-studio-{s.Id}")
                    .Small()
                    .Sends(new CreativeStudioSwitchStudio(s.Id))
                    .ToNode()),
            ]),
            SectionHeader("Document"),
            Card(state.ActiveDocument, $"Output -> {state.OutputDocument}")[
                VStack(Space.Xs)[
                    MutedText($"Studio: {descriptor.Title} ({descriptor.Category})"),
                    MutedText($"Formats: {string.Join(", ", descriptor.SupportedExtensions)}").Tabular(),
                    MutedText($"Bundle: {state.BundleStatus} · History: {history.Length}/10").Tabular()
                ]
            ],
            SectionHeader("Layers & Tracks", $"{layers.Length} item(s)"),
            VStack(Space.Xs, [
                .. layers.Select((layer, idx) =>
                {
                    var cleanLayer = layer.StartsWith("[Hidden] ", StringComparison.Ordinal) ? layer["[Hidden] ".Length..] : layer;
                    var shortLabel = cleanLayer.Length > 28 ? cleanLayer[..25] + "…" : cleanLayer;
                    return GhostButton(
                            hidden.Contains(idx) ? $"Show · {shortLabel}" : $"Hide · {shortLabel}",
                            hidden.Contains(idx) ? "eye-off" : "eye")
                        .Key($"toggle-layer-{idx}")
                        .Small()
                        .Sends(new CreativeStudioToggleLayer(idx))
                        .ToNode();
                }),
            ])
        ];

        var body = BuildNativeStudioCanvas(descriptor, state, layers, history, mode);
        return AppShell("creative-studio-shell", sidebar: sidebar, body: body, toolbar: toolbar);
    }

    private static Node BuildNativeStudioCanvas(
        CreativeStudioDescriptor descriptor,
        CreativeStudioAppState state,
        string[] layers,
        CreativeStudioHistoryEntry[] history,
        string mode)
    {
        Node? studioTools = descriptor.Id switch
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
            Grid(2, Space.Sm)[
                Metric("Active Studio", descriptor.Title, descriptor.Subtitle, BadgeTone.Accent, descriptor.Icon),
                Metric("Active Document", state.ActiveDocument, $"{CreativeStudioBridge.FormatModeLabel(descriptor, mode)} · {state.BundleStatus}", BadgeTone.Done, "file-text")
            ],
            studioTools,
            !string.IsNullOrWhiteSpace(state.PreviewDataUrl)
                ? Image(state.PreviewDataUrl, $"{descriptor.Title} Preview ({state.ActiveDocument} -> {state.OutputDocument})", height: 300)
                : Surface(SurfaceKind.Elevated, $"{descriptor.Title} Canvas", "Connect an ArtCraft MCP server or switch to WASM Web UI for live interactive rendering.")[
                    MutedText($"{descriptor.Title} · {state.ActiveDocument} -> {state.OutputDocument} (MCP: {state.McpEndpointUri})")
                ],
            layers.Length > 0
                ? Table("Layers & Timeline Tracks", ["#", "Layer / Track"], [.. layers.Select((item, idx) => (IReadOnlyList<string>)[$"{idx + 1}", item])])
                : null,
            history.Length > 0
                ? Table($"Edit History ({history.Length}/10)", ["Step", "Studio", "Operation", "Output"], [.. history.Select(h => (IReadOnlyList<string>)[h.Id, h.StudioId, h.Title, h.OutputDocument])])
                : null
        ];
    }
}
