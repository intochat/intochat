using IBrain = DigitalBrain.IBrain;
using System.Collections.Frozen;
using System.Text;
using System.Text.Json;
using DigitalBrain;
using DigitalBrain.Neurons;
using IntoChat.OS.Modules.Mcp;
using IntoChat.OS.Modules.Tools;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace IntoChat.OS.Modules.ArtCraft;

[Neuron("artcraft.studio")]
internal sealed class ArtCraftStudioNeuron : Neuron, IArtCraftStudio
{
    private readonly IOptions<ArtCraftModuleOptions> options;
    private readonly NativeFigCraftEngine _nativeFigCraft = new();
    private readonly Backends.IStudio3dBackend[] _backends3d;

    public ArtCraftStudioNeuron()
        : this(null, null)
    {
    }

    [ActivatorUtilitiesConstructor]
    public ArtCraftStudioNeuron(
        IOptions<ArtCraftModuleOptions>? options = null,
        IEnumerable<Backends.IStudio3dBackend>? backends3d = null)
    {
        this.options = options ?? Options.Create(new ArtCraftModuleOptions());
        _backends3d = backends3d?.ToArray() ?? [];
    }

    public Task<ArtCraftSession> Open(string app, CancellationToken ct = default)
        => ResolveBackend(StudioId.Parse(app)).OpenAsync(ct);

    public async Task<IReadOnlyList<ToolDescriptor>> ListTools(string app, string? filter = null, CancellationToken ct = default)
    {
        var tools = await ResolveBackend(StudioId.Parse(app)).ListToolsAsync(ct);
        return FilterTools(tools, filter);
    }

    public Task<ToolResult> RunTool(string app, string toolName, string argsJson = "{}", CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(toolName);
        var normalizedArgs = StudioJsonPayloads.NormalizeJsonObject(argsJson, nameof(argsJson));
        return ResolveBackend(StudioId.Parse(app)).RunToolAsync(toolName, normalizedArgs, ct);
    }

    public Task<StudioEditResult> EditDocument(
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

        var normalizedParams = StudioJsonPayloads.NormalizeJsonObject(paramsJson, nameof(paramsJson));
        var request = new DocumentEditSpec(documentPath.Trim(), commandId.Trim(), normalizedParams, outputPath?.Trim());
        return ResolveBackend(StudioId.Parse(app)).EditDocumentAsync(request, ct);
    }

    private IStudioBackend ResolveBackend(StudioId studio)
    {
        var (descriptor, mcpUrl, webPath) = options.Value.For(studio);
        if (mcpUrl is not null)
        {
            return new McpStudioBackend(Id.Brain, Brain, studio, descriptor, mcpUrl, webPath, options.Value.WorkspaceMountRoot);
        }

        if (string.Equals(studio.Value, "figcraft", StringComparison.OrdinalIgnoreCase))
        {
            return new NativeFigCraftBackend(Id.Brain, studio, descriptor, webPath, options.Value.WorkspaceMountRoot, _nativeFigCraft);
        }

        if (string.Equals(studio.Value, "solidcraft", StringComparison.OrdinalIgnoreCase) && _backends3d.Length > 0)
        {
            var preferred3d = _backends3d.FirstOrDefault(static b => string.Equals(b.BackendId, Backends.ScultaMcp3dBackend.Id, StringComparison.OrdinalIgnoreCase))
                ?? _backends3d[0];
            return new Studio3dBackendAdapter(Id.Brain, webPath, options.Value.WorkspaceMountRoot, preferred3d, _backends3d);
        }

        throw new InvalidOperationException($"{descriptor.Title} has no MCP server in this deployment.");
    }

