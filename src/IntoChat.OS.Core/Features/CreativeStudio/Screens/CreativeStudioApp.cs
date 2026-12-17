/*
# Creative Studio
Role: Default
Shipped: true
Operations: open, switch-studio, edit, run-command, apply-preset, toggle-layer, switch-mode, ensure-bundle

Suite hub launcher and backward-compatible Creative Studio alias routing all 16 ArtCraft studios into their own
independent frameless OS windows without double-chrome toolbars.
*/
using DigitalBrain;
using DigitalBrain.Access;
using DigitalBrain.Capabilities.Http;
using DigitalBrain.Neurons;
using DigitalBrain.UI;
using IntoChat.OS.Modules.Apps;
using IntoChat.OS.Modules.ArtCraft;
using IntoChat.OS.Modules.UI.Controls;
using IntoChat.OS.UI;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace IntoChat.CreativeStudio.Screens;

[Neuron("app.creative-studio")]
[OwnerSurface]
[Screen("app.creative-studio", Title = "Creative Studio", Icon = "artcraft:artcraft", Category = "Studio", Launch = AppLaunch.Maximized)]
public sealed class CreativeStudioApp : AggregateScreen<CreativeStudioAppState>
{
    private readonly ILogger _logger;
    private readonly IEgress? _egress;
    private readonly IArtCraftWebBundleStore? _bundleStore;

    [ActivatorUtilitiesConstructor]
    public CreativeStudioApp(
        ILogger<CreativeStudioApp> logger,
        IEgress? egress = null,
        IArtCraftWebBundleStore? bundleStore = null)
    {
        _logger = logger;
        _egress = egress;
        _bundleStore = bundleStore;
    }

    public const string AppName = "creative-studio";

    public static AppBundle Bundle => AppBundle.FromScreen<CreativeStudioApp>(
        AppName,
        "1.0.0",
        description: "Unified ArtCraft Suite Hub & Creative Studio launcher for all 16 standalone ArtCraft studios.",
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
        var preferredMode = await CreativeStudioRuntime.ResolvePreferredModeAsync(Context, Brain, _logger);
        var descriptor = ArtCraftCatalog.Get(State.ActiveStudioId);
        var resolvedUrl = CreativeStudioModes.ResolveEmbeddedWebUrl(descriptor, State.WebUrl);
        if (!string.Equals(State.ExecutionMode, preferredMode, StringComparison.Ordinal)
            || !string.Equals(State.WebUrl, resolvedUrl, StringComparison.Ordinal))
        {
            await Show(State with
            {
                ExecutionMode = preferredMode,
                WebUrl = resolvedUrl,
                BundleStatus = await CreativeStudioRuntime.ResolveBundleStatusAsync(descriptor, _bundleStore, cancellationToken),
                Status = $"{descriptor.Title} ({CreativeStudioModes.FormatModeLabel(descriptor, preferredMode)}) · Active: {State.ActiveDocument}",
            });
        }
    }

