using DigitalBrain.Log;
using IntoChat.OS.Modules.ArtCraft;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace IntoChat.OS.Modules.Apps;

public static partial class ArtCraftEngineRunner
{
    private static readonly (string[] Terms, string CmdId, string Title, string DefaultJson, string Suffix, string[] Layers)[] PhotoCommands =
    [
        (["remove background", "remove-background", "background removal", "remove the background", "cutout", "layer.removeBackground"],
            "layer.removeBackground", "Remove Background (AI Subject Alpha Mask)", "{\"featherPx\":1,\"output\":\"layer-mask\"}", "nobg.png",
            ["Subject Cutout (Alpha Mask · 100%)", "Original Background (Hidden · 0%)"]),
        (["select subject", "select.subject"],
            "select.subject", "Select Subject (Marching Ants Selection)", "{\"refineEdge\":true}", "subject.png",
            ["Active Selection (Subject Contour)", "Background Layer (Locked · 100%)"]),
        (["select sky", "select.sky"],
            "select.sky", "Select Sky", "{}", "sky.png",
            ["Sky Selection Mask (Active)", "Foreground Landscape (100%)"]),
        (["desaturate", "grayscale", "black and white", "monochrome", "image.adjustments.desaturate"],
            "image.adjustments.desaturate", "Desaturate (Monochrome Tonemap)", "{}", "mono.png",
            ["Desaturate Adjustment (Luminance · 100%)", "Base Raster Layer (100%)"]),
        (["warm", "vintage", "golden hour", "sepia", "preset.warm"],
            "preset.warm", "Apply Warm Cinema Filter Preset", "{\"temperature\":18,\"tint\":4,\"contrast\":8}", "warm.png",
            ["Warm Cinema LUT Adjustment (100% · Soft Light)", "Base Raster Layer (100%)"]),
        (["vivid", "pop", "vibrance", "saturate", "preset.vivid"],
            "preset.vivid", "Apply Vivid Studio Filter Preset", "{\"vibrance\":28,\"clarity\":14}", "vivid.png",
            ["Vivid Studio Adjustment (100% · Normal)", "Base Raster Layer (100%)"]),
        (["flip", "mirror", "image.imageRotation.flipCanvasHorizontal"],
            "image.imageRotation.flipCanvasHorizontal", "Flip Canvas Horizontal", "{}", "flipped.png",
            ["Flipped Composite Layer (100%)"]),
        (["rotate", "90cw", "image.imageRotation.90cw"],
            "image.imageRotation.90cw", "Rotate Canvas 90° Clockwise", "{}", "rot90.png",
            ["Rotated Canvas Layer (90° CW · 100%)"]),
    ];

    private static readonly (string[] Terms, string CmdId, string Title, string DefaultJson, string Suffix, string[] Tracks)[] FilmCommands =
    [
        (["lumetri", "color", "grade", "color.lumetri.auto"],
            "color.lumetri.auto", "Lumetri Color Auto Grade (Cinema Teal/Orange)", "{\"temperature\":8,\"contrast\":14,\"saturation\":108}", "graded.mp4",
            ["V2 · Adjustment Layer (Lumetri Cinema Grade)", "V1 · A-Roll Main Camera", "A1 · Dialogue Stem"]),
        (["trim", "ripple", "timeline.rippleTrim"],
            "timeline.rippleTrim", "Ripple Trim Out-Point (-24 frames)", "{\"track\":\"V1\",\"deltaFrames\":-24}", "trimmed.mp4",
            ["V1 · A-Roll Clip 1 (Ripple Trimmed)", "A1 · Master Stereo Mix"]),
        (["export", "render", "mp4", "sequence.exportMp4"],
            "sequence.exportMp4", "Export Sequence (H.264 1080p60 MP4)", "{\"preset\":\"h264-1080p60\",\"bitrateMbps\":18}", "1080p60.mp4",
            ["V2 · Lower Third Title Overlay", "V1 · Master Edit Sequence (Rendered 1080p60)", "A1 · Master Stereo Bus"]),
        (["razor", "split", "cut", "timeline", "clip", "playhead", "00:", ShippedApps.FilmCraft, "videocraft", "timeline.razor"],
            "timeline.razor", "Razor Split Clip at Playhead (00:00:03:12)", "{\"timecode\":\"00:00:03:12\",\"track\":\"V1\"}", "cut.mp4",
            ["V1 · Clip 1A (00:00:00:00 -> 00:00:03:12)", "V1 · Clip 1B [Split] (00:00:03:12 -> 00:00:12:00)", "A1 · Synced Dialogue Track"]),
    ];

