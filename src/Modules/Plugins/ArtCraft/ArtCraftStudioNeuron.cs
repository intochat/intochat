using System.Text.Json;
using DigitalBrain;
using DigitalBrain.Neurons;
using DigitalBrain.Units;
using IntoChat.OS.Modules.Mcp;
using IntoChat.OS.Modules.Tools;
using Microsoft.Extensions.Options;

namespace IntoChat.OS.Modules.ArtCraft;

[Neuron("artcraft.studio")]
internal sealed class ArtCraftStudioNeuron(IOptions<ArtCraftModuleOptions> options) : Neuron, IArtCraftStudio
{
    private static readonly NativeFigCraftEngine NativeFigCraft = new();

    private readonly record struct StudioProtocol(
        string? OpenTool,
        string RunTool,
        string RunCommandField,
        string? PreviewTool,
        string? SaveTool,
        bool SaveUsesFormat = false,
        bool OpenUsesPathsArray = false);

    private bool UsesNativeFigCraft(StudioId studio, out ArtCraftAppDescriptor descriptor, out string? mcpUrl, out string webPath)
    {
        (descriptor, mcpUrl, webPath) = options.Value.For(studio);
        return mcpUrl is null && string.Equals(studio.Value, "figcraft", StringComparison.OrdinalIgnoreCase);
    }

    public async Task<ArtCraftSession> Open(string app, CancellationToken ct = default)
    {
        var studio = StudioId.Parse(app);
        if (UsesNativeFigCraft(studio, out var descriptor, out var mcpUrl, out var webPath))
        {
            return new ArtCraftSession(
                studio.Value,
                descriptor.Title,
                $"{Id.Brain.Value}/{NativeFigCraftEngine.NativeMcpKeySuffix}",
                webPath);
        }

        if (mcpUrl is null)
        {
            throw new InvalidOperationException($"{descriptor.Title} has no MCP server in this deployment.");
        }

        var localKey = IMcpToolConnection.KeyOf(studio.Value);
        var key = new NeuronId(Id.Brain, "mcp.tool", localKey).FullKey();
        var server = Brain.Get<IMcpToolConnection>(localKey);
        if (await server.ReadState(ct) is not { Connected: true } state || state.Url != mcpUrl)
        {
            await server.ConnectServer(new McpConnectionConfig(mcpUrl, descriptor.Title), ct);
        }

        return new ArtCraftSession(studio.Value, descriptor.Title, key, webPath);
    }

    public async Task<IReadOnlyList<ToolDescriptor>> ListTools(string app, string? filter = null, CancellationToken ct = default)
    {
        var studio = StudioId.Parse(app);
        if (UsesNativeFigCraft(studio, out _, out _, out _))
        {
            var nativeTools = NativeFigCraftEngine.BuiltInTools;
            if (string.IsNullOrWhiteSpace(filter))
            {
                return nativeTools;
            }

            var nativeTerm = filter.Trim();
            return [.. nativeTools.Where(t =>
                t.Name.Contains(nativeTerm, StringComparison.OrdinalIgnoreCase)
                || t.Title.Contains(nativeTerm, StringComparison.OrdinalIgnoreCase)
                || t.Description.Contains(nativeTerm, StringComparison.OrdinalIgnoreCase))];
        }

        var session = await Open(app, ct);
        var server = Brain.Get<IMcpToolConnection>(IMcpToolConnection.KeyOf(session.App));
        var toolSet = await server.Tools(ct);
        if (string.IsNullOrWhiteSpace(filter))
        {
            return toolSet.Tools;
        }

        var term = filter.Trim();
        return [.. toolSet.Tools.Where(t =>
            t.Name.Contains(term, StringComparison.OrdinalIgnoreCase)
            || t.Title.Contains(term, StringComparison.OrdinalIgnoreCase)
            || t.Description.Contains(term, StringComparison.OrdinalIgnoreCase))];
    }

