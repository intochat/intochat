using System.Text;
using System.Text.Json;
using DigitalBrain;
using IntoChat.OS.Modules.Tools;

namespace IntoChat.OS.Modules.ArtCraft.Backends;

/// <summary>
/// Out-of-process <c>sculta</c> (Rust B-rep CAD + polygonal 3D CLI &amp; stdio MCP JSON-RPC 2.0 server) adapter.
/// Evaluates procedural <c>.sculta</c> / 3D commands in a separate OS process, writes <c>.glb</c> to the brain's
/// workspace mount, and notifies <see cref="IStudio3dDocumentSink"/> so <c>SolidCraft</c> hot-reloads the scene.
/// </summary>
public sealed class ScultaMcp3dBackend(
    IProcess3dCommandRunner? runner = null,
    IStudio3dDocumentSink? documentSink = null,
    string binaryPath = "sculta") : IStudio3dBackend
{
    public const string Id = "sculta";
    public const string NativeMcpKeySuffix = "mcp/sculta";

    private readonly IProcess3dCommandRunner _runner = runner ?? OsProcess3dCommandRunner.Instance;
    private readonly string _binaryPath = string.IsNullOrWhiteSpace(binaryPath) ? "sculta" : binaryPath.Trim();
    private string? _lastProbeWarning;

    public string? LastProbeWarning => _lastProbeWarning;

    public static IReadOnlyList<ToolDescriptor> BuiltInTools { get; } =
    [
        new(
            "sculta_build_glb",
            "Build Sculta Scene (.glb)",
            "Evaluate a procedural .sculta B-rep / polygonal 3D script out-of-process and export a glTF 2.0 (.glb) scene.",
            """{"type":"object","properties":{"path":{"type":"string"},"outputPath":{"type":"string"},"subdivisionLevels":{"type":"integer"}},"required":["path"]}""",
            ReadOnly: false),
        new(
            "sculta_render_preview",
            "Render Sculta Preview",
            "Render an offscreen shaded PNG preview of a .sculta or .glb model out-of-process.",
            """{"type":"object","properties":{"path":{"type":"string"},"width":{"type":"integer"},"height":{"type":"integer"}},"required":["path"]}""",
            ReadOnly: true),
        new(
            "sculta_mcp_call",
            "Call Sculta MCP Tool",
            "Execute a JSON-RPC 2.0 tools/call operation against the out-of-process sculta mcp stdio server.",
            """{"type":"object","properties":{"tool":{"type":"string"},"arguments":{"type":"object"}},"required":["tool"]}""",
            ReadOnly: false),
    ];

    public string BackendId => Id;

    public Task<ArtCraftSession> OpenSessionAsync(BrainId brainId, string webPath, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        var descriptor = ArtCraftCatalog.Get("solidcraft");
        return Task.FromResult(new ArtCraftSession(
            descriptor.Id,
            descriptor.Title,
            $"{brainId.Value}/{NativeMcpKeySuffix}",
            string.IsNullOrWhiteSpace(webPath) ? descriptor.StaticWebPath : webPath));
    }

    public async Task<IReadOnlyList<ToolDescriptor>> ListToolsAsync(CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        var rpcPayload = BuildJsonRpcRequest(1, "tools/list", "{}");
        try
        {
            var output = await _runner.RunAsync(
                new Process3dInvocation(_binaryPath, ["mcp", "--stdio"], StandardInput: rpcPayload),
                ct).ConfigureAwait(false);
            if (output.ExitCode == 0 && TryParseMcpToolsList(output.StandardOutput, out var dynamicTools) && dynamicTools.Count > 0)
            {
                _lastProbeWarning = null;
                return dynamicTools;
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _lastProbeWarning = ex.Message;
        }

        return BuiltInTools;
    }

    public async Task<ToolResult> RunToolAsync(
        BrainId brainId,
        string workspaceMountRoot,
        string toolName,
        string argsJson,
        CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(toolName);
        var cleanArgs = string.IsNullOrWhiteSpace(argsJson) ? "{}" : argsJson.Trim();

        if (string.Equals(toolName, "sculta_build_glb", StringComparison.OrdinalIgnoreCase))
        {
            var (inputPath, outputPath) = ExtractPaths(cleanArgs, "/work/product-scene.sculta", "/work/product-scene.glb");
            var edit = await EditAndExportGlbAsync(brainId, workspaceMountRoot, inputPath, "sculta.build", cleanArgs, outputPath, ct).ConfigureAwait(false);
            return new ToolResult(false, $"Exported {edit.OutputDocument} via Sculta 3D backend.", []);
        }

        var rpcRequest = BuildJsonRpcToolCall(2, toolName, cleanArgs);
        var result = await _runner.RunAsync(
            new Process3dInvocation(_binaryPath, ["mcp", "--stdio"], WorkingDirectory: workspaceMountRoot, StandardInput: rpcRequest),
            ct).ConfigureAwait(false);

        if (result.ExitCode != 0)
        {
            var err = string.IsNullOrWhiteSpace(result.StandardError) ? result.StandardOutput : result.StandardError;
            return new ToolResult(true, $"Sculta process exited with code {result.ExitCode}: {err.Trim()}", []);
        }

        var responseText = TryExtractJsonRpcResultText(result.StandardOutput) ?? result.StandardOutput.Trim();
        if (TryExtractExportedGlbPath(cleanArgs, out var exportedPath))
        {
            documentSink?.OnDocumentExported(brainId.Value, "solidcraft", ArtCraftWorkspaceMount.ToStoredPath(exportedPath));
        }

        return new ToolResult(false, responseText, []);
    }

    public async Task<StudioEditResult> EditAndExportGlbAsync(
        BrainId brainId,
        string workspaceMountRoot,
        string documentPath,
        string commandId,
        string paramsJson,
        string? outputPath = null,
        CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(documentPath);
        ArgumentException.ThrowIfNullOrWhiteSpace(commandId);

        var storedInput = ArtCraftWorkspaceMount.ToStoredPath(documentPath);
        var stem = Path.GetFileNameWithoutExtension(storedInput);
        var storedOutput = string.IsNullOrWhiteSpace(outputPath)
            ? $"/work/{stem}.glb"
            : ArtCraftWorkspaceMount.ToStoredPath(outputPath);

        var hostInput = ArtCraftWorkspaceMount.ToContainerPath(brainId, storedInput, workspaceMountRoot);
        var hostOutput = ArtCraftWorkspaceMount.ToContainerPath(brainId, storedOutput, workspaceMountRoot);
        var hostPreview = Path.ChangeExtension(hostOutput, ".preview.png");

        var args = new List<string>
        {
            "build",
            hostInput,
            "--out",
            hostOutput,
            "--command",
            commandId.Trim(),
            "--params",
            string.IsNullOrWhiteSpace(paramsJson) ? "{}" : paramsJson.Trim(),
            "--preview",
            hostPreview,
        };

        var output = await _runner.RunAsync(
            new Process3dInvocation(_binaryPath, args, WorkingDirectory: workspaceMountRoot),
            ct).ConfigureAwait(false);

        if (output.ExitCode != 0)
        {
            var detail = string.IsNullOrWhiteSpace(output.StandardError) ? output.StandardOutput : output.StandardError;
            throw new InvalidOperationException($"Sculta 3D build '{commandId}' failed (exit {output.ExitCode}): {detail.Trim()}");
        }

        var revision = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds().ToString(System.Globalization.CultureInfo.InvariantCulture);
        documentSink?.OnDocumentExported(brainId.Value, "solidcraft", storedOutput, revision);

        var previewDataUrl = File.Exists(hostPreview)
            ? $"data:image/png;base64,{Convert.ToBase64String(await File.ReadAllBytesAsync(hostPreview, ct).ConfigureAwait(false))}"
            : string.Empty;

        return new StudioEditResult("solidcraft", commandId.Trim(), storedInput, storedOutput, previewDataUrl);
    }

    internal static string BuildJsonRpcRequest(int id, string method, string rawParamsObjectJson)
    {
        using var buffer = new MemoryStream();
        using (var writer = new Utf8JsonWriter(buffer))
        {
            writer.WriteStartObject();
            writer.WriteString("jsonrpc", "2.0");
            writer.WriteNumber("id", id);
            writer.WriteString("method", method);
            writer.WritePropertyName("params");
            using var doc = JsonDocument.Parse(string.IsNullOrWhiteSpace(rawParamsObjectJson) ? "{}" : rawParamsObjectJson);
            doc.RootElement.WriteTo(writer);
            writer.WriteEndObject();
        }
        return Encoding.UTF8.GetString(buffer.GetBuffer(), 0, (int)buffer.Length) + "\n";
    }

    internal static string BuildJsonRpcToolCall(int id, string toolName, string rawArgumentsObjectJson)
    {
        using var buffer = new MemoryStream();
        using (var writer = new Utf8JsonWriter(buffer))
        {
            writer.WriteStartObject();
            writer.WriteString("jsonrpc", "2.0");
            writer.WriteNumber("id", id);
            writer.WriteString("method", "tools/call");
            writer.WriteStartObject("params");
            writer.WriteString("name", toolName);
            writer.WritePropertyName("arguments");
            using var doc = JsonDocument.Parse(string.IsNullOrWhiteSpace(rawArgumentsObjectJson) ? "{}" : rawArgumentsObjectJson);
            doc.RootElement.WriteTo(writer);
            writer.WriteEndObject();
            writer.WriteEndObject();
        }
        return Encoding.UTF8.GetString(buffer.GetBuffer(), 0, (int)buffer.Length) + "\n";
    }

    private static bool TryParseMcpToolsList(string stdout, out IReadOnlyList<ToolDescriptor> tools)
    {
        var list = new List<ToolDescriptor>();
        foreach (var line in stdout.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (!line.StartsWith('{')) { continue; }
            try
            {
                using var doc = JsonDocument.Parse(line);
                if (doc.RootElement.TryGetProperty("result", out var result)
                    && result.TryGetProperty("tools", out var toolsEl)
                    && toolsEl.ValueKind == JsonValueKind.Array)
                {
                    foreach (var item in toolsEl.EnumerateArray())
                    {
                        var name = item.TryGetProperty("name", out var n) ? n.GetString() : null;
                        if (string.IsNullOrWhiteSpace(name)) { continue; }
                        var desc = item.TryGetProperty("description", out var d) ? d.GetString() ?? string.Empty : string.Empty;
                        var schema = item.TryGetProperty("inputSchema", out var s) ? s.GetRawText() : "{}";
                        list.Add(new ToolDescriptor(name!, name!, desc, schema, ReadOnly: false));
                    }
                }
            }
            catch (JsonException)
            {
                continue;
            }
        }
        tools = list;
        return list.Count > 0;
    }

    private static string? TryExtractJsonRpcResultText(string stdout)
    {
        foreach (var line in stdout.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (!line.StartsWith('{')) { continue; }
            try
            {
                using var doc = JsonDocument.Parse(line);
                if (doc.RootElement.TryGetProperty("result", out var result))
                {
                    if (result.TryGetProperty("content", out var content)
                        && content.ValueKind == JsonValueKind.Array
                        && content.GetArrayLength() > 0
                        && content[0].TryGetProperty("text", out var txt))
                    {
                        return txt.GetString();
                    }
                    return result.GetRawText();
                }
            }
            catch (JsonException)
            {
                continue;
            }
        }
        return null;
    }

    private static (string Input, string Output) ExtractPaths(string argsJson, string defaultInput, string defaultOutput)
    {
        try
        {
            using var doc = JsonDocument.Parse(argsJson);
            var input = doc.RootElement.TryGetProperty("path", out var p) && p.ValueKind == JsonValueKind.String
                ? p.GetString() ?? defaultInput
                : defaultInput;
            var output = doc.RootElement.TryGetProperty("outputPath", out var o) && o.ValueKind == JsonValueKind.String
                ? o.GetString() ?? defaultOutput
                : defaultOutput;
            return (input, output);
        }
        catch (JsonException)
        {
            return (defaultInput, defaultOutput);
        }
    }

    private static bool TryExtractExportedGlbPath(string argsJson, out string path)
    {
        path = string.Empty;
        try
        {
            using var doc = JsonDocument.Parse(argsJson);
            foreach (var key in new[] { "outputPath", "out", "glbPath", "path" })
            {
                if (doc.RootElement.TryGetProperty(key, out var prop)
                    && prop.ValueKind == JsonValueKind.String
                    && prop.GetString() is { } val
                    && val.EndsWith(".glb", StringComparison.OrdinalIgnoreCase))
                {
                    path = val;
                    return true;
                }
            }
        }
        catch (JsonException)
        {
            return false;
        }
        return false;
    }
}
