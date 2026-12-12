using DigitalBrain.Log;
using IntoChat.OS.Modules.ArtCraft;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace IntoChat.OS.Modules.Apps;

/// <summary>
/// Thin, catalog-driven execution helper delegating every studio command directly to <see cref="IArtCraftStudio.EditDocument"/>
/// with zero per-app regex duplication.
/// </summary>
public static class ArtCraftEngineRunner
{
    public const string McpMode = "mcp";
    public const string WasmUiMode = "wasm-ui";

    public static string NormalizeMode(string? mode) => mode?.Trim().ToLowerInvariant() switch
    {
        "wasm" or WasmUiMode or "web" => WasmUiMode,
        _ => McpMode,
    };

    internal static async Task<ArtCraftEngineResult> ExecuteAsync(
        string app,
        string? instructionOrCommand,
        string? explicitParamsJson,
        string? currentDocument,
        string executionMode,
        IArtCraftStudio? studio,
        BrainWorkspaceFiles? vfs = null,
        ILogger? logger = null)
    {
        var log = logger ?? NullLogger.Instance;
        var descriptor = ArtCraftCatalog.Get(app);
        var mode = NormalizeMode(executionMode);
        var inputDoc = await ResolveInputDocumentAsync(descriptor, currentDocument, vfs, log).ConfigureAwait(true);

        if (string.IsNullOrWhiteSpace(instructionOrCommand))
        {
            return new ArtCraftEngineResult(
                descriptor.Id, mode, "clarification.required", "Clarification Required", "{}",
                inputDoc, string.Empty, $"Specify a {descriptor.Title} command or instruction.", string.Empty, [],
                IsValidCommand: false, OutputNeuronUri: null);
        }

        var raw = instructionOrCommand.Trim();
        var (commandId, commandTitle) = ResolveCommandIdentity(descriptor, raw);
        var paramsJson = string.IsNullOrWhiteSpace(explicitParamsJson) ? descriptor.DefaultParametersJson : explicitParamsJson!;
        var stem = Path.GetFileNameWithoutExtension(inputDoc);
        if (string.IsNullOrWhiteSpace(stem)) { stem = descriptor.Id; }
        var outExt = Path.GetExtension(descriptor.DefaultOutputDocument);
        var outputDoc = $"/work/{stem}.processed{(string.IsNullOrWhiteSpace(outExt) ? ".out" : outExt)}";

        if (studio is null)
        {
            return Failure(descriptor, mode, commandId, commandTitle, paramsJson, inputDoc, outputDoc,
                $"{descriptor.Title} MCP server '{descriptor.Id}-mcp' is not connected. Connect {descriptor.Title} in Settings to run '{commandId}'.");
        }

        StudioEditResult edited;
        try
        {
            edited = await studio.EditDocument(descriptor.Id, inputDoc, commandId, paramsJson, outputDoc).ConfigureAwait(true);
        }
        catch (Exception error) when (error is not OperationCanceledException
            && (error.Message.Contains("no MCP server", StringComparison.OrdinalIgnoreCase)
                || error.Message.Contains("not connected", StringComparison.OrdinalIgnoreCase)
                || error.Message.Contains("No neuron class", StringComparison.OrdinalIgnoreCase)))
        {
            log.LogSwallowed(error, $"{descriptor.Title} studio session is not available");
            return Failure(descriptor, mode, commandId, commandTitle, paramsJson, inputDoc, outputDoc,
                $"{descriptor.Title} MCP server '{descriptor.Id}-mcp' is not connected. Connect {descriptor.Title} in Settings to run '{commandId}'.");
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            log.LogSwallowed(error, $"{descriptor.Title} MCP execution failed");
            return Failure(descriptor, mode, commandId, commandTitle, paramsJson, inputDoc, outputDoc,
                $"{descriptor.Title} execution failed: {error.Message}");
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
                log.LogSwallowed(error, $"verifying {descriptor.Title} output artifact");
            }
        }

        var summary = $"Executed `{commandId}` ({commandTitle}) via **MCP Server ({descriptor.Id}-mcp)** · Input: `{edited.InputDocument}` -> Output: `{edited.OutputDocument}`";
        return new ArtCraftEngineResult(
            descriptor.Id, mode, commandId, commandTitle, paramsJson, edited.InputDocument, edited.OutputDocument,
            summary, edited.PreviewDataUrl, descriptor.DefaultLayersOrTracks,
            IsValidCommand: true, OutputNeuronUri: outputNeuronUri);
    }

    private static (string CommandId, string Title) ResolveCommandIdentity(ArtCraftAppDescriptor descriptor, string raw)
    {
        if (!raw.Contains(' ', StringComparison.Ordinal) && raw.Contains('.', StringComparison.Ordinal))
        {
            return (raw, $"{descriptor.Title} · {raw}");
        }

        if (descriptor.Id == ShippedApps.PhotoCraft && raw.Contains("remove background", StringComparison.OrdinalIgnoreCase))
        {
            return ("layer.removeBackground", "Remove Background (AI Subject Alpha Mask)");
        }

        return (descriptor.DefaultCommandId, descriptor.DefaultCommandTitle);
    }

    private static async Task<string> ResolveInputDocumentAsync(
        ArtCraftAppDescriptor descriptor,
        string? currentDocument,
        BrainWorkspaceFiles? vfs,
        ILogger log)
    {
        var doc = string.IsNullOrWhiteSpace(currentDocument) ? descriptor.DefaultDocument : currentDocument.Trim();
        if (!doc.StartsWith('/')) { doc = "/work/" + doc; }
        if (vfs is null) { return doc; }

        try
        {
            if (await vfs.Located(doc).ConfigureAwait(true) is { } located)
            {
                return located;
            }
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            log.LogSwallowed(error, $"resolving {descriptor.Title} input document");
        }

        return doc;
    }

    private static ArtCraftEngineResult Failure(
        ArtCraftAppDescriptor descriptor,
        string mode,
        string commandId,
        string title,
        string paramsJson,
        string inputDoc,
        string outputDoc,
        string summary)
        => new(descriptor.Id, mode, commandId, title, paramsJson, inputDoc, outputDoc,
            summary, string.Empty, descriptor.DefaultLayersOrTracks, IsValidCommand: false, OutputNeuronUri: null);
}