    public async Task<ToolResult> RunTool(string app, string toolName, string argsJson = "{}", CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(toolName);
        var studio = StudioId.Parse(app);
        if (UsesNativeFigCraft(studio, out _, out _, out _))
        {
            return NativeFigCraft.ExecuteTool(
                Id.Brain,
                options.Value.WorkspaceMountRoot,
                toolName,
                string.IsNullOrWhiteSpace(argsJson) ? "{}" : argsJson);
        }

        var session = await Open(app, ct);
        return await RunWithReconnectAsync(session.App, toolName, string.IsNullOrWhiteSpace(argsJson) ? "{}" : argsJson, ct);
    }

    private async Task<ToolResult> RunWithReconnectAsync(string app, string toolName, string argsJson, CancellationToken ct)
    {
        var server = Brain.Get<IMcpToolConnection>(IMcpToolConnection.KeyOf(app));
        try
        {
            return await server.Run(toolName, argsJson, ct);
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException or InvalidOperationException)
        {
            // artcraft-mcp may scale to zero between calls and drop its mcp-proxy session; force a fresh reconnect once.
            var studio = StudioId.Parse(app);
            var (descriptor, mcpUrl, _) = options.Value.For(studio);
            if (mcpUrl is null) { throw; }
            await server.ConnectServer(new McpConnectionConfig(mcpUrl, descriptor.Title), ct);
            return await server.Run(toolName, argsJson, ct);
        }
    }

