using System.ComponentModel;
using System.Text.Json;
using DigitalBrain.Capabilities.Connections.Integrations;
using DigitalBrain.Log;
using DigitalBrain.Runtime.Http.Surface;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

using IntoChat.OS.Kernel.Mcp;
using IntoChat.OS.Host.Configuration;
using IntoChat.OS.Host.Kernel;

namespace IntoChat.OS.Kernel.Mcp.Tools;

[McpServerToolType]
internal sealed class NeuronTools(NeuronSurface surface, McpCaller caller, ILogger<NeuronTools>? logger = null)
{
    private readonly ILogger _logger = (ILogger?)logger ?? NullLogger<NeuronTools>.Instance;
    [McpServerTool(Name = NeuronSurfaceTools.ListName), Description(NeuronSurfaceTools.ListDescription)]
    public Task<IReadOnlyList<NeuronInstance>> List([Description("Optional full contract type name to list one type only.")] string? contract = null, CancellationToken cancellationToken = default)
    {
        caller.Stamp(NeuronSurfaceTools.ListName);
        return surface.List(contract, cancellationToken);
    }

    [McpServerTool(Name = NeuronSurfaceTools.SearchName), Description(NeuronSurfaceTools.SearchDescription)]
    public Task<IReadOnlyList<NeuronTypeHit>> Search(string query, CancellationToken cancellationToken = default)
    {
        caller.Stamp(NeuronSurfaceTools.SearchName);
        return surface.Search(query, cancellationToken);
    }

    // A failure the caller can act on returns as an isError result: "{Type}: {Message}"
    // (clipped, never a stack trace). Anything else stays the generic MCP error.
    [McpServerTool(Name = NeuronSurfaceTools.GetName), Description(NeuronSurfaceTools.GetDescription)]
    public Task<CallToolResult> Get(string contract, string key, CancellationToken cancellationToken = default)
        => McpToolResults.ExecuteAsync<NeuronTools>(async () =>
        {
            caller.Stamp(NeuronSurfaceTools.GetName);
            return McpToolResults.Text(await surface.Get(contract, key, cancellationToken));
        }, _logger);

    [McpServerTool(Name = NeuronSurfaceTools.CallName), Description(NeuronSurfaceTools.CallDescription)]
    public Task<CallToolResult> Call(
        string contract,
        string key,
        string method,
        [Description("JSON object of named arguments (or an array of positional arguments), omitting CancellationToken.")] string arguments = "{}",
        CancellationToken cancellationToken = default)
        => McpToolResults.ExecuteAsync<NeuronTools>(async () =>
        {
            caller.Stamp(NeuronSurfaceTools.CallName);
            var result = await surface.Call(contract, key, method, arguments, cancellationToken);
            return result is { } element ? McpToolResults.Text(element.GetRawText()) : new CallToolResult { Content = [] };
        }, _logger);
}