    private sealed class Studio3dBackendAdapter(
        BrainId brainId,
        string webPath,
        string workspaceMountRoot,
        Backends.IStudio3dBackend primary,
        Backends.IStudio3dBackend[] allBackends) : IStudioBackend
    {
        public Task<ArtCraftSession> OpenAsync(CancellationToken ct)
            => primary.OpenSessionAsync(brainId, webPath, ct);

        public async Task<IReadOnlyList<ToolDescriptor>> ListToolsAsync(CancellationToken ct)
        {
            var merged = new List<ToolDescriptor>();
            foreach (var backend in allBackends)
            {
                merged.AddRange(await backend.ListToolsAsync(ct));
            }
            return merged;
        }

        public Task<ToolResult> RunToolAsync(string toolName, string argsJson, CancellationToken ct)
        {
            var target = toolName.StartsWith("blender_", StringComparison.OrdinalIgnoreCase)
                ? (allBackends.FirstOrDefault(static b => string.Equals(b.BackendId, Backends.BlenderCompartmentBackend.Id, StringComparison.OrdinalIgnoreCase)) ?? primary)
                : primary;
            return target.RunToolAsync(brainId, workspaceMountRoot, toolName, argsJson, ct);
        }

        public Task<StudioEditResult> EditDocumentAsync(DocumentEditSpec edit, CancellationToken ct)
        {
            var useBlender = edit.DocumentPath.EndsWith(".blend", StringComparison.OrdinalIgnoreCase)
                || edit.CommandId.StartsWith("blender.", StringComparison.OrdinalIgnoreCase);
            var target = useBlender
                ? (allBackends.FirstOrDefault(static b => string.Equals(b.BackendId, Backends.BlenderCompartmentBackend.Id, StringComparison.OrdinalIgnoreCase)) ?? primary)
                : primary;
            return target.EditAndExportGlbAsync(brainId, workspaceMountRoot, edit.DocumentPath, edit.CommandId, edit.ParamsJson, edit.OutputPath, ct);
        }
    }

    private static IReadOnlyList<ToolDescriptor> FilterTools(IReadOnlyList<ToolDescriptor> tools, string? filter)
    {
        if (string.IsNullOrWhiteSpace(filter))
        {
            return tools;
        }

        var term = filter.Trim();
        return
        [
            .. tools.Where(t =>
                t.Name.Contains(term, StringComparison.OrdinalIgnoreCase)
                || t.Title.Contains(term, StringComparison.OrdinalIgnoreCase)
                || t.Description.Contains(term, StringComparison.OrdinalIgnoreCase)),
        ];
    }

    internal static string FormatPreviewDataUrl(ToolResult screenshotResult)
        => !screenshotResult.IsError
            && screenshotResult.Blobs is { Length: > 0 } blobs
            && !string.IsNullOrWhiteSpace(blobs[0].Data)
                ? $"data:{blobs[0].MediaType};base64,{blobs[0].Data}"
                : string.Empty;

    private readonly record struct DocumentEditSpec(
        string DocumentPath,
        string CommandId,
        string ParamsJson,
        string? OutputPath);

    private interface IStudioBackend
    {
        Task<ArtCraftSession> OpenAsync(CancellationToken ct);
        Task<IReadOnlyList<ToolDescriptor>> ListToolsAsync(CancellationToken ct);
        Task<ToolResult> RunToolAsync(string toolName, string argsJson, CancellationToken ct);
        Task<StudioEditResult> EditDocumentAsync(DocumentEditSpec edit, CancellationToken ct);
    }