    public async Task<StudioEditResult> EditDocument(
        string app,
        string documentPath,
        string commandId,
        string paramsJson = "{}",
        string? outputPath = null,
        byte[]? inputBytes = null,
        CancellationToken ct = default)
    {
        _ = inputBytes;
        ArgumentException.ThrowIfNullOrWhiteSpace(documentPath);
        ArgumentException.ThrowIfNullOrWhiteSpace(commandId);

        var studio = StudioId.Parse(app);
        if (UsesNativeFigCraft(studio, out var nativeDesc, out _, out _))
        {
            var nativeOut = string.IsNullOrWhiteSpace(outputPath)
                ? (Path.IsPathRooted(documentPath) && !documentPath.Replace('\\', '/').StartsWith("/work", StringComparison.OrdinalIgnoreCase)
                    ? Path.Combine(Path.GetDirectoryName(documentPath)!, $"{Path.GetFileNameWithoutExtension(documentPath)}.edited.{nativeDesc.OutputFormat}")
                    : $"/work/{Path.GetFileNameWithoutExtension(documentPath)}.edited.{nativeDesc.OutputFormat}")
                : outputPath;

            var normalizedNativeParams = string.IsNullOrWhiteSpace(paramsJson) ? "{}" : paramsJson;
            var nativeRunArgs = $"{{\"command\":{JsonSerializer.Serialize(commandId, IntoChat.OS.Modules.Plugins.PluginsPascalJsonContext.Default.String)},\"path\":{JsonSerializer.Serialize(documentPath, IntoChat.OS.Modules.Plugins.PluginsPascalJsonContext.Default.String)},\"outputPath\":{JsonSerializer.Serialize(nativeOut, IntoChat.OS.Modules.Plugins.PluginsPascalJsonContext.Default.String)},\"params\":{normalizedNativeParams}}}";
            var nativeRes = NativeFigCraft.ExecuteTool(Id.Brain, options.Value.WorkspaceMountRoot, "run_command", nativeRunArgs);
            if (nativeRes.IsError)
            {
                throw new InvalidOperationException($"{nativeDesc.Title} command '{commandId}' failed: {nativeRes.Text}");
            }

            var shotArgs = $"{{\"path\":{JsonSerializer.Serialize(nativeOut, IntoChat.OS.Modules.Plugins.PluginsPascalJsonContext.Default.String)}}}";
            var shotRes = NativeFigCraft.ExecuteTool(Id.Brain, options.Value.WorkspaceMountRoot, "screenshot", shotArgs);
            var nativePreviewUrl = !shotRes.IsError && shotRes.Blobs is { Length: > 0 } b && !string.IsNullOrWhiteSpace(b[0].Data)
                ? $"data:{b[0].MediaType};base64,{b[0].Data}"
                : string.Empty;

            return new StudioEditResult(studio.Value, commandId, documentPath, nativeOut, nativePreviewUrl);
        }

        var session = await Open(app, ct);
        var descriptor = ArtCraftCatalog.Get(session.App);
        var protocol = ProtocolOf(session.App);
        var storedInput = ArtCraftWorkspaceMount.ToStoredPath(documentPath);
        var defaultExt = "." + descriptor.OutputFormat;
        var storedOutput = string.IsNullOrWhiteSpace(outputPath)
            ? $"/work/{Path.GetFileNameWithoutExtension(storedInput)}.edited{defaultExt}"
            : ArtCraftWorkspaceMount.ToStoredPath(outputPath);

        var mountRoot = options.Value.WorkspaceMountRoot;
        var containerInput = ArtCraftWorkspaceMount.ToContainerPath(Id.Brain, storedInput, mountRoot);
        var containerOutput = ArtCraftWorkspaceMount.ToContainerPath(Id.Brain, storedOutput, mountRoot);
        var isNewGradient = string.Equals(session.App, "photocraft", StringComparison.Ordinal)
            && string.Equals(commandId.Trim(), "layer.newFillLayer.gradient", StringComparison.Ordinal);

        int? openedDocId = null;
        if (isNewGradient)
        {
            var newRes = await RunWithReconnectAsync(session.App, "doc_new", "{\"width\":512,\"height\":512,\"name\":\"Gradient\"}", ct);
            if (newRes.IsError)
            {
                throw new InvalidOperationException($"{session.Title} could not create canvas: {newRes.Text}");
            }
        }
        else if (protocol.OpenTool is not null)
        {
            var openPayload = protocol.OpenUsesPathsArray
                ? JsonSerializer.Serialize(new IntoChat.OS.Modules.Plugins.ArtCraftPathsOpenWire([containerInput]), IntoChat.OS.Modules.Plugins.PluginsPascalJsonContext.Default.ArtCraftPathsOpenWire)
                : JsonSerializer.Serialize(new IntoChat.OS.Modules.Plugins.ArtCraftPathWire(containerInput), IntoChat.OS.Modules.Plugins.PluginsPascalJsonContext.Default.ArtCraftPathWire);
            var openResult = await RunWithReconnectAsync(session.App, protocol.OpenTool, openPayload, ct);
            if (openResult.IsError)
            {
                throw new InvalidOperationException($"{session.Title} could not open '{storedInput}': {openResult.Text}");
            }
            openedDocId = TryExtractDocId(openResult.Text);
        }

        var normalizedParams = string.IsNullOrWhiteSpace(paramsJson) ? "{}" : paramsJson;
        var cmdArgs = $"{{\"{protocol.RunCommandField}\":{JsonSerializer.Serialize(commandId, IntoChat.OS.Modules.Plugins.PluginsPascalJsonContext.Default.String)},\"params\":{normalizedParams}}}";
        var cmdResult = await RunWithReconnectAsync(session.App, protocol.RunTool, cmdArgs, ct);
        if (cmdResult.IsError)
        {
            throw new InvalidOperationException($"{session.Title} command '{commandId}' failed: {cmdResult.Text}");
        }

        var previewUrl = string.Empty;
        if (protocol.PreviewTool is not null)
        {
            var previewArgs = string.Equals(session.App, "photocraft", StringComparison.Ordinal)
                ? "{\"format\":\"png\"}"
                : "{}";
            var previewResult = await RunWithReconnectAsync(session.App, protocol.PreviewTool, previewArgs, ct);
            if (!previewResult.IsError && previewResult.Blobs is { Length: > 0 } blobs && !string.IsNullOrWhiteSpace(blobs[0].Data))
            {
                previewUrl = $"data:{blobs[0].MediaType};base64,{blobs[0].Data}";
            }
        }

        if (protocol.SaveTool is not null)
        {
            var outputFormat = Path.GetExtension(storedOutput).TrimStart('.').ToLowerInvariant();
            if (string.IsNullOrWhiteSpace(outputFormat))
            {
                outputFormat = descriptor.OutputFormat;
            }

            var saveArgs = string.Equals(session.App, "pdfcraft", StringComparison.Ordinal)
                ? JsonSerializer.Serialize(new IntoChat.OS.Modules.Plugins.ArtCraftPdfSaveWire(openedDocId ?? 1, containerOutput), IntoChat.OS.Modules.Plugins.PluginsPascalJsonContext.Default.ArtCraftPdfSaveWire)
                : protocol.SaveUsesFormat
                    ? JsonSerializer.Serialize(new IntoChat.OS.Modules.Plugins.ArtCraftFormatSaveWire(containerOutput, outputFormat), IntoChat.OS.Modules.Plugins.PluginsPascalJsonContext.Default.ArtCraftFormatSaveWire)
                    : JsonSerializer.Serialize(new IntoChat.OS.Modules.Plugins.ArtCraftPathWire(containerOutput), IntoChat.OS.Modules.Plugins.PluginsPascalJsonContext.Default.ArtCraftPathWire);

            var saveResult = await RunWithReconnectAsync(session.App, protocol.SaveTool, saveArgs, ct);
            if (saveResult.IsError)
            {
                throw new InvalidOperationException($"{session.Title} could not save '{storedOutput}': {saveResult.Text}");
            }
        }

        return new StudioEditResult(session.App, commandId, storedInput, storedOutput, previewUrl);
    }

