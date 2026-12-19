using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;
using DigitalBrain;
using IntoChat.OS.Modules.Tools;
using ModelContextProtocol;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;

namespace IntoChat.OS.Modules.ArtCraft.Backends;

public sealed class ScultaMcp3dBackend(
    IProcess3dCommandRunner? runner = null,
    IStudio3dDocumentSink? documentSink = null,
    string binaryPath = "sculta",
    TimeProvider? timeProvider = null) : IStudio3dBackend
{
    public const string Id = "sculta";
    public const string NativeMcpKeySuffix = "mcp/sculta";

    private static readonly JsonTypeInfo<JsonRpcResponse> RpcResponseJson =
        (JsonTypeInfo<JsonRpcResponse>)McpJsonUtilities.DefaultOptions.GetTypeInfo(typeof(JsonRpcResponse));
    private static readonly JsonTypeInfo<ListToolsResult> ListToolsResultJson =
        (JsonTypeInfo<ListToolsResult>)McpJsonUtilities.DefaultOptions.GetTypeInfo(typeof(ListToolsResult));
    private static readonly JsonTypeInfo<CallToolResult> CallResultJson =
        (JsonTypeInfo<CallToolResult>)McpJsonUtilities.DefaultOptions.GetTypeInfo(typeof(CallToolResult));

    private readonly IProcess3dCommandRunner? _customRunner = runner;
    private readonly IProcess3dCommandRunner _runner = runner ?? OsProcess3dCommandRunner.Instance;
    private readonly string _binaryPath = string.IsNullOrWhiteSpace(binaryPath) ? "sculta" : binaryPath.Trim();
    private readonly TimeProvider _clock = timeProvider ?? TimeProvider.System;
    private string? _lastProbeWarning;

    public string? LastProbeWarning => _lastProbeWarning;

    public static IReadOnlyList<ToolDescriptor> BuiltInTools { get; } =
    [
        new("sculta_build_glb", "Build Sculta Scene (.glb)",
            "Evaluate a procedural .sculta B-rep / polygonal 3D script out-of-process and export a glTF 2.0 (.glb) scene.",
            """{"type":"object","properties":{"path":{"type":"string"},"outputPath":{"type":"string"},"subdivisionLevels":{"type":"integer"}},"required":["path"]}""", ReadOnly: false),
        new("sculta_render_preview", "Render Sculta Preview",
            "Render an offscreen shaded PNG preview of a .sculta or .glb model out-of-process.",
            """{"type":"object","properties":{"path":{"type":"string"},"width":{"type":"integer"},"height":{"type":"integer"}},"required":["path"]}""", ReadOnly: true),
        new("sculta_mcp_call", "Call Sculta MCP Tool",
            "Execute a JSON-RPC 2.0 tools/call operation against the out-of-process sculta mcp stdio server.",
            """{"type":"object","properties":{"tool":{"type":"string"},"arguments":{"type":"object"}},"required":["tool"]}""", ReadOnly: false),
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
        try
        {
            var dynamicTools = _customRunner is null
                ? await ListViaStdioClientAsync(ct).ConfigureAwait(false)
                : await ListViaRunnerAsync(ct).ConfigureAwait(false);
            if (dynamicTools.Count > 0)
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
        var result = _customRunner is null
            ? await CallViaStdioClientAsync(workspaceMountRoot, toolName, cleanArgs, ct).ConfigureAwait(false)
            : await CallViaRunnerAsync(workspaceMountRoot, toolName, cleanArgs, ct).ConfigureAwait(false);
        if (!result.IsError && TryExtractExportedGlbPath(cleanArgs, out var exportedPath))
        {
            documentSink?.OnDocumentExported(brainId.Value, "solidcraft", ArtCraftWorkspaceMount.ToStoredPath(exportedPath));
        }
        return result;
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
        var storedOutput = string.IsNullOrWhiteSpace(outputPath) ? $"/work/{Path.GetFileNameWithoutExtension(storedInput)}.glb" : ArtCraftWorkspaceMount.ToStoredPath(outputPath);
        var hostInput = ArtCraftWorkspaceMount.ToContainerPath(brainId, storedInput, workspaceMountRoot);
        var hostOutput = ArtCraftWorkspaceMount.ToContainerPath(brainId, storedOutput, workspaceMountRoot);
        var hostPreview = Path.ChangeExtension(hostOutput, ".preview.png");
        var args = new List<string> { "build", hostInput, "--out", hostOutput, "--command", commandId.Trim(), "--params", string.IsNullOrWhiteSpace(paramsJson) ? "{}" : paramsJson.Trim(), "--preview", hostPreview };
        var output = await _runner.RunAsync(new Process3dInvocation(_binaryPath, args, WorkingDirectory: workspaceMountRoot), ct).ConfigureAwait(false);
        if (output.ExitCode != 0)
        {
            var detail = string.IsNullOrWhiteSpace(output.StandardError) ? output.StandardOutput : output.StandardError;
            throw new InvalidOperationException($"Sculta 3D build '{commandId}' failed (exit {output.ExitCode}): {detail.Trim()}");
        }
        documentSink?.OnDocumentExported(brainId.Value, "solidcraft", storedOutput, _clock.GetUtcNow().ToUnixTimeMilliseconds().ToString(CultureInfo.InvariantCulture));
        var previewDataUrl = File.Exists(hostPreview)
            ? $"data:image/png;base64,{Convert.ToBase64String(await File.ReadAllBytesAsync(hostPreview, ct).ConfigureAwait(false))}"
            : string.Empty;
        return new StudioEditResult("solidcraft", commandId.Trim(), storedInput, storedOutput, previewDataUrl);
    }

    private async Task<IReadOnlyList<ToolDescriptor>> ListViaStdioClientAsync(CancellationToken ct)
    {
        var transport = new StdioClientTransport(new StdioClientTransportOptions { Command = _binaryPath, Arguments = ["mcp", "--stdio"] });
        await using var client = await McpClient.CreateAsync(transport, cancellationToken: ct).ConfigureAwait(false);
        var tools = await client.ListToolsAsync(cancellationToken: ct).ConfigureAwait(false);
        return [.. tools.Select(static t => new ToolDescriptor(t.Name, t.Name, t.Description ?? string.Empty, t.JsonSchema.GetRawText(), ReadOnly: false))];
    }

    private async Task<IReadOnlyList<ToolDescriptor>> ListViaRunnerAsync(CancellationToken ct)
    {
        var output = await _customRunner!.RunAsync(new Process3dInvocation(_binaryPath, ["mcp", "--stdio"], StandardInput: BuildRpcLine("tools/list", "{}")), ct).ConfigureAwait(false);
        if (output.ExitCode != 0) { return []; }
        var tools = new List<ToolDescriptor>();
        foreach (var rpc in ParseRpcResponses(output.StandardOutput))
        {
            if (rpc.Result is null) { continue; }
            var parsed = rpc.Result.Deserialize(ListToolsResultJson);
            if (parsed?.Tools is null) { continue; }
            tools.AddRange(parsed.Tools.Select(static t => new ToolDescriptor(t.Name, t.Name, t.Description ?? string.Empty, t.InputSchema.GetRawText(), ReadOnly: false)));
        }
        return tools;
    }

    private async Task<ToolResult> CallViaStdioClientAsync(string workspaceMountRoot, string toolName, string cleanArgs, CancellationToken ct)
    {
        var transport = new StdioClientTransport(new StdioClientTransportOptions { Command = _binaryPath, Arguments = ["mcp", "--stdio"], WorkingDirectory = workspaceMountRoot });
        await using var client = await McpClient.CreateAsync(transport, cancellationToken: ct).ConfigureAwait(false);
        var argDict = JsonSerializer.Deserialize(cleanArgs, Plugins.PluginsWebJsonContext.Default.DictionaryStringObject) ?? [];
        var result = await client.CallToolAsync(toolName, argDict, cancellationToken: ct).ConfigureAwait(false);
        var text = result.Content.OfType<TextContentBlock>().FirstOrDefault()?.Text ?? string.Empty;
        return new ToolResult(result.IsError ?? false, text, []);
    }

    private async Task<ToolResult> CallViaRunnerAsync(string workspaceMountRoot, string toolName, string cleanArgs, CancellationToken ct)
    {
        var payload = BuildRpcLine("tools/call", $$"""{"name":{{JsonSerializer.Serialize(toolName, Plugins.PluginsPascalJsonContext.Default.String)}},"arguments":{{cleanArgs}}}""");
        var result = await _customRunner!.RunAsync(new Process3dInvocation(_binaryPath, ["mcp", "--stdio"], WorkingDirectory: workspaceMountRoot, StandardInput: payload), ct).ConfigureAwait(false);
        if (result.ExitCode != 0)
        {
            var err = string.IsNullOrWhiteSpace(result.StandardError) ? result.StandardOutput : result.StandardError;
            return new ToolResult(true, $"Sculta process exited with code {result.ExitCode}: {err.Trim()}", []);
        }
        foreach (var rpc in ParseRpcResponses(result.StandardOutput))
        {
            if (rpc.Result is null) { continue; }
            var callResult = rpc.Result.Deserialize(CallResultJson);
            var text = callResult?.Content?.OfType<TextContentBlock>().FirstOrDefault()?.Text ?? rpc.Result.ToJsonString(McpJsonUtilities.DefaultOptions);
            return new ToolResult(callResult?.IsError ?? false, text, []);
        }
        return new ToolResult(false, result.StandardOutput.Trim(), []);
    }

    private static string BuildRpcLine(string method, string paramsJson)
        => $$"""{"jsonrpc":"2.0","id":1,"method":{{JsonSerializer.Serialize(method, Plugins.PluginsPascalJsonContext.Default.String)}},"params":{{paramsJson}}}""" + "\n";

    private static IEnumerable<JsonRpcResponse> ParseRpcResponses(string stdout)
    {
        foreach (var line in stdout.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (!line.StartsWith('{')) { continue; }
            JsonRpcResponse? parsed = null;
            try { parsed = JsonSerializer.Deserialize(line, RpcResponseJson); }
            catch (JsonException) { continue; }
            if (parsed is not null) { yield return parsed; }
        }
    }

    private static (string Input, string Output) ExtractPaths(string argsJson, string defaultInput, string defaultOutput)
    {
        try
        {
            using var doc = JsonDocument.Parse(argsJson);
            var input = doc.RootElement.TryGetProperty("path", out var p) && p.ValueKind == JsonValueKind.String ? p.GetString() ?? defaultInput : defaultInput;
            var output = doc.RootElement.TryGetProperty("outputPath", out var o) && o.ValueKind == JsonValueKind.String ? o.GetString() ?? defaultOutput : defaultOutput;
            return (input, output);
        }
        catch (JsonException) { return (defaultInput, defaultOutput); }
    }

    private static bool TryExtractExportedGlbPath(string argsJson, out string path)
    {
        path = string.Empty;
        try
        {
            using var doc = JsonDocument.Parse(argsJson);
            foreach (var key in new[] { "outputPath", "out", "glbPath", "path" })
            {
                if (doc.RootElement.TryGetProperty(key, out var prop) && prop.ValueKind == JsonValueKind.String && prop.GetString() is { } val && val.EndsWith(".glb", StringComparison.OrdinalIgnoreCase))
                {
                    path = val;
                    return true;
                }
            }
        }
        catch (JsonException) { return false; }
        return false;
    }
}
