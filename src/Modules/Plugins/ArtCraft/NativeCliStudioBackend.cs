using System.Text.Json;
using System.Text.Json.Serialization.Metadata;
using DigitalBrain;
using IntoChat.OS.Host.Execution;
using IntoChat.OS.Modules.ArtCraft.Backends;
using IntoChat.OS.Modules.Tools;
using ModelContextProtocol;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;

namespace IntoChat.OS.Modules.ArtCraft;

internal sealed class NativeCliStudioBackend(
    BrainId brainId,
    StudioId studio,
    ArtCraftAppDescriptor descriptor,
    string executablePath,
    string webPath,
    string workspaceMountRoot,
    IProcess3dCommandRunner? runner = null) : IStudioBackend
{
    private static readonly JsonTypeInfo<JsonRpcResponse> RpcResponseJson =
        (JsonTypeInfo<JsonRpcResponse>)McpJsonUtilities.DefaultOptions.GetTypeInfo(typeof(JsonRpcResponse));
    private static readonly JsonTypeInfo<ListToolsResult> ListToolsResultJson =
        (JsonTypeInfo<ListToolsResult>)McpJsonUtilities.DefaultOptions.GetTypeInfo(typeof(ListToolsResult));
    private static readonly JsonTypeInfo<CallToolResult> CallResultJson =
        (JsonTypeInfo<CallToolResult>)McpJsonUtilities.DefaultOptions.GetTypeInfo(typeof(CallToolResult));

    public static bool TryResolveCliBinary(string cliBinary, out string resolvedPath)
    {
        var localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        var studiosDir = string.IsNullOrWhiteSpace(localAppData) ? null : Path.Combine(localAppData, "IntoChat", "studios");
        var baseStudiosDir = Path.Combine(AppContext.BaseDirectory, "studios");
        return ExecutableLocator.TryResolve(cliBinary, out resolvedPath, AppContext.BaseDirectory, baseStudiosDir, studiosDir);
    }

    public Task<ArtCraftSession> OpenAsync(CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        return Task.FromResult(new ArtCraftSession(studio.Value, descriptor.Title, $"{brainId.Value}/mcp/native/{studio.Value}", webPath));
    }

    public async Task<IReadOnlyList<ToolDescriptor>> ListToolsAsync(CancellationToken ct)
    {
        if (runner is not null) { return await ListViaRunnerAsync(ct).ConfigureAwait(false); }
        var transport = new StdioClientTransport(new StdioClientTransportOptions
        {
            Command = executablePath,
            Arguments = ["mcp", "--stdio"],
            WorkingDirectory = Directory.Exists(workspaceMountRoot) ? workspaceMountRoot : null,
        });
        await using var client = await McpClient.CreateAsync(transport, cancellationToken: ct).ConfigureAwait(false);
        var tools = await client.ListToolsAsync(cancellationToken: ct).ConfigureAwait(false);
        return [.. tools.Select(static t => new ToolDescriptor(t.Name, t.Name, t.Description ?? string.Empty, t.JsonSchema.GetRawText(), ReadOnly: false))];
    }

    public async Task<ToolResult> RunToolAsync(string toolName, string argsJson, CancellationToken ct)
    {
        if (runner is not null) { return await RunViaRunnerAsync(toolName, argsJson, ct).ConfigureAwait(false); }
        var transport = new StdioClientTransport(new StdioClientTransportOptions
        {
            Command = executablePath,
            Arguments = ["mcp", "--stdio"],
            WorkingDirectory = Directory.Exists(workspaceMountRoot) ? workspaceMountRoot : null,
        });
        await using var client = await McpClient.CreateAsync(transport, cancellationToken: ct).ConfigureAwait(false);
        var argDict = JsonSerializer.Deserialize(argsJson, Plugins.PluginsWebJsonContext.Default.DictionaryStringObject) ?? [];
        var result = await client.CallToolAsync(toolName, argDict, cancellationToken: ct).ConfigureAwait(false);
        var text = result.Content.OfType<TextContentBlock>().FirstOrDefault()?.Text ?? string.Empty;
        return new ToolResult(result.IsError ?? false, text, []);
    }

    public async Task<StudioEditResult> EditDocumentAsync(DocumentEditSpec edit, CancellationToken ct)
    {
        var storedInput = ArtCraftWorkspaceMount.ToStoredPath(edit.DocumentPath);
        var storedOutput = string.IsNullOrWhiteSpace(edit.OutputPath)
            ? $"/work/{Path.GetFileNameWithoutExtension(storedInput)}.edited.{descriptor.OutputFormat}"
            : ArtCraftWorkspaceMount.ToStoredPath(edit.OutputPath);
        var hostInput = ArtCraftWorkspaceMount.ToContainerPath(brainId, storedInput, workspaceMountRoot);
        var hostOutput = ArtCraftWorkspaceMount.ToContainerPath(brainId, storedOutput, workspaceMountRoot);
        var args = StudioJsonPayloads.BuildNativeCommand(edit.CommandId, hostInput, hostOutput, edit.ParamsJson);
        var result = await RunToolAsync("command_run", args, ct).ConfigureAwait(false);
        if (result.IsError) { throw new InvalidOperationException($"{descriptor.Title} command '{edit.CommandId}' failed: {result.Text}"); }
        return new StudioEditResult(studio.Value, edit.CommandId, storedInput, storedOutput, ArtCraftStudioNeuron.FormatPreviewDataUrl(result));
    }

    private async Task<IReadOnlyList<ToolDescriptor>> ListViaRunnerAsync(CancellationToken ct)
    {
        const string rpcLine = "{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"tools/list\",\"params\":{}}\n";
        var output = await runner!.RunAsync(new Process3dInvocation(executablePath, ["mcp", "--stdio"], workspaceMountRoot, rpcLine), ct).ConfigureAwait(false);
        if (output.ExitCode != 0) { return []; }
        var tools = new List<ToolDescriptor>();
        foreach (var line in output.StandardOutput.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (!line.StartsWith('{')) { continue; }
            var rpc = JsonSerializer.Deserialize(line, RpcResponseJson);
            var parsed = rpc?.Result?.Deserialize(ListToolsResultJson);
            if (parsed?.Tools is null) { continue; }
            tools.AddRange(parsed.Tools.Select(static t => new ToolDescriptor(t.Name, t.Name, t.Description ?? string.Empty, t.InputSchema.GetRawText(), ReadOnly: false)));
        }
        return tools;
    }

    private async Task<ToolResult> RunViaRunnerAsync(string toolName, string argsJson, CancellationToken ct)
    {
        var nameJson = JsonSerializer.Serialize(toolName, Plugins.PluginsPascalJsonContext.Default.String);
        var rpcLine = $"{{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"tools/call\",\"params\":{{\"name\":{nameJson},\"arguments\":{argsJson}}}}}\n";
        var output = await runner!.RunAsync(new Process3dInvocation(executablePath, ["mcp", "--stdio"], workspaceMountRoot, rpcLine), ct).ConfigureAwait(false);
        if (output.ExitCode != 0)
        {
            var err = string.IsNullOrWhiteSpace(output.StandardError) ? output.StandardOutput : output.StandardError;
            return new ToolResult(true, $"{descriptor.CliBinary} exited with code {output.ExitCode}: {err.Trim()}", []);
        }
        foreach (var line in output.StandardOutput.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (!line.StartsWith('{')) { continue; }
            var rpc = JsonSerializer.Deserialize(line, RpcResponseJson);
            if (rpc?.Result is null) { continue; }
            var callResult = rpc.Result.Deserialize(CallResultJson);
            var text = callResult?.Content?.OfType<TextContentBlock>().FirstOrDefault()?.Text ?? rpc.Result.ToJsonString(McpJsonUtilities.DefaultOptions);
            return new ToolResult(callResult?.IsError ?? false, text, []);
        }
        return new ToolResult(false, output.StandardOutput.Trim(), []);
    }
}