    private static StudioProtocol ProtocolOf(string studioId) => studioId switch
    {
        "photocraft" => new("doc_open", "command_run", "id", "render_preview", "doc_save", SaveUsesFormat: true),
        "filmcraft" => new("media_import", "command_run", "id", "render_preview", null, OpenUsesPathsArray: true),
        "vectorcraft" => new("open_file", "command_run", "id", "render_preview", "export", SaveUsesFormat: true),
        "figcraft" => new("open_file", "run_command", "command", "screenshot", "export", SaveUsesFormat: true),
        "lightcraft" => new("import", "command_run", "id", "render_preview", "export", OpenUsesPathsArray: true),
        "effectcraft" => new("open_project", "command_run", "id", "render_preview", "save_project"),
        "designcraft" => new("open_document", "execute", "command", "render_page", "save_document"),
        "pdfcraft" => new("doc_open", "command_run", "id", "render_preview", "doc_save"),
        "wordcraft" => new("open_document", "execute", "command", "render_page", "save_document"),
        "soundcraft" => new("open_session", "execute", "command", "screenshot", "bounce_mix"),
        "deckcraft" => new("open_presentation", "run_command", "command", "render_slide", "export", SaveUsesFormat: true),
        "cadcraft" => new("open", "execute", "command", "render", "save"),
        "gridcraft" => new("open_workbook", "execute_command", "command", null, "save_workbook"),
        "texturecraft" => new("project_open", "command_run", "id", "viewport_screenshot", "project_save"),
        "materialcraft" => new("package_open", "command_run", "id", "view_screenshot", "material_export"),
        _ => new("doc_open", "command_run", "id", "render_preview", "doc_save", SaveUsesFormat: true),
    };

    private static int? TryExtractDocId(string? jsonText)
    {
        if (string.IsNullOrWhiteSpace(jsonText)) { return null; }
        try
        {
            using var doc = JsonDocument.Parse(jsonText);
            if (doc.RootElement.ValueKind == JsonValueKind.Object
                && (doc.RootElement.TryGetProperty("doc", out var prop) || doc.RootElement.TryGetProperty("id", out prop))
                && prop.TryGetInt32(out var id))
            {
                return id;
            }
        }
        catch (JsonException)
        {
        }

        return null;
    }
}