    public const string McpMode = "mcp";
    public const string WasmUiMode = "wasm-ui";

    public static string NormalizeMode(string? mode) => mode?.Trim().ToLowerInvariant() switch
    {
        "wasm" or WasmUiMode or "web" => WasmUiMode,
        _ => McpMode,
    };

    public static bool TryResolvePhotoCraftCommand(
        string? instructionOrCommand,
        string? explicitParamsJson,
        string? currentDocument,
        out (string CommandId, string Title, string ParamsJson, string InputDoc, string OutputDoc, string[] Layers) resolved)
    {
        var extracted = string.IsNullOrWhiteSpace(instructionOrCommand) ? null : ExtractFileName(instructionOrCommand);
        var doc = EnsureWorkPath(extracted ?? (string.IsNullOrWhiteSpace(currentDocument) ? "/work/portrait.png" : currentDocument.Trim()));
        if (string.IsNullOrWhiteSpace(instructionOrCommand))
        {
            resolved = ("clarification.required", "Clarification Required", "{}", doc, string.Empty, []);
            return false;
        }

        var raw = instructionOrCommand.Trim();
        var stem = NonEmptyStem(doc, "canvas");

        if (ContainsAny(raw, "gradient", "layer.newFillLayer.gradient", "poster", "sunset", "512x512", "new canvas", "create image"))
        {
            resolved = (
                "layer.newFillLayer.gradient",
                "New Fill Layer: Gradient (Blue -> Orange)",
                DefaultJson(explicitParamsJson, "{\"width\":512,\"height\":512,\"from\":\"#2563EB\",\"to\":\"#F97316\",\"angle\":135,\"style\":\"linear\"}"),
                "/work/gradient-512x512.psd",
                "/work/gradient-512x512.png",
                ["Gradient Fill 1 (#2563EB -> #F97316 · 135°)", "Canvas 512x512 (Background)"]);
            return true;
        }

        foreach (var entry in PhotoCommands)
        {
            if (ContainsAny(raw, entry.Terms))
            {
                resolved = (entry.CmdId, entry.Title, DefaultJson(explicitParamsJson, entry.DefaultJson), doc, $"/work/{stem}.{entry.Suffix}", entry.Layers);
                return true;
            }
        }

        var hasImageContext = (extracted is not null && IsImageExtension(extracted))
            || ContainsAny(raw, ShippedApps.PhotoCraft, "photo", "image", "canvas");

        if (ContainsAny(raw, "layer.", "image.adjustments.")
            || (hasImageContext && ContainsAny(raw, "adjust", "resize", "crop", "blur", "sharpen", "brightness", "contrast", "levels", "curves", "mask", "edit")))
        {
            resolved = (
                "image.adjustments.levels",
                $"Adjust Levels & Tone ({stem})",
                DefaultJson(explicitParamsJson, "{\"auto\":true}"),
                doc,
                $"/work/{stem}.adjusted.png",
                ["Levels Adjustment Layer (Auto Tone · 100%)", "Source Layer (100%)"]);
            return true;
        }

        resolved = ("clarification.required", "Clarification Required", "{}", doc, string.Empty, []);
        return false;
    }

