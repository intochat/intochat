/*
# ArtCraft Standalone Studio Window Base
Role: Default
Shipped: true
Operations: open, edit, run-command, apply-preset, toggle-layer, switch-mode, ensure-bundle

Parameterized standalone full-bleed frameless OS window base shared by all 16 ArtCraft craft studios.
Each studio opens in its own independent OS window with zero redundant inner chrome.
*/
using DigitalBrain;
using DigitalBrain.Capabilities.Http;
using DigitalBrain.UI;
using IntoChat.OS.Modules.Apps;
using IntoChat.OS.Modules.ArtCraft;
using IntoChat.OS.UI;
using Microsoft.Extensions.Logging;

namespace IntoChat.CreativeStudio.Screens;

public abstract class ArtCraftStudioScreenBase : AggregateScreen<CreativeStudioAppState>, INavigatedTo<string>
{
    private readonly string _studioId;
    private readonly ILogger _logger;
    private readonly IEgress? _egress;
    private readonly IArtCraftWebBundleStore? _bundleStore;

    protected ArtCraftStudioScreenBase(
        string studioId,
        ILogger logger,
        IEgress? egress = null,
        IArtCraftWebBundleStore? bundleStore = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(studioId);
        ArgumentNullException.ThrowIfNull(logger);
        _studioId = ArtCraftCatalog.Get(studioId).Id;
        _logger = logger;
        _egress = egress;
        _bundleStore = bundleStore;
    }

    public string StudioId => _studioId;
    public ArtCraftAppDescriptor Descriptor => ArtCraftCatalog.Get(_studioId);
    public new CreativeStudioAppState State => EnsureStudioBound(base.State);
    public View Render() => PreviewView(State);

    protected static AppBundle CreateStudioBundle<TScreen>(string studioId) where TScreen : AggregateScreen<CreativeStudioAppState>
    {
        var d = ArtCraftCatalog.Get(studioId);
        return AppBundle.FromScreen<TScreen>(
            d.Id,
            d.WebReleaseVersion ?? "1.0.0",
            description: d.Description,
            operations:
            [
                new("open", $"Open {d.Title} on a workspace document ({string.Join(", ", d.SupportedExtensions)})."),
                new("edit", $"Edit the active {d.Title} document via natural-language or MCP command."),
                new("run-command", $"Execute a {d.Title} engine command."),
                new("apply-preset", $"Apply a {d.Title} preset."),
                new("toggle-layer", $"Toggle layer or track visibility in {d.Title}."),
                new("switch-mode", $"Switch {d.Title} between frameless wasm-ui and mcp canvas."),
                new("ensure-bundle", $"Verify or download the {d.Title} WASM bundle."),
            ]);
    }

    protected override async Task OnActivate(CancellationToken cancellationToken)
    {
        await base.OnActivate(cancellationToken);
        var descriptor = Descriptor;
        var preferredMode = await CreativeStudioRuntime.ResolvePreferredModeAsync(Context, Brain, _logger);
        var bound = EnsureStudioBound(base.State);
        var doc = await CreativeStudioRuntime.ResolveWorkspaceDocumentAsync(Context, Brain, descriptor, bound.ActiveDocument, explicitly: false, _logger);
        var bundleStatus = await CreativeStudioRuntime.ResolveBundleStatusAsync(descriptor, _bundleStore, cancellationToken);
        var webUrl = CreativeStudioRuntime.BuildDocumentAwareWebUrl(descriptor, descriptor.StaticWebPath, doc);

        if (!string.Equals(base.State.ActiveStudioId, descriptor.Id, StringComparison.OrdinalIgnoreCase)
            || !string.Equals(base.State.ExecutionMode, preferredMode, StringComparison.Ordinal)
            || !string.Equals(base.State.ActiveDocument, doc, StringComparison.Ordinal)
            || !string.Equals(base.State.WebUrl, webUrl, StringComparison.Ordinal))
        {
            await Show(bound with
            {
                ExecutionMode = preferredMode,
                ActiveDocument = doc,
                WebUrl = webUrl,
                BundleStatus = bundleStatus,
                Status = $"{descriptor.Title} ({CreativeStudioModes.FormatModeLabel(descriptor, preferredMode)}) · Active: {doc}",
            });
        }
    }

    public async Task OnNavigatedTo(NavigationArrival<string> arrival, CancellationToken cancellationToken = default)
    {
        _ = cancellationToken;
        var input = arrival?.Args?.Trim();
        if (string.IsNullOrWhiteSpace(input))
        {
            return;
        }

        await OpenDocumentAsync(input, modeOverride: null);
    }

    [On]
    public async Task Open(CreativeStudioOpen request)
    {
        ArgumentNullException.ThrowIfNull(request);
        var requestedDoc = !string.IsNullOrWhiteSpace(request.Document)
            ? request.Document.Trim()
            : (!string.IsNullOrWhiteSpace(request.Input) && !ArtCraftCatalog.IsArtCraftApp(request.Input) ? request.Input.Trim() : null);
        await OpenDocumentAsync(requestedDoc, request.Mode);
    }

    [On]
    public async Task Edit(CreativeStudioEdit request)
    {
        ArgumentNullException.ThrowIfNull(request);
        var bound = State;
        var doc = string.IsNullOrWhiteSpace(request.Document) ? bound.ActiveDocument : request.Document.Trim();
        var mode = string.IsNullOrWhiteSpace(request.Mode) ? bound.ExecutionMode : CreativeStudioModes.Normalize(request.Mode);
        var prompt = string.IsNullOrWhiteSpace(request.Prompt) ? Descriptor.DefaultCommandId : request.Prompt.Trim();
        var outcome = await CreativeStudioRuntime.ExecuteEngineAsync(Context, Brain, _studioId, prompt, null, doc, mode, _logger);
        await Show(bound.ApplyCommandOutcome(outcome));
    }