    private sealed class NativeFigCraftBackend(
        BrainId brainId,
        StudioId studio,
        ArtCraftAppDescriptor descriptor,
        string webPath,
        string workspaceMountRoot,
        NativeFigCraftEngine engine) : IStudioBackend
    {
        public Task<ArtCraftSession> OpenAsync(CancellationToken ct)
        {
            ct.ThrowIfCancellationRequested();
            return Task.FromResult(new ArtCraftSession(
                studio.Value,
                descriptor.Title,
                $"{brainId.Value}/{NativeFigCraftEngine.NativeMcpKeySuffix}",
                webPath));
        }

        public Task<IReadOnlyList<ToolDescriptor>> ListToolsAsync(CancellationToken ct)
        {
            ct.ThrowIfCancellationRequested();
            return Task.FromResult(NativeFigCraftEngine.BuiltInTools);
        }

        public Task<ToolResult> RunToolAsync(string toolName, string argsJson, CancellationToken ct)
        {
            ct.ThrowIfCancellationRequested();
            return Task.FromResult(engine.ExecuteTool(brainId, workspaceMountRoot, toolName, argsJson));
        }

        public Task<StudioEditResult> EditDocumentAsync(DocumentEditSpec edit, CancellationToken ct)
        {
            ct.ThrowIfCancellationRequested();
            var resolvedOutput = ResolveOutputPath(edit.DocumentPath, edit.OutputPath, descriptor.OutputFormat);
            var runPayload = StudioJsonPayloads.BuildNativeCommand(edit.CommandId, edit.DocumentPath, resolvedOutput, edit.ParamsJson);
            var runResult = engine.ExecuteTool(brainId, workspaceMountRoot, "run_command", runPayload);
            if (runResult.IsError)
            {
                throw new InvalidOperationException($"{descriptor.Title} command '{edit.CommandId}' failed: {runResult.Text}");
            }

            var shotPayload = StudioJsonPayloads.BuildPath(resolvedOutput);
            var shotResult = engine.ExecuteTool(brainId, workspaceMountRoot, "screenshot", shotPayload);
            return Task.FromResult(new StudioEditResult(
                studio.Value,
                edit.CommandId,
                edit.DocumentPath,
                resolvedOutput,
                FormatPreviewDataUrl(shotResult)));
        }

        private static string ResolveOutputPath(string documentPath, string? outputPath, string defaultFormat)
        {
            if (!string.IsNullOrWhiteSpace(outputPath))
            {
                return outputPath;
            }

            var stem = Path.GetFileNameWithoutExtension(documentPath);
            var isLocalHostPath = Path.IsPathRooted(documentPath)
                && !documentPath.Replace('\\', '/').StartsWith("/work", StringComparison.OrdinalIgnoreCase);

            return isLocalHostPath
                ? Path.Combine(Path.GetDirectoryName(documentPath)!, $"{stem}.edited.{defaultFormat}")
                : $"/work/{stem}.edited.{defaultFormat}";
        }
    }

    private sealed class McpStudioBackend(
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
            var toolSet = await connection.Tools(ct);
            return toolSet.Tools;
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

        private async Task<int?> OpenOrCreateCanvasAsync(
            StudioMcpProtocol protocol,
            string commandId,
            string storedInput,
            string containerInput,
            CancellationToken ct)
        {
            if (protocol.SyntheticCanvasCommandId is not null
                && string.Equals(commandId, protocol.SyntheticCanvasCommandId, StringComparison.Ordinal))
            {
                var createPayload = StudioJsonPayloads.BuildNewCanvas(512, 512, "Gradient");
                var createResult = await InvokeWithReconnectAsync("doc_new", createPayload, ct);
                if (createResult.IsError)
                {
                    throw new InvalidOperationException($"{descriptor.Title} could not create canvas: {createResult.Text}");
                }

                return StudioJsonPayloads.TryExtractDocumentId(createResult.Text);
            }

            if (protocol.OpenTool is null)
            {
                return null;
            }

            var openPayload = protocol.OpenMode == OpenArgumentMode.PathsArray
                ? StudioJsonPayloads.BuildPathsArray(containerInput)
                : StudioJsonPayloads.BuildPath(containerInput);

            var openResult = await InvokeWithReconnectAsync(protocol.OpenTool, openPayload, ct);
            if (openResult.IsError)
            {
                throw new InvalidOperationException($"{descriptor.Title} could not open '{storedInput}': {openResult.Text}");
            }

            return StudioJsonPayloads.TryExtractDocumentId(openResult.Text);
        }

        private async Task ExecuteCommandAsync(StudioMcpProtocol protocol, string commandId, string paramsJson, CancellationToken ct)
        {
            var commandPayload = StudioJsonPayloads.BuildStudioCommand(protocol.CommandField, commandId, paramsJson);
            var commandResult = await InvokeWithReconnectAsync(protocol.RunTool, commandPayload, ct);
            if (commandResult.IsError)
            {
                throw new InvalidOperationException($"{descriptor.Title} command '{commandId}' failed: {commandResult.Text}");
            }
        }

        private async Task<string> CapturePreviewAsync(StudioMcpProtocol protocol, CancellationToken ct)
        {
            if (protocol.PreviewTool is null)
            {
                return string.Empty;
            }

            var previewPayload = protocol.PreviewFormat is { } fmt
                ? StudioJsonPayloads.BuildPreviewFormat(fmt)
                : "{}";
            var previewResult = await InvokeWithReconnectAsync(protocol.PreviewTool, previewPayload, ct);
            return FormatPreviewDataUrl(previewResult);
        }

        private async Task SaveDocumentAsync(
            StudioMcpProtocol protocol,
            int? openedDocId,
            string storedOutput,
            string containerOutput,
            CancellationToken ct)
        {
            if (protocol.SaveTool is null)
            {
                return;
            }

            var outputFormat = Path.GetExtension(storedOutput).TrimStart('.').ToLowerInvariant();
            if (string.IsNullOrWhiteSpace(outputFormat))
            {
                outputFormat = descriptor.OutputFormat;
            }

            var savePayload = protocol.SaveMode switch
            {
                SaveArgumentMode.DocIdAndPath => StudioJsonPayloads.BuildDocSave(openedDocId ?? 1, containerOutput),
                SaveArgumentMode.PathAndFormat => StudioJsonPayloads.BuildFormatSave(containerOutput, outputFormat),
                _ => StudioJsonPayloads.BuildPath(containerOutput),
            };

            var saveResult = await InvokeWithReconnectAsync(protocol.SaveTool, savePayload, ct);
            if (saveResult.IsError)
            {
                throw new InvalidOperationException($"{descriptor.Title} could not save '{storedOutput}': {saveResult.Text}");
            }
        }

        private async Task<ToolResult> InvokeWithReconnectAsync(string toolName, string argsJson, CancellationToken ct)
        {
            var connection = brain.Get<IMcpToolConnection>(IMcpToolConnection.KeyOf(studio.Value));
            try
            {
                return await connection.Run(toolName, argsJson, ct);
            }
            catch (Exception ex) when (ex is HttpRequestException or IOException or InvalidOperationException)
            {
                // Upstream artcraft-mcp may scale to zero between calls and drop its proxy session; reconnect once.
                await connection.ConnectServer(new McpConnectionConfig(mcpUrl, descriptor.Title), ct);
                return await connection.Run(toolName, argsJson, ct);
            }
        }
    }

