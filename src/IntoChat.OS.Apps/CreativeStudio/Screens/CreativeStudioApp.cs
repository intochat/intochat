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
using DigitalBrain.Access;
using DigitalBrain.Capabilities.Http;
using DigitalBrain.Contracts;
using DigitalBrain.Neurons;
using DigitalBrain.UI;
using IntoChat.CreativeStudio;
using IntoChat.OS.Modules.Apps;
using IntoChat.OS.Modules.ArtCraft;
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
[OwnerSurface]
[Screen("app.creative-studio", Title = "Creative Studio", Icon = "artcraft:artcraft", Category = "Studio", Launch = AppLaunch.Maximized)]
public sealed class CreativeStudioApp : AggregateScreen<CreativeStudioAppState>
{
    private readonly ILogger<CreativeStudioApp>? _logger;
    private readonly IEgress? _egress;
    private readonly IArtCraftWebBundleStore? _bundleStore;

    public CreativeStudioApp() : this(null, null, null) { }

    [ActivatorUtilitiesConstructor]
    public CreativeStudioApp(
        ILogger<CreativeStudioApp>? logger = null,
        IEgress? egress = null,
        IArtCraftWebBundleStore? bundleStore = null)
    {
        _logger = logger;
        _egress = egress;
        _bundleStore = bundleStore;
    }

    private ILogger Log => _logger ?? global::Microsoft.Extensions.Logging.Abstractions.NullLogger<CreativeStudioApp>.Instance;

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
    public ArtCraftAppDescriptor ActiveDescriptor => ArtCraftCatalog.Get(State.ActiveStudioId);

    protected override async Task OnActivate(CancellationToken cancellationToken)
    {
        await base.OnActivate(cancellationToken);
        var preferredMode = await ResolvePreferredModeAsync();
        var descriptor = ArtCraftCatalog.Get(State.ActiveStudioId);
        var resolvedUrl = ResolveEmbeddedWebUrl(descriptor, State.WebUrl);
        if (!string.Equals(State.ExecutionMode, preferredMode, StringComparison.Ordinal)
            || !string.Equals(State.WebUrl, resolvedUrl, StringComparison.Ordinal))
        {
            await Show(State with
            {
                ExecutionMode = preferredMode,
                WebUrl = resolvedUrl,
                BundleStatus = await ResolveBundleStatusAsync(descriptor, cancellationToken),
                Status = $"{descriptor.Title} ({FormatModeLabel(descriptor, preferredMode)}) · Active: {State.ActiveDocument}",
            });
        }
    }

    [On]
    public async Task Open(CreativeStudioOpen request)
    {
        ArgumentNullException.ThrowIfNull(request);
        var targetStudioId = ResolveTargetStudioId(request.StudioId, request.Document, State.ActiveStudioId);
        var switched = !string.Equals(targetStudioId, State.ActiveStudioId, StringComparison.OrdinalIgnoreCase);
        var descriptor = ArtCraftCatalog.Get(targetStudioId);
        var mode = CreativeStudioModes.Normalize(string.IsNullOrWhiteSpace(request.Mode) ? State.ExecutionMode : request.Mode);
        var fallbackDoc = switched && string.IsNullOrWhiteSpace(request.Document)
            ? descriptor.DefaultDocument
            : State.ActiveDocument;
        var doc = string.IsNullOrWhiteSpace(request.Document) ? fallbackDoc : request.Document.Trim();
        doc = await ResolveWorkspaceDocumentAsync(descriptor, doc, !string.IsNullOrWhiteSpace(request.Document));

        var webUrl = descriptor.StaticWebPath;
        var mcpUri = descriptor.McpEndpointUri;
        var (connected, openedMcpKey, openedWebUrl) = await TryOpenStudioSessionAsync(descriptor.Id, descriptor.Title);
        if (connected)
        {
            mcpUri = openedMcpKey ?? mcpUri;
            webUrl = ResolveEmbeddedWebUrl(descriptor, openedWebUrl);
        }

        var bundleStatus = await ResolveBundleStatusAsync(descriptor);
        var modeLabel = FormatModeLabel(descriptor, mode);
        var status = connected
            ? $"{descriptor.Title} tools connected ({modeLabel}) · Active: {doc}"
            : $"{descriptor.Title} studio ready ({modeLabel} · {bundleStatus}) · Active: {doc}";

        await Show(State with
        {
            ActiveStudioId = descriptor.Id,
            ExecutionMode = mode,
            ActiveDocument = doc,
            OutputDocument = switched ? descriptor.DefaultOutputDocument : State.OutputDocument,
            LastCommandId = switched ? descriptor.DefaultCommandId : State.LastCommandId,
            LastCommandTitle = switched ? $"Ready · {descriptor.Title}" : State.LastCommandTitle,
            LayersOrTracks = switched ? descriptor.DefaultLayersOrTracks : State.LayersOrTracks,
            HiddenLayerIndices = switched ? [] : State.HiddenLayerIndices,
            ActivePreset = switched ? null : State.ActivePreset,
            WebUrl = webUrl,
            McpEndpointUri = mcpUri,
            BundleStatus = bundleStatus,
            Status = status,
        });
    }