    [On]
    public async Task Open(CreativeStudioOpen request)
    {
        ArgumentNullException.ThrowIfNull(request);
        var requestedStudio = request.StudioId;
        var requestedDoc = request.Document;
        if (string.IsNullOrWhiteSpace(requestedStudio) && string.IsNullOrWhiteSpace(requestedDoc) && !string.IsNullOrWhiteSpace(request.Input))
        {
            var token = request.Input.Trim();
            if (ArtCraftCatalog.TryGet(token, out var matched)) { requestedStudio = matched.Id; }
            else { requestedDoc = token; }
        }

        var targetStudioId = CreativeStudioModes.ResolveTargetStudioId(requestedStudio, requestedDoc, State.ActiveStudioId);
        var switched = !string.Equals(targetStudioId, State.ActiveStudioId, StringComparison.OrdinalIgnoreCase);
        var descriptor = ArtCraftCatalog.Get(targetStudioId);
        var mode = CreativeStudioModes.Normalize(string.IsNullOrWhiteSpace(request.Mode) ? State.ExecutionMode : request.Mode);
        var fallbackDoc = switched && string.IsNullOrWhiteSpace(requestedDoc) ? descriptor.DefaultDocument : State.ActiveDocument;
        var doc = string.IsNullOrWhiteSpace(requestedDoc) ? fallbackDoc : requestedDoc.Trim();
        doc = await CreativeStudioRuntime.ResolveWorkspaceDocumentAsync(Context, Brain, descriptor, doc, !string.IsNullOrWhiteSpace(requestedDoc), _logger);

        var webUrl = descriptor.StaticWebPath;
        var mcpUri = descriptor.McpEndpointUri;
        var (connected, openedMcpKey, openedWebUrl) = await CreativeStudioRuntime.TryOpenStudioSessionAsync(Context, Brain, descriptor.Id, descriptor.Title, _logger);
        if (connected) { mcpUri = openedMcpKey ?? mcpUri; webUrl = CreativeStudioModes.ResolveEmbeddedWebUrl(descriptor, openedWebUrl); }
        var bundleStatus = await CreativeStudioRuntime.ResolveBundleStatusAsync(descriptor, _bundleStore);
        var modeLabel = CreativeStudioModes.FormatModeLabel(descriptor, mode);
        var status = connected ? $"{descriptor.Title} tools connected ({modeLabel}) · Active: {doc}" : $"{descriptor.Title} studio ready ({modeLabel} · {bundleStatus}) · Active: {doc}";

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
            IsLoadingBundle = false,
            LastError = null,
            Status = status,
        });
    }

    [On]
    public Task SwitchStudio(CreativeStudioSwitchStudio request)
    {
        ArgumentNullException.ThrowIfNull(request);
        var targetId = CreativeStudioModes.ResolveTargetStudioId(request.StudioId ?? request.Id, request.Document, State.ActiveStudioId);
        var decision = State.SwitchStudio(targetId);
        if (decision.IsRefused) { return ApplyDecisionAsync(decision); }

        var next = decision.Next! with { SearchQuery = State.SearchQuery };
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
    public Task Search(CreativeStudioSearch request)
    {
        ArgumentNullException.ThrowIfNull(request);
        return Show(State with { SearchQuery = request.Value ?? string.Empty });
    }

    [On]
    public async Task Edit(CreativeStudioEdit request)
    {
        ArgumentNullException.ThrowIfNull(request);
        var studioId = CreativeStudioModes.ResolveTargetStudioId(request.StudioId, request.Document, State.ActiveStudioId);
        var descriptor = ArtCraftCatalog.Get(studioId);
        var doc = string.IsNullOrWhiteSpace(request.Document)
            ? (string.Equals(studioId, State.ActiveStudioId, StringComparison.OrdinalIgnoreCase) ? State.ActiveDocument : descriptor.DefaultDocument)
            : request.Document.Trim();
        var mode = string.IsNullOrWhiteSpace(request.Mode) ? State.ExecutionMode : CreativeStudioModes.Normalize(request.Mode);
        var prompt = string.IsNullOrWhiteSpace(request.Prompt) ? descriptor.DefaultCommandId : request.Prompt.Trim();
        var outcome = await CreativeStudioRuntime.ExecuteEngineAsync(Context, Brain, studioId, prompt, null, doc, mode, _logger);
        await Show(State.ApplyCommandOutcome(outcome));
    }

    [On]
    public async Task RunCommand(CreativeStudioRunCommand request)
    {
        ArgumentNullException.ThrowIfNull(request);
        var studioId = CreativeStudioModes.ResolveTargetStudioId(request.StudioId, request.Document, State.ActiveStudioId);
        var descriptor = ArtCraftCatalog.Get(studioId);
        var doc = string.IsNullOrWhiteSpace(request.Document)
            ? (string.Equals(studioId, State.ActiveStudioId, StringComparison.OrdinalIgnoreCase) ? State.ActiveDocument : descriptor.DefaultDocument)
            : request.Document.Trim();
        var mode = string.IsNullOrWhiteSpace(request.Mode) ? State.ExecutionMode : CreativeStudioModes.Normalize(request.Mode);
        var commandId = string.IsNullOrWhiteSpace(request.CommandId) ? descriptor.DefaultCommandId : request.CommandId.Trim();
        var outcome = await CreativeStudioRuntime.ExecuteEngineAsync(Context, Brain, studioId, commandId, request.ParametersJson, doc, mode, _logger);
        await Show(State.ApplyCommandOutcome(outcome));
    }

    [On]
    public async Task ApplyPreset(CreativeStudioApplyPreset request)
    {
        ArgumentNullException.ThrowIfNull(request);
        var studioId = CreativeStudioModes.ResolveTargetStudioId(request.StudioId, request.Document, State.ActiveStudioId);
        var preset = string.IsNullOrWhiteSpace(request.Preset) ? "warm" : request.Preset.Trim().ToLowerInvariant();
        var command = CreativeStudioModes.ResolvePresetCommand(preset);
        var descriptor = ArtCraftCatalog.Get(studioId);
        var doc = string.IsNullOrWhiteSpace(request.Document)
            ? (string.Equals(studioId, State.ActiveStudioId, StringComparison.OrdinalIgnoreCase) ? State.ActiveDocument : descriptor.DefaultDocument)
            : request.Document.Trim();
        var mode = string.IsNullOrWhiteSpace(request.Mode) ? State.ExecutionMode : CreativeStudioModes.Normalize(request.Mode);
        var outcome = await CreativeStudioRuntime.ExecuteEngineAsync(Context, Brain, studioId, command, null, doc, mode, _logger);
        await Show(State.ApplyCommandOutcome(outcome, preset));
    }

    [On]
    public Task ToggleLayer(CreativeStudioToggleLayer request)
    {
        ArgumentNullException.ThrowIfNull(request);
        var baseLayers = State.LayersOrTracks is { Length: > 0 } ? State.LayersOrTracks : ActiveDescriptor.DefaultLayersOrTracks;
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
        await Show(await CreativeStudioRuntime.EnsureBundleStateAsync(State, request.StudioId, _bundleStore, _egress));
    }

    protected override Node Render(CreativeStudioAppState state)
        => CreativeStudioView.Render(state, this.Controls());
}