    public static bool IsExplicitPhotoCraftCommand(string? instructionOrCommand)
        => TryResolvePhotoCraftCommand(instructionOrCommand, null, null, out _);

    public static bool IsExplicitFilmCraftCommand(string? instructionOrCommand)
        => TryResolveFilmCraftCommand(instructionOrCommand, null, null, out _);

    public static bool TryResolveFilmCraftCommand(
        string? instructionOrCommand,
        string? explicitParamsJson,
        string? currentSequence,
        out (string CommandId, string Title, string ParamsJson, string InputDoc, string OutputDoc, string[] Tracks) resolved)
    {
        var extracted = string.IsNullOrWhiteSpace(instructionOrCommand) ? null : ExtractFileName(instructionOrCommand);
        var doc = EnsureWorkPath(extracted ?? (string.IsNullOrWhiteSpace(currentSequence) ? "/work/launch-trailer.fcproj" : currentSequence.Trim()));
        if (string.IsNullOrWhiteSpace(instructionOrCommand))
        {
            resolved = ("clarification.required", "Clarification Required", "{}", doc, string.Empty, []);
            return false;
        }

        var raw = instructionOrCommand.Trim();
        var stem = NonEmptyStem(doc, "sequence");

        foreach (var entry in FilmCommands)
        {
            if (ContainsAny(raw, entry.Terms))
            {
                resolved = (entry.CmdId, entry.Title, DefaultJson(explicitParamsJson, entry.DefaultJson), doc, $"/work/{stem}.{entry.Suffix}", entry.Tracks);
                return true;
            }
        }

        resolved = ("clarification.required", "Clarification Required", "{}", doc, string.Empty, []);
        return false;
    }

    internal static async Task<ArtCraftEngineResult> ExecuteAsync(
        string app,
        string? instructionOrCommand,
        string? explicitParamsJson,
        string? currentDocument,
        string executionMode,
        IArtCraftStudio? studio,
        Action<Exception, string>? onRecoverableError = null,
        BrainWorkspaceFiles? vfs = null,
        ILogger? logger = null)
    {
        var log = logger ?? NullLogger.Instance;
        var descriptor = ArtCraftCatalog.Get(app);
        var mode = NormalizeMode(executionMode);
        var (command, clarification) = await ResolveCommandAsync(descriptor, instructionOrCommand, explicitParamsJson, currentDocument, vfs, onRecoverableError, log).ConfigureAwait(true);
        if (clarification is not null)
        {
            return new ArtCraftEngineResult(
                descriptor.Id, mode, "clarification.required", "Clarification Required", "{}",
                command.InputDoc, string.Empty, clarification, string.Empty, [],
                IsValidCommand: false, OutputNeuronUri: null);
        }

        return await RunViaStudioAsync(descriptor, mode, command, studio, onRecoverableError, vfs, log).ConfigureAwait(true);
    }

    private readonly record struct StudioCommand(
        string Id, string Title, string ParamsJson, string InputDoc, string OutputDoc, string[] LayersOrTracks, string InputLabel);

