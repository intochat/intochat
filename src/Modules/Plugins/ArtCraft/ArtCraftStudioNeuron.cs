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
internal sealed class ArtCraftStudioNeuron(IOptions<ArtCraftModuleOptions> options) : Neuron, IArtCraftStudio
{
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
}
