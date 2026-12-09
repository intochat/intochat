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
    public async Task<ArtCraftSession> Open(string app, CancellationToken ct = default)
    {
        var studio = StudioId.Parse(app);
        var (descriptor, mcpUrl, webPath) = options.Value.For(studio);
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

    public async Task<ToolResult> RunTool(string app, string toolName, string argsJson = "{}", CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(toolName);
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

        var session = await Open(app, ct);
        var descriptor = ArtCraftCatalog.Get(session.App);
        var server = Brain.Get<IMcpToolConnection>(IMcpToolConnection.KeyOf(session.App));
        var storedInput = ArtCraftWorkspaceMount.ToStoredPath(documentPath);
        var defaultExt = "." + descriptor.OutputFormat;
        var storedOutput = string.IsNullOrWhiteSpace(outputPath)
            ? $"/work/{Path.GetFileNameWithoutExtension(storedInput)}.edited{defaultExt}"
            : ArtCraftWorkspaceMount.ToStoredPath(outputPath);

        var mountRoot = options.Value.WorkspaceMountRoot;
        var containerInput = ArtCraftWorkspaceMount.ToContainerPath(Id.Brain, storedInput, mountRoot);
        var containerOutput = ArtCraftWorkspaceMount.ToContainerPath(Id.Brain, storedOutput, mountRoot);
        var isNewGradient = string.Equals(commandId.Trim(), "layer.newFillLayer.gradient", StringComparison.Ordinal);

        var openResult = await RunWithReconnectAsync(
            session.App,
            isNewGradient ? "doc_new" : "doc_open",
            isNewGradient ? "{\"width\":512,\"height\":512,\"name\":\"Gradient\"}" : JsonSerializer.Serialize(new { path = containerInput }),
            ct);
        if (openResult.IsError)
        {
            throw new InvalidOperationException($"{session.Title} could not open '{storedInput}': {openResult.Text}");
        }

        var normalizedParams = string.IsNullOrWhiteSpace(paramsJson) ? "{}" : paramsJson;
        var cmdArgs = $"{{\"id\":{JsonSerializer.Serialize(commandId)},\"params\":{normalizedParams}}}";
        var cmdResult = await server.Run("command_run", cmdArgs, ct);
        if (cmdResult.IsError)
        {
            throw new InvalidOperationException($"{session.Title} command '{commandId}' failed: {cmdResult.Text}");
        }

        var previewResult = await server.Run("render_preview", "{\"format\":\"png\"}", ct);
        var previewUrl = !previewResult.IsError && previewResult.Blobs is { Length: > 0 } blobs && !string.IsNullOrWhiteSpace(blobs[0].Data)
            ? $"data:{blobs[0].MediaType};base64,{blobs[0].Data}"
            : string.Empty;

        var outputFormat = Path.GetExtension(storedOutput).TrimStart('.').ToLowerInvariant();
        if (string.IsNullOrWhiteSpace(outputFormat))
        {
            outputFormat = descriptor.OutputFormat;
        }

        var saveResult = await server.Run("doc_save", JsonSerializer.Serialize(new { path = containerOutput, format = outputFormat }), ct);
        if (saveResult.IsError)
        {
            throw new InvalidOperationException($"{session.Title} could not save '{storedOutput}': {saveResult.Text}");
        }

        return new StudioEditResult(session.App, commandId, storedInput, storedOutput, previewUrl);
    }
}