    private static async Task<(StudioCommand Command, string? Clarification)> ResolveCommandAsync(
        ArtCraftAppDescriptor descriptor,
        string? instructionOrCommand,
        string? explicitParamsJson,
        string? currentDocument,
        BrainWorkspaceFiles? vfs,
        Action<Exception, string>? onRecoverableError,
        ILogger log)
    {
        if (descriptor.Id is ShippedApps.PhotoCraft or ShippedApps.FilmCraft)
        {
            var isVideo = descriptor.Id == ShippedApps.FilmCraft;
            var current = await ResolveInputDocumentFromVfsAsync(instructionOrCommand, currentDocument, vfs, isVideo, onRecoverableError, log).ConfigureAwait(true);
            var recognized = isVideo
                ? TryResolveFilmCraftCommand(instructionOrCommand, explicitParamsJson, current, out var resolved)
                : TryResolvePhotoCraftCommand(instructionOrCommand, explicitParamsJson, current, out resolved);

            var inputLabel = isVideo ? "Sequence" : "Input";
            if (!recognized)
            {
                return (new(resolved.CommandId, resolved.Title, "{}", resolved.InputDoc, string.Empty, [], inputLabel),
                    $"Unrecognized {descriptor.Id} command '{instructionOrCommand}'. Specify a valid operation and target file in Files.");
            }

            var isNewGradient = resolved.CommandId == "layer.newFillLayer.gradient";
            var inputDoc = vfs is not null && !isNewGradient
                ? await TryResolveExactVfsPathAsync(resolved.InputDoc, vfs, $"{descriptor.Title} input file", onRecoverableError, log).ConfigureAwait(true)
                : resolved.InputDoc;
            return (new(resolved.CommandId, resolved.Title, resolved.ParamsJson, inputDoc, resolved.OutputDoc, resolved.Tracks, inputLabel), null);
        }

        var studioInput = await ResolveStudioInputDocumentAsync(descriptor, instructionOrCommand, currentDocument, vfs, onRecoverableError, log).ConfigureAwait(true);
        if (string.IsNullOrWhiteSpace(instructionOrCommand))
        {
            return (new("clarification.required", "Clarification Required", "{}", studioInput, string.Empty, [], "Input"),
                $"Specify a {descriptor.Title} command or instruction.");
        }

        var raw = instructionOrCommand.Trim();
        var isDotCommand = raw.Contains('.', StringComparison.Ordinal) && !raw.Contains(' ', StringComparison.Ordinal);
        var stem = NonEmptyStem(studioInput, descriptor.Id);
        var outExt = Path.GetExtension(descriptor.DefaultOutputDocument);
        return (new(
            isDotCommand ? raw : descriptor.DefaultCommandId,
            isDotCommand ? $"{descriptor.Title} · {raw}" : descriptor.DefaultCommandTitle,
            DefaultJson(explicitParamsJson, descriptor.DefaultParametersJson),
            studioInput,
            $"/work/{stem}.processed{(string.IsNullOrWhiteSpace(outExt) ? ".out" : outExt)}",
            descriptor.DefaultLayersOrTracks,
            "Input"), null);
    }

    private static async Task<ArtCraftEngineResult> RunViaStudioAsync(
        ArtCraftAppDescriptor descriptor,
        string mode,
        StudioCommand command,
        IArtCraftStudio? studio,
        Action<Exception, string>? onRecoverableError,
        BrainWorkspaceFiles? vfs,
        ILogger log)
    {
        var (cmdId, title, paramsJson, inputDoc, outputDoc, layersOrTracks, inputLabel) = command;
        if (studio is null)
        {
            return Failure(descriptor, mode, command,
                $"{descriptor.Title} MCP server '{descriptor.Id}-mcp' is not connected. Connect {descriptor.Title} in Settings to run '{cmdId}'.");
        }

        StudioEditResult edited;
        try
        {
            edited = await studio.EditDocument(descriptor.Id, inputDoc, cmdId, paramsJson, outputDoc).ConfigureAwait(true);
        }
        catch (Exception error) when (error is not OperationCanceledException
            && (error.Message.Contains("no MCP server", StringComparison.OrdinalIgnoreCase)
                || error.Message.Contains("not connected", StringComparison.OrdinalIgnoreCase)
                || error.Message.Contains("No neuron class", StringComparison.OrdinalIgnoreCase)))
        {
            LogStudioUnavailable(log, error, descriptor.Title);
            onRecoverableError?.Invoke(error, $"{descriptor.Title} studio session is not available.");
            return Failure(descriptor, mode, command,
                $"{descriptor.Title} MCP server '{descriptor.Id}-mcp' is not connected. Connect {descriptor.Title} in Settings to run '{cmdId}'.");
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            LogMcpExecutionFailed(log, error, descriptor.Title);
            onRecoverableError?.Invoke(error, $"{descriptor.Title} MCP execution failed.");
            return Failure(descriptor, mode, command, $"{descriptor.Title} execution failed: {error.Message}");
        }

        string? outputNeuronUri = null;
        if (vfs is not null && !string.IsNullOrWhiteSpace(edited.OutputDocument))
        {
            try
            {
                outputNeuronUri = await vfs.Located(edited.OutputDocument).ConfigureAwait(true);
            }
            catch (Exception error) when (error is not OperationCanceledException)
            {
                LogOutputVerifyFailed(log, error, descriptor.Title);
                onRecoverableError?.Invoke(error, $"Could not verify {descriptor.Title} output artifact in the workspace.");
            }
        }

        var summary = $"Executed `{cmdId}` ({title}) via **MCP Server ({descriptor.Id}-mcp)** · {inputLabel}: `{edited.InputDocument}` -> Output: `{edited.OutputDocument}`";
        return new ArtCraftEngineResult(
            descriptor.Id, mode, cmdId, title, paramsJson, edited.InputDocument, edited.OutputDocument,
            summary, edited.PreviewDataUrl, layersOrTracks,
            IsValidCommand: true, OutputNeuronUri: outputNeuronUri);
    }

