using DigitalBrain.Operations;
using IntoChat.OS.Modules.ArtCraft;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace IntoChat.OS.Modules.Apps;

public static partial class ArtCraftEngineRunner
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
        ILogger? logger = null,
        DigitalBrain.IBrain? brain = null)
    {
        var log = logger ?? NullLogger.Instance;
        var descriptor = ArtCraftCatalog.Get(app);
        var mode = NormalizeMode(executionMode);
        var inputDoc = await ResolveInputDocumentAsync(descriptor, currentDocument, vfs, log, brain).ConfigureAwait(true);
        if (string.IsNullOrWhiteSpace(instructionOrCommand))
        {
            return new ArtCraftEngineResult(
                descriptor.Id, mode, "clarification.required", "Clarification Required", "{}",
                inputDoc, string.Empty, $"Specify a {descriptor.Title} command or instruction.", string.Empty, [],
                IsValidCommand: false, OutputNeuronUri: null);
        }
        return await RunStudioEditAsync(descriptor, instructionOrCommand.Trim(), explicitParamsJson, inputDoc, mode, studio, vfs, log, brain).ConfigureAwait(true);
    }

    private static async Task<ArtCraftEngineResult> RunStudioEditAsync(
        ArtCraftAppDescriptor descriptor, string raw, string? explicitParamsJson, string inputDoc, string mode,
        IArtCraftStudio? studio, BrainWorkspaceFiles? vfs, ILogger log, DigitalBrain.IBrain? brain)
    {
        var (commandId, commandTitle) = ResolveCommandIdentity(descriptor, raw);
        var paramsJson = string.IsNullOrWhiteSpace(explicitParamsJson) ? descriptor.DefaultParametersJson : explicitParamsJson!;
        var outputDoc = BuildOutputPath(descriptor, inputDoc);
        if (studio is null)
        {
            return Failure(descriptor, mode, commandId, commandTitle, paramsJson, inputDoc, outputDoc,
                $"{descriptor.Title} MCP server '{descriptor.Id}-mcp' is not connected. Connect {descriptor.Title} in Settings to run '{commandId}'.");
        }
        var (edited, failure) = await TryEditAsync(descriptor, studio, mode, commandId, commandTitle, paramsJson, inputDoc, outputDoc, log, brain).ConfigureAwait(true);
        if (failure is not null) { return failure; }
        var outputUri = await TryLocateOutputAsync(descriptor, vfs, edited!.OutputDocument, log, brain).ConfigureAwait(true);
        var summary = $"Executed `{commandId}` ({commandTitle}) via **MCP Server ({descriptor.Id}-mcp)** · Input: `{edited.InputDocument}` -> Output: `{edited.OutputDocument}`";
        return new ArtCraftEngineResult(descriptor.Id, mode, commandId, commandTitle, paramsJson, edited.InputDocument, edited.OutputDocument,
            summary, edited.PreviewDataUrl, descriptor.DefaultLayersOrTracks, IsValidCommand: true, OutputNeuronUri: outputUri);
    }

    private static async Task<(StudioEditResult? Edited, ArtCraftEngineResult? Failure)> TryEditAsync(
        ArtCraftAppDescriptor descriptor, IArtCraftStudio studio, string mode, string commandId, string commandTitle,
        string paramsJson, string inputDoc, string outputDoc, ILogger log, DigitalBrain.IBrain? brain)
    {
        try
        {
            return (await studio.EditDocument(descriptor.Id, inputDoc, commandId, paramsJson, outputDoc).ConfigureAwait(true), null);
        }
        catch (Exception error) when (error is not OperationCanceledException && IsUnavailableError(error))
        {
            await FaultedAsync(brain, "artcraft.backend.unavailable", $"{descriptor.Id}.edit", error, log).ConfigureAwait(true);
            return (null, Failure(descriptor, mode, commandId, commandTitle, paramsJson, inputDoc, outputDoc,
                $"{descriptor.Title} MCP server '{descriptor.Id}-mcp' is not connected. Connect {descriptor.Title} in Settings to run '{commandId}'."));
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            await FaultedAsync(brain, "artcraft.execute.failed", $"{descriptor.Id}.edit", error, log).ConfigureAwait(true);
            return (null, Failure(descriptor, mode, commandId, commandTitle, paramsJson, inputDoc, outputDoc,
                $"{descriptor.Title} execution failed: {error.Message}"));
        }
    }

    private static bool IsUnavailableError(Exception error)
        => error.Message.Contains("no MCP server", StringComparison.OrdinalIgnoreCase)
           || error.Message.Contains("not connected", StringComparison.OrdinalIgnoreCase)
           || error.Message.Contains("No neuron class", StringComparison.OrdinalIgnoreCase);

    private static string BuildOutputPath(ArtCraftAppDescriptor descriptor, string inputDoc)
    {
        var stem = Path.GetFileNameWithoutExtension(inputDoc);
        if (string.IsNullOrWhiteSpace(stem)) { stem = descriptor.Id; }
        var outExt = Path.GetExtension(descriptor.DefaultOutputDocument);
        return $"/work/{stem}.processed{(string.IsNullOrWhiteSpace(outExt) ? ".out" : outExt)}";
    }

    private static async Task<string?> TryLocateOutputAsync(
        ArtCraftAppDescriptor descriptor, BrainWorkspaceFiles? vfs, string? outputDocument, ILogger log, DigitalBrain.IBrain? brain)
    {
        if (vfs is null || string.IsNullOrWhiteSpace(outputDocument)) { return null; }
        try { return await vfs.Located(outputDocument).ConfigureAwait(true); }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            await FaultedAsync(brain, "artcraft.artifact.resolve", $"{descriptor.Id}.artifact", error, log).ConfigureAwait(true);
            return null;
        }
    }

    private static (string CommandId, string Title) ResolveCommandIdentity(ArtCraftAppDescriptor descriptor, string raw)
    {
        if (!raw.Contains(' ', StringComparison.Ordinal) && raw.Contains('.', StringComparison.Ordinal))
        {
            return (raw, $"{descriptor.Title} · {raw}");
        }
        return descriptor.Id == ShippedApps.PhotoCraft && raw.Contains("remove background", StringComparison.OrdinalIgnoreCase)
            ? ("layer.removeBackground", "Remove Background (AI Subject Alpha Mask)")
            : (descriptor.DefaultCommandId, descriptor.DefaultCommandTitle);
    }

    private static async Task<string> ResolveInputDocumentAsync(
        ArtCraftAppDescriptor descriptor, string? currentDocument, BrainWorkspaceFiles? vfs, ILogger log, DigitalBrain.IBrain? brain)
    {
        var doc = string.IsNullOrWhiteSpace(currentDocument) ? descriptor.DefaultDocument : currentDocument.Trim();
        if (!doc.StartsWith('/')) { doc = "/work/" + doc; }
        if (vfs is null) { return doc; }
        try
        {
            if (await vfs.Located(doc).ConfigureAwait(true) is { } located) { return located; }
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            await FaultedAsync(brain, "artcraft.input.resolve", $"{descriptor.Id}.input", error, log).ConfigureAwait(true);
        }
        return doc;
    }

    private static async Task FaultedAsync(DigitalBrain.IBrain? brain, string code, string operation, Exception error, ILogger log)
    {
        if (brain is null) { WarnOperation(log, error); return; }
        var detail = error.Message.Length > 500 ? error.Message[..500] : error.Message;
        try { await brain.Publish(new OperationFaulted(operation, code, Retryable: false, detail), CancellationToken.None).ConfigureAwait(true); }
        catch (Exception publishError) when (publishError is not OperationCanceledException and not OutOfMemoryException)
        {
            WarnPublishingFault(log, publishError, operation);
        }
    }

    private static ArtCraftEngineResult Failure(
        ArtCraftAppDescriptor descriptor, string mode, string commandId, string title,
        string paramsJson, string inputDoc, string outputDoc, string summary)
        => new(descriptor.Id, mode, commandId, title, paramsJson, inputDoc, outputDoc,
            summary, string.Empty, descriptor.DefaultLayersOrTracks, IsValidCommand: false, OutputNeuronUri: null);

    [LoggerMessage(Level = LogLevel.Warning, Message = "operation")]
    private static partial void WarnOperation(ILogger logger, Exception exception);

    [LoggerMessage(Level = LogLevel.Warning, Message = "publishing {operation} fault")]
    private static partial void WarnPublishingFault(ILogger logger, Exception exception, string operation);
}
