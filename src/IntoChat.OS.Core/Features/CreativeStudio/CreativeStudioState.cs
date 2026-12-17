using System.Text.Json.Serialization;
using DigitalBrain;
using DigitalBrain.Rules;
using IntoChat.OS.Modules.Apps;
using IntoChat.OS.Modules.ArtCraft;
using IntoChat.OS.UI;

namespace IntoChat.CreativeStudio;

/// <summary>Bounded edit history entry recorded inside <see cref="CreativeStudioAppState"/>.</summary>
public sealed record CreativeStudioHistoryEntry(
    string Id,
    string StudioId,
    string CommandId,
    string Title,
    string ExecutionMode,
    string OutputDocument);

/// <summary>Normalized execution outcome from <c>IArtCraftEngine</c> projected into <see cref="CreativeStudioAppState"/>.</summary>
public sealed record CreativeStudioCommandOutcome(
    string StudioId,
    string ExecutionMode,
    string CommandId,
    string CommandTitle,
    string InputDocument,
    string OutputDocument,
    string Summary,
    string PreviewDataUrl,
    string[] LayersOrTracks,
    bool IsValidCommand);

/// <summary>Execution-mode invariant and pure studio/preset resolution shared across all 17 Creative Studio profiles.</summary>
public static class CreativeStudioModes
{
    public const string McpMode = "mcp";
    public const string WasmUiMode = "wasm-ui";
    public const string Invariant = "ExecutionMode is wasm-ui or mcp.";

    public static bool IsValid(string? mode) => mode is McpMode or WasmUiMode;

    public static string Normalize(string? mode) => mode?.Trim().ToLowerInvariant() switch
    {
        "wasm" or WasmUiMode or "web" => WasmUiMode,
        _ => McpMode,
    };

    public static Rule Supported(string? mode) => Decision.Rule(
        "invalid_execution_mode",
        mode,
        static m => !IsValid(m?.Trim().ToLowerInvariant()),
        "Execution mode must be wasm-ui or mcp.");

    public static Decision<TState> Switch<TState>(TState state, string mode, Func<TState, string, TState> switched)
        where TState : class
    {
        if (Decision.Check("switch-mode", Supported(mode)) is { } refusal) { return refusal; }
        return Decision.Accept(switched(state, mode.Trim().ToLowerInvariant()));
    }

    public static string ResolvePresetCommand(string? rawPreset)
        => (string.IsNullOrWhiteSpace(rawPreset) ? "warm" : rawPreset.Trim().ToLowerInvariant()) switch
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

    public static string ResolveTargetStudioId(string? requestedStudioId, string? requestedDocument, string currentStudioId)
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

    public static string ResolveEmbeddedWebUrl(ArtCraftAppDescriptor descriptor, string? candidateUrl)
    {
        ArgumentNullException.ThrowIfNull(descriptor);
        if (string.IsNullOrWhiteSpace(candidateUrl)) { return descriptor.StaticWebPath; }
        var trimmed = candidateUrl.Trim();
        if (trimmed.StartsWith("http://localhost:180", StringComparison.OrdinalIgnoreCase)
            || trimmed.StartsWith("http://127.0.0.1:180", StringComparison.OrdinalIgnoreCase))
        {
            return descriptor.StaticWebPath;
        }

        if (trimmed.StartsWith("/artcraft/", StringComparison.OrdinalIgnoreCase)
            && !trimmed.Contains("..", StringComparison.Ordinal)
            && !trimmed.Contains('\\', StringComparison.Ordinal))
        {
            return trimmed;
        }

        if (Uri.TryCreate(trimmed, UriKind.Absolute, out var uri)
            && (string.Equals(uri.Scheme, Uri.UriSchemeHttp, StringComparison.OrdinalIgnoreCase)
                || string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase))
            && !string.IsNullOrWhiteSpace(uri.Host))
        {
            return uri.AbsoluteUri;
        }

        return descriptor.StaticWebPath;
    }

    public static string FormatModeLabel(ArtCraftAppDescriptor descriptor, string mode)
    {
        ArgumentNullException.ThrowIfNull(descriptor);
        return Normalize(mode) == WasmUiMode
            ? "WASM Web UI"
            : $"MCP Server ({descriptor.Id}-mcp)";
    }
}