    private static ArtCraftEngineResult Failure(ArtCraftAppDescriptor descriptor, string mode, StudioCommand command, string summary) => new(
        descriptor.Id, mode, command.Id, command.Title, command.ParamsJson, command.InputDoc, command.OutputDoc,
        summary, string.Empty, command.LayersOrTracks, IsValidCommand: false, OutputNeuronUri: null);

    private static async Task<string> ResolveStudioInputDocumentAsync(
        ArtCraftAppDescriptor descriptor,
        string? instructionOrCommand,
        string? currentDocument,
        BrainWorkspaceFiles? vfs,
        Action<Exception, string>? onRecoverableError,
        ILogger log)
    {
        var extracted = string.IsNullOrWhiteSpace(instructionOrCommand) ? null : ExtractFileName(instructionOrCommand);
        var inputDoc = EnsureWorkPath(extracted ?? (string.IsNullOrWhiteSpace(currentDocument) ? descriptor.DefaultDocument : currentDocument.Trim()));
        if (vfs is null) { return inputDoc; }

        try
        {
            if (await vfs.Located(inputDoc).ConfigureAwait(true) is { } located) { return located; }
            if (string.Equals(inputDoc, descriptor.DefaultDocument, StringComparison.OrdinalIgnoreCase))
            {
                var files = await vfs.Search(null).ConfigureAwait(true);
                if (files.FirstOrDefault(f => descriptor.SupportedExtensions.Any(ext => f.Item.Name.EndsWith(ext, StringComparison.OrdinalIgnoreCase))) is var candidate && candidate.Path is not null)
                {
                    return BrainWorkspaceFiles.Stored(candidate.Path);
                }
            }
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            LogInputResolveFailed(log, error, descriptor.Title);
            onRecoverableError?.Invoke(error, $"Could not resolve {descriptor.Title} input file in the workspace.");
        }

        return inputDoc;
    }

    private static async Task<string> TryResolveExactVfsPathAsync(
        string inputDoc, BrainWorkspaceFiles vfs, string label, Action<Exception, string>? onRecoverableError, ILogger log)
    {
        try
        {
            if (await vfs.Located(inputDoc).ConfigureAwait(true) is { } located) { return located; }
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            LogExactPathResolveFailed(log, error, label);
            onRecoverableError?.Invoke(error, $"Could not resolve {label} in the workspace.");
        }

        return inputDoc;
    }