    private enum OpenArgumentMode
    {
        SinglePath = 0,
        PathsArray = 1,
    }

    private enum SaveArgumentMode
    {
        PathOnly = 0,
        PathAndFormat = 1,
        DocIdAndPath = 2,
    }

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
        private static readonly StudioMcpProtocol Default = new(
            OpenTool: "doc_open",
            RunTool: "command_run",
            CommandField: "id",
            PreviewTool: "render_preview",
            SaveTool: "doc_save",
            SaveMode: SaveArgumentMode.PathAndFormat);

        private static readonly FrozenDictionary<string, StudioMcpProtocol> Map = new Dictionary<string, StudioMcpProtocol>(StringComparer.OrdinalIgnoreCase)
        {
            ["photocraft"] = new("doc_open", "command_run", "id", "render_preview", "doc_save",
                SaveMode: SaveArgumentMode.PathAndFormat,
                PreviewFormat: "png",
                SyntheticCanvasCommandId: "layer.newFillLayer.gradient"),
            ["filmcraft"] = new("media_import", "command_run", "id", "render_preview", SaveTool: null,
                OpenMode: OpenArgumentMode.PathsArray),
            ["vectorcraft"] = new("open_file", "command_run", "id", "render_preview", "export",
                SaveMode: SaveArgumentMode.PathAndFormat),
            ["figcraft"] = new("open_file", "run_command", "command", "screenshot", "export",
                SaveMode: SaveArgumentMode.PathAndFormat),
            ["lightcraft"] = new("import", "command_run", "id", "render_preview", "export",
                OpenMode: OpenArgumentMode.PathsArray),
            ["effectcraft"] = new("open_project", "command_run", "id", "render_preview", "save_project"),
            ["designcraft"] = new("open_document", "execute", "command", "render_page", "save_document"),
            ["pdfcraft"] = new("doc_open", "command_run", "id", "render_preview", "doc_save",
                SaveMode: SaveArgumentMode.DocIdAndPath),
            ["wordcraft"] = new("open_document", "execute", "command", "render_page", "save_document"),
            ["soundcraft"] = new("open_session", "execute", "command", "screenshot", "bounce_mix"),
            ["deckcraft"] = new("open_presentation", "run_command", "command", "render_slide", "export",
                SaveMode: SaveArgumentMode.PathAndFormat),
            ["cadcraft"] = new("open", "execute", "command", "render", "save"),
            ["gridcraft"] = new("open_workbook", "execute_command", "command", PreviewTool: null, "save_workbook"),
            ["texturecraft"] = new("project_open", "command_run", "id", "viewport_screenshot", "project_save"),
            ["materialcraft"] = new("package_open", "command_run", "id", "view_screenshot", "material_export"),
        }.ToFrozenDictionary(StringComparer.OrdinalIgnoreCase);