    [On]
    public async Task RunCommand(CreativeStudioRunCommand request)
    {
        ArgumentNullException.ThrowIfNull(request);
        var bound = State;
        var doc = string.IsNullOrWhiteSpace(request.Document) ? bound.ActiveDocument : request.Document.Trim();
        var mode = string.IsNullOrWhiteSpace(request.Mode) ? bound.ExecutionMode : CreativeStudioModes.Normalize(request.Mode);
        var commandId = string.IsNullOrWhiteSpace(request.CommandId) ? Descriptor.DefaultCommandId : request.CommandId.Trim();
        var outcome = await CreativeStudioRuntime.ExecuteEngineAsync(Context, Brain, _studioId, commandId, request.ParametersJson, doc, mode, _logger);
        await Show(bound.ApplyCommandOutcome(outcome));
    }

    [On]
    public async Task ApplyPreset(CreativeStudioApplyPreset request)
    {
        ArgumentNullException.ThrowIfNull(request);
        var bound = State;
        var preset = string.IsNullOrWhiteSpace(request.Preset) ? "warm" : request.Preset.Trim().ToLowerInvariant();
        var command = CreativeStudioModes.ResolvePresetCommand(preset);
        var doc = string.IsNullOrWhiteSpace(request.Document) ? bound.ActiveDocument : request.Document.Trim();
        var mode = string.IsNullOrWhiteSpace(request.Mode) ? bound.ExecutionMode : CreativeStudioModes.Normalize(request.Mode);
        var outcome = await CreativeStudioRuntime.ExecuteEngineAsync(Context, Brain, _studioId, command, null, doc, mode, _logger);
        await Show(bound.ApplyCommandOutcome(outcome, preset));
    }

    [On]
    public Task ToggleLayer(CreativeStudioToggleLayer request)
    {
        ArgumentNullException.ThrowIfNull(request);
        var bound = State;
        var baseLayers = bound.LayersOrTracks is { Length: > 0 } ? bound.LayersOrTracks : Descriptor.DefaultLayersOrTracks;
        var index = request.LayerIndex ?? 0;
        if (request.LayerIndex is null && !string.IsNullOrWhiteSpace(request.LayerName))
        {
            var found = Array.FindIndex(baseLayers, l => l.Contains(request.LayerName.Trim(), StringComparison.OrdinalIgnoreCase));
            if (found >= 0) { index = found; }
        }
        return ApplyDecisionAsync(bound.ToggleLayerByIndex(Math.Clamp(index, 0, Math.Max(0, baseLayers.Length - 1))));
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
        await Show(await CreativeStudioRuntime.EnsureBundleStateAsync(State, _studioId, _bundleStore, _egress));
    }

    protected override Node Render(CreativeStudioAppState state)
    {
        var bound = EnsureStudioBound(state);
        var mode = CreativeStudioModes.Normalize(bound.ExecutionMode);
        return mode == CreativeStudioModes.WasmUiMode
            ? CreativeStudioView.RenderFramelessWasmStudio(bound, Descriptor, mode)
            : CreativeStudioView.RenderMcpStudio(bound, Descriptor, mode, standaloneStudioWindow: true);
    }

    private CreativeStudioAppState EnsureStudioBound(CreativeStudioAppState candidate)
    {
        ArgumentNullException.ThrowIfNull(candidate);
        return string.Equals(candidate.ActiveStudioId, _studioId, StringComparison.OrdinalIgnoreCase)
            ? candidate
            : CreativeStudioAppState.For(_studioId, candidate.ExecutionMode, candidate.History) with
            {
                LastError = candidate.LastError,
                IsLoadingBundle = candidate.IsLoadingBundle,
            };
    }

    private async Task OpenDocumentAsync(string? requestedDoc, string? modeOverride)
    {
        var bound = State;
        var descriptor = Descriptor;
        var mode = CreativeStudioModes.Normalize(string.IsNullOrWhiteSpace(modeOverride) ? bound.ExecutionMode : modeOverride);
        var doc = string.IsNullOrWhiteSpace(requestedDoc) ? bound.ActiveDocument : requestedDoc.Trim();
        doc = await CreativeStudioRuntime.ResolveWorkspaceDocumentAsync(Context, Brain, descriptor, doc, !string.IsNullOrWhiteSpace(requestedDoc), _logger);

        var (connected, openedMcpKey, openedWebUrl) = await CreativeStudioRuntime.TryOpenStudioSessionAsync(Context, Brain, descriptor.Id, descriptor.Title, _logger);
        var webUrl = CreativeStudioRuntime.BuildDocumentAwareWebUrl(descriptor, connected ? openedWebUrl : descriptor.StaticWebPath, doc);
        var bundleStatus = await CreativeStudioRuntime.ResolveBundleStatusAsync(descriptor, _bundleStore);
        var modeLabel = CreativeStudioModes.FormatModeLabel(descriptor, mode);

        await Show(bound with
        {
            ExecutionMode = mode,
            ActiveDocument = doc,
            WebUrl = webUrl,
            McpEndpointUri = connected && !string.IsNullOrWhiteSpace(openedMcpKey) ? openedMcpKey! : descriptor.McpEndpointUri,
            BundleStatus = bundleStatus,
            IsLoadingBundle = false,
            LastError = null,
            Status = connected
                ? $"{descriptor.Title} tools connected ({modeLabel}) · Active: {doc}"
                : $"{descriptor.Title} studio ready ({modeLabel} · {bundleStatus}) · Active: {doc}",
        });
    }
}