    private static async Task<string?> ResolveInputDocumentFromVfsAsync(
        string? instructionOrCommand,
        string? currentDocument,
        BrainWorkspaceFiles? vfs,
        bool isVideo,
        Action<Exception, string>? onRecoverableError,
        ILogger log)
    {
        if (vfs is null) { return currentDocument; }

        try
        {
            var extracted = string.IsNullOrWhiteSpace(instructionOrCommand) ? null : ExtractFileName(instructionOrCommand);
            if (!string.IsNullOrWhiteSpace(extracted))
            {
                return await vfs.Located(extracted).ConfigureAwait(true) ?? currentDocument;
            }

            if (!string.IsNullOrWhiteSpace(currentDocument))
            {
                if (await vfs.Located(currentDocument).ConfigureAwait(true) is { } matchedCurrent) { return matchedCurrent; }
                var defaultDoc = isVideo ? "/work/launch-trailer.fcproj" : "/work/portrait.png";
                if (!string.Equals(currentDocument, defaultDoc, StringComparison.OrdinalIgnoreCase)) { return currentDocument; }
            }

            var files = await vfs.Search(null).ConfigureAwait(true);
            if (files.FirstOrDefault(f => isVideo ? IsVideoExtension(f.Item.Name) : IsImageExtension(f.Item.Name)) is var candidate && candidate.Path is not null)
            {
                return BrainWorkspaceFiles.Stored(candidate.Path);
            }
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            log.LogSwallowed(error, "Could not inspect the workspace for studio input resolution.");
            onRecoverableError?.Invoke(error, "Could not inspect the workspace for studio input resolution.");
        }

        return currentDocument;
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "{Title} studio session is not available.")]
    private static partial void LogStudioUnavailable(ILogger logger, Exception error, string title);

    [LoggerMessage(Level = LogLevel.Warning, Message = "{Title} MCP execution failed.")]
    private static partial void LogMcpExecutionFailed(ILogger logger, Exception error, string title);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Could not verify {Title} output artifact in the workspace.")]
    private static partial void LogOutputVerifyFailed(ILogger logger, Exception error, string title);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Could not resolve {Title} input file in the workspace.")]
    private static partial void LogInputResolveFailed(ILogger logger, Exception error, string title);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Could not resolve {Label} in the workspace.")]
    private static partial void LogExactPathResolveFailed(ILogger logger, Exception error, string label);

    public static string? ExtractFileName(string text)
    {
        if (string.IsNullOrWhiteSpace(text)) { return null; }
        foreach (var rawToken in text.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var token = rawToken.Trim('"', '\'', ',', ';', '(', ')', '[', ']', '`', '@');
            if (IsImageExtension(token) || IsVideoExtension(token) || ArtCraftCatalog.FindByExtension(token) is not null)
            {
                if (token.StartsWith("neuron://", StringComparison.OrdinalIgnoreCase))
                {
                    var lastSlash = token.LastIndexOf('/');
                    return lastSlash >= 0 && lastSlash + 1 < token.Length ? token[(lastSlash + 1)..] : token;
                }
                return token;
            }
        }
        return null;
    }

    public static bool IsImageExtension(string pathOrName)
        => HasAnyExtension(pathOrName, ".png", ".jpg", ".jpeg", ".webp", ".psd");

    public static bool IsVideoExtension(string pathOrName)
        => HasAnyExtension(pathOrName, ".mp4", ".mov", ".fcproj");

    private static bool HasAnyExtension(string pathOrName, params string[] extensions)
        => extensions.Any(ext => pathOrName.EndsWith(ext, StringComparison.OrdinalIgnoreCase));

    private static string EnsureWorkPath(string path) => path.StartsWith('/') ? path : "/work/" + path;

    private static string NonEmptyStem(string path, string fallback)
    {
        var stem = Path.GetFileNameWithoutExtension(path);
        return string.IsNullOrWhiteSpace(stem) ? fallback : stem;
    }

    private static string DefaultJson(string? explicitJson, string fallback)
        => string.IsNullOrWhiteSpace(explicitJson) ? fallback : explicitJson!;

    private static bool ContainsAny(string text, params string[] terms)
        => terms.Any(term => text.Contains(term, StringComparison.OrdinalIgnoreCase));
}