        public static StudioMcpProtocol For(string studioId)
            => Map.TryGetValue(studioId, out var protocol) ? protocol : Default;
    }

    private static class StudioJsonPayloads
    {
        public static string NormalizeJsonObject(string? rawJson, string paramName)
        {
            if (string.IsNullOrWhiteSpace(rawJson))
            {
                return "{}";
            }

            try
            {
                using var doc = JsonDocument.Parse(rawJson);
                if (doc.RootElement.ValueKind != JsonValueKind.Object)
                {
                    throw new ArgumentException("JSON payload must be a JSON object.", paramName);
                }

                return doc.RootElement.GetRawText();
            }
            catch (JsonException ex)
            {
                throw new ArgumentException($"Invalid JSON object payload: {ex.Message}", paramName, ex);
            }
        }

        public static string BuildPath(string path)
            => WriteObject(w => w.WriteString("path", path));

        public static string BuildPathsArray(string path)
            => WriteObject(w =>
            {
                w.WriteStartArray("paths");
                w.WriteStringValue(path);
                w.WriteEndArray();
            });

        public static string BuildPreviewFormat(string format)
            => WriteObject(w => w.WriteString("format", format));

        public static string BuildNewCanvas(int width, int height, string name)
            => WriteObject(w =>
            {
                w.WriteNumber("width", width);
                w.WriteNumber("height", height);
                w.WriteString("name", name);
            });

        public static string BuildDocSave(int docId, string path)
            => WriteObject(w =>
            {
                w.WriteNumber("doc", docId);
                w.WriteString("path", path);
            });

        public static string BuildFormatSave(string path, string format)
            => WriteObject(w =>
            {
                w.WriteString("path", path);
                w.WriteString("format", format);
            });

        public static string BuildStudioCommand(string commandField, string commandId, string validatedParamsObjectJson)
            => WriteObject(w =>
            {
                w.WriteString(commandField, commandId);
                w.WritePropertyName("params");
                using var paramsDoc = JsonDocument.Parse(validatedParamsObjectJson);
                paramsDoc.RootElement.WriteTo(w);
            });

        public static string BuildNativeCommand(string commandId, string inputPath, string outputPath, string validatedParamsObjectJson)
            => WriteObject(w =>
            {
                w.WriteString("command", commandId);
                w.WriteString("path", inputPath);
                w.WriteString("outputPath", outputPath);
                w.WritePropertyName("params");
                using var paramsDoc = JsonDocument.Parse(validatedParamsObjectJson);
                paramsDoc.RootElement.WriteTo(w);
            });

        public static int? TryExtractDocumentId(string? jsonText)
        {
            if (string.IsNullOrWhiteSpace(jsonText))
            {
                return null;
            }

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
                // Upstream studio tool returned non-JSON text acknowledgement; doc id is optional.
            }

            return null;
        }

        private static string WriteObject(Action<Utf8JsonWriter> writeProperties)
        {
            using var buffer = new MemoryStream();
            using (var writer = new Utf8JsonWriter(buffer, new JsonWriterOptions
            {
                Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
            }))
            {
                writer.WriteStartObject();
                writeProperties(writer);
                writer.WriteEndObject();
            }

            return Encoding.UTF8.GetString(buffer.GetBuffer(), 0, (int)buffer.Length);
        }
    }
}