/// <summary>Immutable DDD Aggregate state for the unified <c>CreativeStudioApp</c> (<c>app.creative-studio</c>).</summary>
public sealed record CreativeStudioAppState(
    string ActiveStudioId,
    string ExecutionMode,
    string ActiveDocument,
    string OutputDocument,
    string LastCommandId,
    string LastCommandTitle,
    string PreviewDataUrl,
    string Status,
    string[] LayersOrTracks,
    CreativeStudioHistoryEntry[] History,
    string? WebUrl = null,
    string McpEndpointUri = "neuron://local/mcp/artcraft",
    int[]? HiddenLayerIndices = null,
    string? ActivePreset = null,
    WasmBundleStatus BundleStatus = WasmBundleStatus.Builtin,
    string SearchQuery = "",
    bool IsLoadingBundle = false,
    string? LastError = null)
{
    public CreativeStudioAppState() : this(
        ArtCraftCatalog.HubId,
        CreativeStudioModes.WasmUiMode,
        "/work/project.craft",
        "/work/project.export.png",
        "suite.inspect",
        "Inspect ArtCraft Workspace",
        string.Empty,
        "Creative Studio ready · 17 studios on demand.",
        ["ArtCraft Suite Hub · Connected", "Shared /work Volume · Mounted"],
        [],
        "/artcraft/artcraft/index.html",
        "neuron://local/mcp/artcraft",
        [],
        null,
        WasmBundleStatus.Builtin,
        string.Empty)
    { }

    [Invariant("ActiveStudioId identifies a supported ArtCraft studio."), JsonIgnore]
    public bool ValidActiveStudio => ArtCraftCatalog.TryGet(ActiveStudioId, out _);

    [Invariant(CreativeStudioModes.Invariant), JsonIgnore]
    public bool ValidExecutionMode => CreativeStudioModes.IsValid(ExecutionMode);

    [Invariant("ActiveDocument is non-empty."), JsonIgnore]
    public bool NonEmptyDocument => !string.IsNullOrWhiteSpace(ActiveDocument);

    [Invariant("Edit history is bounded at 10 entries."), JsonIgnore]
    public bool HistoryBounded => (History?.Length ?? 0) <= 10;

    [Invariant("PreviewDataUrl is empty or an inline PNG data URL."), JsonIgnore]
    public bool ValidPngPreview => string.IsNullOrEmpty(PreviewDataUrl) || PreviewDataUrl.StartsWith("data:image/png;base64,", StringComparison.Ordinal);

    public static Rule SupportedStudioRule(string? studioId) => Decision.Rule(
        "unsupported_studio",
        studioId,
        static id => !ArtCraftCatalog.TryGet(id, out _),
        static id => $"'{id}' is not a supported Creative Studio profile.");

    public Rule ValidLayerIndex(int index) => Decision.Rule(
        "layer_out_of_range",
        (Index: index, Count: EffectiveLayers.Length),
        static x => x.Index < 0 || x.Index >= x.Count,
        static x => $"Layer index {x.Index} is outside 0..{x.Count - 1}.");

    private string[] EffectiveLayers => LayersOrTracks is { Length: > 0 }
        ? LayersOrTracks
        : ArtCraftCatalog.Get(ActiveStudioId).DefaultLayersOrTracks;

    public Decision<CreativeStudioAppState> SwitchStudio(
        [Sample("photocraft", "filmcraft", "vectorcraft", "deckcraft", "gridcraft", "unknown-studio")] string studioId)
    {
        if (Decision.Check("switch-studio", SupportedStudioRule(studioId)) is { } refusal) { return refusal; }
        var descriptor = ArtCraftCatalog.Get(studioId);
        return Decision.Accept(For(descriptor.Id, ExecutionMode, History));
    }

    public Decision<CreativeStudioAppState> SwitchExecutionMode(
        [Sample("wasm-ui", "mcp", "native-linux")] string mode)
        => CreativeStudioModes.Switch(this, mode, static (state, next) => state with
        {
            ExecutionMode = next,
            Status = $"Switched {ArtCraftCatalog.Get(state.ActiveStudioId).Title} execution backend to {next}.",
        });

    public Decision<CreativeStudioAppState> ToggleLayerByIndex([Sample(0, 1, 9)] int index)
    {
        if (Decision.Check("toggle-layer", ValidLayerIndex(index)) is { } refusal) { return refusal; }

        var baseLayers = EffectiveLayers;
        var hiddenSet = (HiddenLayerIndices ?? []).ToHashSet();
        var nowHidden = hiddenSet.Add(index);
        if (!nowHidden) { hiddenSet.Remove(index); }

        var updatedLayers = baseLayers.Select((layer, idx) =>
        {
            var clean = layer.StartsWith("[Hidden] ", StringComparison.Ordinal) ? layer["[Hidden] ".Length..] : layer;
            return hiddenSet.Contains(idx) ? $"[Hidden] {clean}" : clean;
        }).ToArray();

        var currentHistory = History ?? [];
        var entry = new CreativeStudioHistoryEntry(
            $"edit-{currentHistory.Length + 1}",
            ActiveStudioId,
            "layer.toggleVisibility",
            $"{(nowHidden ? "Hide" : "Show")} Layer {index + 1}",
            ExecutionMode,
            OutputDocument);

        return Decision.Accept(this with
        {
            LayersOrTracks = updatedLayers,
            HiddenLayerIndices = [.. hiddenSet.Order()],
            LastCommandId = entry.CommandId,
            LastCommandTitle = entry.Title,
            Status = $"{(nowHidden ? "Hid" : "Revealed")} layer {index + 1} ({updatedLayers[index]})",
            History = [.. currentHistory.TakeLast(9), entry],
        });
    }

    [IgnoreExplore]
    public CreativeStudioAppState ApplyCommandOutcome(CreativeStudioCommandOutcome outcome, string? activePreset = null)
    {
        ArgumentNullException.ThrowIfNull(outcome);
        if (!outcome.IsValidCommand)
        {
            return this with
            {
                ActiveStudioId = outcome.StudioId,
                ExecutionMode = outcome.ExecutionMode,
                LastCommandId = outcome.CommandId,
                LastCommandTitle = outcome.CommandTitle,
                Status = outcome.Summary,
            };
        }

        var currentHistory = History ?? [];
        var entry = new CreativeStudioHistoryEntry(
            $"edit-{currentHistory.Length + 1}",
            outcome.StudioId,
            outcome.CommandId,
            outcome.CommandTitle,
            outcome.ExecutionMode,
            outcome.OutputDocument);

        return this with
        {
            ActiveStudioId = outcome.StudioId,
            ExecutionMode = outcome.ExecutionMode,
            ActiveDocument = outcome.InputDocument,
            OutputDocument = outcome.OutputDocument,
            LastCommandId = outcome.CommandId,
            LastCommandTitle = outcome.CommandTitle,
            PreviewDataUrl = outcome.PreviewDataUrl ?? string.Empty,
            Status = outcome.Summary,
            LayersOrTracks = outcome.LayersOrTracks,
            HiddenLayerIndices = [],
            ActivePreset = activePreset ?? ActivePreset,
            History = [.. currentHistory.TakeLast(9), entry],
        };
    }

    public static CreativeStudioAppState For(
        string studioId,
        string? executionMode = null,
        CreativeStudioHistoryEntry[]? history = null,
        string? cacheRoot = null)
    {
        var descriptor = ArtCraftCatalog.Get(studioId);
        var mode = string.IsNullOrWhiteSpace(executionMode)
            ? CreativeStudioModes.WasmUiMode
            : CreativeStudioModes.Normalize(executionMode);
        var bundleStatus = ArtCraftWasmBundleManager.GetBundleStatus(descriptor, cacheRoot);

        return new CreativeStudioAppState(
            descriptor.Id,
            mode,
            descriptor.DefaultDocument,
            descriptor.DefaultOutputDocument,
            descriptor.DefaultCommandId,
            $"Ready · {descriptor.Title}",
            string.Empty,
            mode == CreativeStudioModes.WasmUiMode
                ? $"{descriptor.Title} WASM Studio ready ({bundleStatus})."
                : $"{descriptor.Title} MCP Studio ready.",
            descriptor.DefaultLayersOrTracks,
            history ?? [],
            descriptor.StaticWebPath,
            descriptor.McpEndpointUri,
            [],
            null,
            bundleStatus);
    }
}
