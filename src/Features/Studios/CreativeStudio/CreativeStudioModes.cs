using DigitalBrain.Rules;
using IntoChat.OS.Modules.ArtCraft;
using IntoChat.OS.UI;

namespace IntoChat.CreativeStudio;

public sealed record CreativeStudioHistoryEntry(
    string Id,
    string StudioId,
    string CommandId,
    string Title,
    string ExecutionMode,
    string OutputDocument);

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
        return Normalize(mode) == WasmUiMode ? "WASM Web UI" : $"MCP Server ({descriptor.Id}-mcp)";
    }
}
