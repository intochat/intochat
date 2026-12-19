using System.Collections.Frozen;
using DigitalBrain;
using IntoChat.OS.Modules.Mcp;
using IntoChat.OS.Modules.Tools;
using IBrain = DigitalBrain.IBrain;

namespace IntoChat.OS.Modules.ArtCraft;

internal sealed class McpStudioBackend(
    BrainId brainId,
    IBrain brain,
    StudioId studio,
    ArtCraftAppDescriptor descriptor,
    string mcpUrl,
    string webPath,
    string workspaceMountRoot) : IStudioBackend
{
    public async Task<ArtCraftSession> OpenAsync(CancellationToken ct)
    {
        var localKey = IMcpToolConnection.KeyOf(studio.Value);
        var fullKey = IMcpToolConnection.NeuronIdOf(brainId, studio.Value).FullKey();
        var connection = brain.Get<IMcpToolConnection>(localKey);
        if (await connection.ReadState(ct) is not { Connected: true } state || state.Url != mcpUrl)
        {
            await connection.ConnectServer(new McpConnectionConfig(mcpUrl, descriptor.Title), ct);
        }
        return new ArtCraftSession(studio.Value, descriptor.Title, fullKey, webPath);
    }

    public async Task<IReadOnlyList<ToolDescriptor>> ListToolsAsync(CancellationToken ct)
    {
        _ = await OpenAsync(ct);
        var connection = brain.Get<IMcpToolConnection>(IMcpToolConnection.KeyOf(studio.Value));
        return (await connection.Tools(ct)).Tools;
    }

    public async Task<ToolResult> RunToolAsync(string toolName, string argsJson, CancellationToken ct)
    {
        _ = await OpenAsync(ct);
        return await InvokeWithReconnectAsync(toolName, argsJson, ct);
    }

    public async Task<StudioEditResult> EditDocumentAsync(DocumentEditSpec edit, CancellationToken ct)
    {
        var session = await OpenAsync(ct);
        var protocol = StudioProtocols.For(session.App);
        var storedInput = ArtCraftWorkspaceMount.ToStoredPath(edit.DocumentPath);
        var storedOutput = string.IsNullOrWhiteSpace(edit.OutputPath)
            ? $"/work/{Path.GetFileNameWithoutExtension(storedInput)}.edited.{descriptor.OutputFormat}"
            : ArtCraftWorkspaceMount.ToStoredPath(edit.OutputPath);
        var containerInput = ArtCraftWorkspaceMount.ToContainerPath(brainId, storedInput, workspaceMountRoot);
        var containerOutput = ArtCraftWorkspaceMount.ToContainerPath(brainId, storedOutput, workspaceMountRoot);
        var openedDocId = await OpenOrCreateCanvasAsync(protocol, edit.CommandId, storedInput, containerInput, ct);
        await ExecuteCommandAsync(protocol, edit.CommandId, edit.ParamsJson, ct);
        var previewUrl = await CapturePreviewAsync(protocol, ct);
        await SaveDocumentAsync(protocol, openedDocId, storedOutput, containerOutput, ct);
        return new StudioEditResult(session.App, edit.CommandId, storedInput, storedOutput, previewUrl);
    }

    private async Task<int?> OpenOrCreateCanvasAsync(StudioMcpProtocol protocol, string commandId, string storedInput, string containerInput, CancellationToken ct)
    {
        if (protocol.SyntheticCanvasCommandId is not null && string.Equals(commandId, protocol.SyntheticCanvasCommandId, StringComparison.Ordinal))
        {
            var createResult = await InvokeWithReconnectAsync("doc_new", StudioJsonPayloads.BuildNewCanvas(512, 512, "Gradient"), ct);
            if (createResult.IsError) { throw new InvalidOperationException($"{descriptor.Title} could not create canvas: {createResult.Text}"); }
            return StudioJsonPayloads.TryExtractDocumentId(createResult.Text);
        }
        if (protocol.OpenTool is null) { return null; }
        var openPayload = protocol.OpenMode == OpenArgumentMode.PathsArray
            ? StudioJsonPayloads.BuildPathsArray(containerInput)
            : StudioJsonPayloads.BuildPath(containerInput);
        var openResult = await InvokeWithReconnectAsync(protocol.OpenTool, openPayload, ct);
        if (openResult.IsError) { throw new InvalidOperationException($"{descriptor.Title} could not open '{storedInput}': {openResult.Text}"); }
        return StudioJsonPayloads.TryExtractDocumentId(openResult.Text);
    }

    private async Task ExecuteCommandAsync(StudioMcpProtocol protocol, string commandId, string paramsJson, CancellationToken ct)
    {
        var commandResult = await InvokeWithReconnectAsync(protocol.RunTool, StudioJsonPayloads.BuildStudioCommand(protocol.CommandField, commandId, paramsJson), ct);
        if (commandResult.IsError) { throw new InvalidOperationException($"{descriptor.Title} command '{commandId}' failed: {commandResult.Text}"); }
    }

    private async Task<string> CapturePreviewAsync(StudioMcpProtocol protocol, CancellationToken ct)
    {
        if (protocol.PreviewTool is null) { return string.Empty; }
        var previewPayload = protocol.PreviewFormat is { } fmt ? StudioJsonPayloads.BuildPreviewFormat(fmt) : "{}";
        return ArtCraftStudioNeuron.FormatPreviewDataUrl(await InvokeWithReconnectAsync(protocol.PreviewTool, previewPayload, ct));
    }

    private async Task SaveDocumentAsync(StudioMcpProtocol protocol, int? openedDocId, string storedOutput, string containerOutput, CancellationToken ct)
    {
        if (protocol.SaveTool is null) { return; }
        var outputFormat = Path.GetExtension(storedOutput).TrimStart('.').ToLowerInvariant();
        if (string.IsNullOrWhiteSpace(outputFormat)) { outputFormat = descriptor.OutputFormat; }
        var savePayload = protocol.SaveMode switch
        {
            SaveArgumentMode.DocIdAndPath => StudioJsonPayloads.BuildDocSave(openedDocId ?? 1, containerOutput),
            SaveArgumentMode.PathAndFormat => StudioJsonPayloads.BuildFormatSave(containerOutput, outputFormat),
            _ => StudioJsonPayloads.BuildPath(containerOutput),
        };
        var saveResult = await InvokeWithReconnectAsync(protocol.SaveTool, savePayload, ct);
        if (saveResult.IsError) { throw new InvalidOperationException($"{descriptor.Title} could not save '{storedOutput}': {saveResult.Text}"); }
    }

    private async Task<ToolResult> InvokeWithReconnectAsync(string toolName, string argsJson, CancellationToken ct)
    {
        var connection = brain.Get<IMcpToolConnection>(IMcpToolConnection.KeyOf(studio.Value));
        try { return await connection.Run(toolName, argsJson, ct); }
        catch (Exception ex) when (ex is HttpRequestException or IOException or InvalidOperationException)
        {
            await connection.ConnectServer(new McpConnectionConfig(mcpUrl, descriptor.Title), ct);
            return await connection.Run(toolName, argsJson, ct);
        }
    }

    private enum OpenArgumentMode { SinglePath = 0, PathsArray = 1 }

    private enum SaveArgumentMode { PathOnly = 0, PathAndFormat = 1, DocIdAndPath = 2 }

    private sealed record StudioMcpProtocol(
        string? OpenTool,
        string RunTool,
        string CommandField,
        string? PreviewTool,
        string? SaveTool,
        OpenArgumentMode OpenMode = OpenArgumentMode.SinglePath,
        SaveArgumentMode SaveMode = SaveArgumentMode.PathOnly,
        string? PreviewFormat = null,
        string? SyntheticCanvasCommandId = null);

    private static class StudioProtocols
    {
        private static readonly StudioMcpProtocol Default = new("doc_open", "command_run", "id", "render_preview", "doc_save", SaveMode: SaveArgumentMode.PathAndFormat);

        private static readonly FrozenDictionary<string, StudioMcpProtocol> Map = new Dictionary<string, StudioMcpProtocol>(StringComparer.OrdinalIgnoreCase)
        {
            ["photocraft"] = new("doc_open", "command_run", "id", "render_preview", "doc_save", SaveMode: SaveArgumentMode.PathAndFormat, PreviewFormat: "png", SyntheticCanvasCommandId: "layer.newFillLayer.gradient"),
            ["filmcraft"] = new("media_import", "command_run", "id", "render_preview", SaveTool: null, OpenMode: OpenArgumentMode.PathsArray),
            ["vectorcraft"] = new("open_file", "command_run", "id", "render_preview", "export", SaveMode: SaveArgumentMode.PathAndFormat),
            ["figcraft"] = new("open_file", "run_command", "command", "screenshot", "export", SaveMode: SaveArgumentMode.PathAndFormat),
            ["lightcraft"] = new("import", "command_run", "id", "render_preview", "export", OpenMode: OpenArgumentMode.PathsArray),
            ["effectcraft"] = new("open_project", "command_run", "id", "render_preview", "save_project"),
            ["designcraft"] = new("open_document", "execute", "command", "render_page", "save_document"),
            ["pdfcraft"] = new("doc_open", "command_run", "id", "render_preview", "doc_save", SaveMode: SaveArgumentMode.DocIdAndPath),
            ["wordcraft"] = new("open_document", "execute", "command", "render_page", "save_document"),
            ["soundcraft"] = new("open_session", "execute", "command", "screenshot", "bounce_mix"),
            ["deckcraft"] = new("open_presentation", "run_command", "command", "render_slide", "export", SaveMode: SaveArgumentMode.PathAndFormat),
            ["cadcraft"] = new("open", "execute", "command", "render", "save"),
            ["gridcraft"] = new("open_workbook", "execute_command", "command", PreviewTool: null, "save_workbook"),
            ["texturecraft"] = new("project_open", "command_run", "id", "viewport_screenshot", "project_save"),
            ["materialcraft"] = new("package_open", "command_run", "id", "view_screenshot", "material_export"),
        }.ToFrozenDictionary(StringComparer.OrdinalIgnoreCase);

        public static StudioMcpProtocol For(string studioId) => Map.TryGetValue(studioId, out var protocol) ? protocol : Default;
    }
}