    [On]
    public Task SwitchStudio(CreativeStudioSwitchStudio request)
    {
        ArgumentNullException.ThrowIfNull(request);
        var targetId = ResolveTargetStudioId(request.StudioId, request.Document, State.ActiveStudioId);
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
                Status = $"{ArtCraftCatalog.Get(next.ActiveStudioId).Title} opened {request.Document.Trim()}.",
            };
        }

        return Show(next);
    }

    [On]
    public async Task Edit(CreativeStudioEdit request)
    {
        ArgumentNullException.ThrowIfNull(request);
        var studioId = ResolveTargetStudioId(request.StudioId, request.Document, State.ActiveStudioId);
        var descriptor = ArtCraftCatalog.Get(studioId);
        var doc = string.IsNullOrWhiteSpace(request.Document)
            ? (string.Equals(studioId, State.ActiveStudioId, StringComparison.OrdinalIgnoreCase) ? State.ActiveDocument : descriptor.DefaultDocument)
            : request.Document.Trim();
        var mode = string.IsNullOrWhiteSpace(request.Mode) ? State.ExecutionMode : CreativeStudioModes.Normalize(request.Mode);
        var prompt = string.IsNullOrWhiteSpace(request.Prompt) ? descriptor.DefaultCommandId : request.Prompt.Trim();

        var outcome = await ExecuteEngineAsync(studioId, prompt, null, doc, mode);
        await Show(State.ApplyCommandOutcome(outcome));
    }

    [On]
    public async Task RunCommand(CreativeStudioRunCommand request)
    {
        ArgumentNullException.ThrowIfNull(request);
        var studioId = ResolveTargetStudioId(request.StudioId, request.Document, State.ActiveStudioId);
        var descriptor = ArtCraftCatalog.Get(studioId);
        var doc = string.IsNullOrWhiteSpace(request.Document)
            ? (string.Equals(studioId, State.ActiveStudioId, StringComparison.OrdinalIgnoreCase) ? State.ActiveDocument : descriptor.DefaultDocument)
            : request.Document.Trim();
        var mode = string.IsNullOrWhiteSpace(request.Mode) ? State.ExecutionMode : CreativeStudioModes.Normalize(request.Mode);
        var commandId = string.IsNullOrWhiteSpace(request.CommandId) ? descriptor.DefaultCommandId : request.CommandId.Trim();

        var outcome = await ExecuteEngineAsync(studioId, commandId, request.ParametersJson, doc, mode);
        await Show(State.ApplyCommandOutcome(outcome));
    }

    [On]
    public async Task ApplyPreset(CreativeStudioApplyPreset request)
    {
        ArgumentNullException.ThrowIfNull(request);
        var studioId = ResolveTargetStudioId(request.StudioId, request.Document, State.ActiveStudioId);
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

        var descriptor = ArtCraftCatalog.Get(studioId);
        var doc = string.IsNullOrWhiteSpace(request.Document)
            ? (string.Equals(studioId, State.ActiveStudioId, StringComparison.OrdinalIgnoreCase) ? State.ActiveDocument : descriptor.DefaultDocument)
            : request.Document.Trim();
        var mode = string.IsNullOrWhiteSpace(request.Mode) ? State.ExecutionMode : CreativeStudioModes.Normalize(request.Mode);

        var outcome = await ExecuteEngineAsync(studioId, command, null, doc, mode);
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
        var targetId = string.IsNullOrWhiteSpace(request.StudioId) ? State.ActiveStudioId : ArtCraftCatalog.NormalizeAppId(request.StudioId);
        var descriptor = ArtCraftCatalog.Get(targetId);
        if (_bundleStore is not null && await _bundleStore.ReadIndexHtmlAsync(descriptor) is not null)
        {
            await Show(State with
            {
                BundleStatus = WasmBundleStatus.Cached,
                Status = $"{descriptor.Title} WASM bundle ready (Cached).",
            });
            return;
        }

        var result = await ArtCraftWasmBundleManager.EnsureInstalledAsync(targetId, egress: _egress);

        await Show(State with
        {
            BundleStatus = result.Status,
            Status = result.Installed
                ? $"{descriptor.Title} WASM bundle ready ({result.Status})."
                : result.Error ?? $"{descriptor.Title} WASM bundle unavailable.",
        });
    }

    private async Task<WasmBundleStatus> ResolveBundleStatusAsync(ArtCraftAppDescriptor descriptor, CancellationToken ct = default)
    {
        var local = ArtCraftWasmBundleManager.GetBundleStatus(descriptor);
        if (local == WasmBundleStatus.Cached || _bundleStore is null)
        {
            return local;
        }

        return await _bundleStore.ReadIndexHtmlAsync(descriptor, ct) is not null
            ? WasmBundleStatus.Cached
            : local;
    }

    protected override Node Render(CreativeStudioAppState state)
    {
        var descriptor = ArtCraftCatalog.Get(state.ActiveStudioId);
        var mode = CreativeStudioModes.Normalize(state.ExecutionMode);
        var hidden = (state.HiddenLayerIndices ?? []).ToHashSet();
        var layers = state.LayersOrTracks ?? descriptor.DefaultLayersOrTracks;
        var history = state.History ?? [];

        var studioSwitcher = HStack(
            Space.Xs,
            [
                .. ArtCraftCatalog.All.Select(s =>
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
                StatusPill(mode == CreativeStudioModes.WasmUiMode ? StatusKind.Working : StatusKind.Done, FormatModeLabel(descriptor, mode)),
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
                ResolveEmbeddedWebUrl(descriptor, state.WebUrl),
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
            SectionHeader("Studios", $"{ArtCraftCatalog.All.Count} on demand"),
            VStack(Space.Xs, [
                .. ArtCraftCatalog.All.Select(s =>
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
        ArtCraftAppDescriptor descriptor,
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
                Metric("Active Document", state.ActiveDocument, $"{FormatModeLabel(descriptor, mode)} · {state.BundleStatus}", BadgeTone.Done, "file-text")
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

    private T? OptionalNeuron<T>(string key) where T : class
    {
        try
        {
            var type = DefaultNeuronTypeAttribute.Of(typeof(T));
            return type is not null && Context.ClassOf(type) is not null ? Brain.Get<T>(key) : null;
        }
        catch (InvalidOperationException error)
        {
            Log.LogDebug(error, "Optional neuron {Contract} ({Key}) is not registered in this host.", typeof(T).Name, key);
            return null;
        }
    }

    private static string ResolveTargetStudioId(string? requestedStudioId, string? requestedDocument, string currentStudioId)
    {
        if (!string.IsNullOrWhiteSpace(requestedStudioId) && ArtCraftCatalog.TryGet(requestedStudioId, out var explicitStudio))
        {
            return explicitStudio.Id;
        }

        if (!string.IsNullOrWhiteSpace(requestedDocument) && ArtCraftCatalog.FindByExtension(requestedDocument) is { } inferred)
        {
            return inferred.Id;
        }

        return ArtCraftCatalog.TryGet(currentStudioId, out var current) ? current.Id : ArtCraftCatalog.HubId;
    }

    private static string ResolveEmbeddedWebUrl(ArtCraftAppDescriptor descriptor, string? candidateUrl)
    {
        if (string.IsNullOrWhiteSpace(candidateUrl)) { return descriptor.StaticWebPath; }
        var trimmed = candidateUrl.Trim();
        return trimmed.StartsWith("http://localhost:180", StringComparison.OrdinalIgnoreCase)
            || trimmed.StartsWith("http://127.0.0.1:180", StringComparison.OrdinalIgnoreCase)
            ? descriptor.StaticWebPath
            : trimmed;
    }

    private static string FormatModeLabel(ArtCraftAppDescriptor descriptor, string mode)
        => CreativeStudioModes.Normalize(mode) == CreativeStudioModes.WasmUiMode
            ? "WASM Web UI"
            : $"MCP Server ({descriptor.Id}-mcp)";

    private async Task<string> ResolvePreferredModeAsync()
    {
        try
        {
            if (OptionalNeuron<IUserSettings>("settings") is { } settings)
            {
                var state = await settings.Read();
                if (!string.IsNullOrWhiteSpace(state.ArtCraftDefaultMode))
                {
                    return CreativeStudioModes.Normalize(state.ArtCraftDefaultMode);
                }
            }
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            Log.LogDebug(error, "Falling back to WASM UI execution mode for Creative Studio.");
        }

        return CreativeStudioModes.WasmUiMode;
    }

    private async Task<(bool Connected, string? McpKey, string? WebUrl)> TryOpenStudioSessionAsync(string studioId, string studioTitle)
    {
        var type = DigitalBrain.Contracts.DefaultNeuronTypeAttribute.Of(typeof(IntoChat.OS.Modules.ArtCraft.IArtCraftStudio));
        if (type is null || Context.ClassOf(type) is null)
        {
            return (false, null, null);
        }

        try
        {
            var session = await Brain.Get<IntoChat.OS.Modules.ArtCraft.IArtCraftStudio>(IntoChat.OS.Modules.ArtCraft.IArtCraftStudio.StudioKey).Open(studioId);
            return (true, session.McpKey, session.WebUrl);
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            Log.LogDebug(error, "ArtCraft studio MCP endpoint is optional when opening {Studio} in local mode.", studioTitle);
            return (false, null, null);
        }
    }

    private async Task<string> ResolveWorkspaceDocumentAsync(ArtCraftAppDescriptor descriptor, string doc, bool explicitly)
    {
        if (OptionalNeuron<IWorkspaceFiles>(WorkspaceFilesDefaults.Key) is not { } files) { return doc; }
        try
        {
            if (await files.Find(doc) is { IsFolder: false } found) { return found.Path; }
            if (explicitly || !string.Equals(doc, descriptor.DefaultDocument, StringComparison.OrdinalIgnoreCase)) { return doc; }
            var match = (await files.List(string.Empty)).FirstOrDefault(file => !file.IsFolder
                && descriptor.SupportedExtensions.Any(ext => file.Name.EndsWith(ext, StringComparison.OrdinalIgnoreCase)));
            return match?.Path ?? doc;
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            Log.LogDebug(error, "Workspace storage is optional when previewing {Studio}.", descriptor.Title);
            return doc;
        }
    }

    private async Task<CreativeStudioCommandOutcome> ExecuteEngineAsync(
        string studioId,
        string instructionOrCommand,
        string? explicitParamsJson,
        string targetDocument,
        string mode)
    {
        var descriptor = ArtCraftCatalog.Get(studioId);
        var normalizedMode = CreativeStudioModes.Normalize(mode);
        if (OptionalNeuron<IArtCraftEngine>("apps/artcraft-engine") is not { } engine)
        {
            return new CreativeStudioCommandOutcome(
                descriptor.Id, normalizedMode, instructionOrCommand, descriptor.Title, targetDocument,
                string.Empty, $"The ArtCraft engine is not available to {descriptor.Title}.", string.Empty, [], IsValidCommand: false);
        }

        try
        {
            var result = await engine.Execute(descriptor.Id, instructionOrCommand, explicitParamsJson, targetDocument, normalizedMode);
            return new CreativeStudioCommandOutcome(
                descriptor.Id, result.ExecutionMode, result.CommandId, result.CommandTitle, result.InputDocument,
                result.OutputDocument, result.Summary, result.PreviewDataUrl, result.LayersOrTracks, result.IsValidCommand);
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            Log.LogWarning(error, "The ArtCraft engine did not run {Studio} command {Command}.", descriptor.Title, instructionOrCommand);
            return new CreativeStudioCommandOutcome(
                descriptor.Id, normalizedMode, instructionOrCommand, descriptor.Title, targetDocument,
                string.Empty, $"The ArtCraft engine did not run '{instructionOrCommand}': {error.Message}", string.Empty, [], IsValidCommand: false);
        }
    }
}
