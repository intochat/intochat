using System.Text.Json;
using DigitalBrain;
using DigitalBrain.Contracts;
using DigitalBrain.Neurons;
using DigitalBrain.Units;
using IntoChat.OS.Host.Primitives;
using IntoChat.OS.Modules.Mcp;
using IntoChat.OS.Modules.Tools;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace IntoChat.OS.Modules.ArtCraft;

[Neuron("artcraft.studio")]
internal sealed class ArtCraftStudioNeuron(
    IOptions<ArtCraftModuleOptions> options,
    IHttpClientFactory? httpFactory = null) : Neuron, IArtCraftStudio
{
    private static readonly HttpClient SharedStagingClient = new() { Timeout = TimeSpan.FromMinutes(2) };

    public async Task<ArtCraftSession> Open(string app, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(app);
        var normalized = ArtCraftCatalog.NormalizeAppId(app);
        var (title, mcp, web) = options.Value.For(normalized);
        if (mcp is null) { throw new InvalidOperationException($"{title} has no MCP server in this deployment."); }
        var localKey = IMcpToolConnection.KeyOf(normalized);
        var key = new NeuronId(Id.Brain, "mcp.tool", localKey).FullKey();
        var server = Brain.Get<IMcpToolConnection>(localKey);
        // Opening again is cheap: an already connected server on the same URL keeps its tool list.
        if (await server.ReadState(ct) is not { Connected: true } state || state.Url != mcp)
        { await server.ConnectServer(new McpConnectionConfig(mcp, title), ct); }
        return new ArtCraftSession(normalized, title, key, web);
    }

    public async Task<ToolResult> RunTool(string app, string toolName, string argsJson = "{}", CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(toolName);
        var session = await Open(app, ct);
        var server = Brain.Get<IMcpToolConnection>(IMcpToolConnection.KeyOf(session.App));
        return await server.Run(toolName, string.IsNullOrWhiteSpace(argsJson) ? "{}" : argsJson, ct);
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
        ArgumentException.ThrowIfNullOrWhiteSpace(documentPath);
        ArgumentException.ThrowIfNullOrWhiteSpace(commandId);

        var session = await Open(app, ct);
        var descriptor = ArtCraftCatalog.Get(session.App);
        var server = Brain.Get<IMcpToolConnection>(IMcpToolConnection.KeyOf(session.App));
        var input = documentPath.Trim();
        var ext = Path.GetExtension(descriptor.DefaultOutputDocument);
        var output = string.IsNullOrWhiteSpace(outputPath)
            ? $"/work/{Path.GetFileNameWithoutExtension(input)}.edited{(string.IsNullOrWhiteSpace(ext) ? ".png" : ext)}"
            : outputPath.Trim();

        string? stagedJobId = null;
        var mcpBase = options.Value.GetMcp(session.App);
        var mcpInput = input;
        if (inputBytes is { Length: > 0 } && !string.IsNullOrWhiteSpace(mcpBase))
        {
            var jobId = Guid.NewGuid().ToString("N");
            var fileName = Path.GetFileName(input);
            if (string.IsNullOrWhiteSpace(fileName)) { fileName = $"input{Path.GetExtension(descriptor.DefaultDocument)}"; }
            var staged = await TryStageBytesAsync(mcpBase, jobId, fileName, inputBytes, ct);
            if (staged is not null)
            {
                stagedJobId = jobId;
                mcpInput = staged;
            }
        }

        try
        {
            var openResult = await server.Run("doc_open", JsonSerializer.Serialize(new { path = mcpInput }), ct);
            if (openResult.IsError)
            {
                throw new InvalidOperationException($"{session.Title} could not open '{input}': {openResult.Text}");
            }

            var cmdArgs = $"{{\"id\":{JsonSerializer.Serialize(commandId)},\"params\":{(string.IsNullOrWhiteSpace(paramsJson) ? "{}" : paramsJson)}}}";
            var cmdResult = await server.Run("command_run", cmdArgs, ct);
            if (cmdResult.IsError)
            {
                throw new InvalidOperationException($"{session.Title} command '{commandId}' failed: {cmdResult.Text}");
            }

            var previewResult = await server.Run("render_preview", "{\"format\":\"png\"}", ct);
            var previewUrl = !previewResult.IsError && previewResult.Blobs is { Length: > 0 } blobs && !string.IsNullOrWhiteSpace(blobs[0].Data)
                ? $"data:{blobs[0].MediaType};base64,{blobs[0].Data}"
                : string.Empty;

            var format = ext.TrimStart('.').ToLowerInvariant();
            if (!string.IsNullOrWhiteSpace(format) && stagedJobId is null)
            {
                await server.Run("doc_save", JsonSerializer.Serialize(new { path = output, format }), ct);
            }

            return new StudioEditResult(session.App, commandId, input, output, previewUrl);
        }
        finally
        {
            if (stagedJobId is not null && !string.IsNullOrWhiteSpace(mcpBase))
            {
                await TryCleanupStageAsync(mcpBase, stagedJobId);
            }
        }
    }

    private HttpClient StagingClient => httpFactory?.CreateClient(nameof(ArtCraftStudioNeuron)) ?? SharedStagingClient;

    private static string StageBaseUrl(string mcpUrl)
    {
        var trimmed = mcpUrl.TrimEnd('/');
        return trimmed.EndsWith("/mcp", StringComparison.OrdinalIgnoreCase) ? trimmed[..^"/mcp".Length] : trimmed;
    }

    private async Task<string?> TryStageBytesAsync(string mcpUrl, string jobId, string fileName, byte[] bytes, CancellationToken ct)
    {
        var url = $"{StageBaseUrl(mcpUrl)}/stage/{Uri.EscapeDataString(jobId)}/{Uri.EscapeDataString(fileName)}";
        using var content = new ByteArrayContent(bytes);
        using var response = await StagingClient.PutAsync(url, content, ct);
        if (!response.IsSuccessStatusCode)
        {
            return null;
        }
        return $"/work/{jobId}/{fileName}";
    }

    private async Task TryCleanupStageAsync(string mcpUrl, string jobId)
    {
        try
        {
            var url = $"{StageBaseUrl(mcpUrl)}/stage/{Uri.EscapeDataString(jobId)}";
            using var _ = await StagingClient.DeleteAsync(url, CancellationToken.None);
        }
        catch (HttpRequestException)
        {
            // Best-effort cleanup of stateless container staging folder.
        }
    }
}
