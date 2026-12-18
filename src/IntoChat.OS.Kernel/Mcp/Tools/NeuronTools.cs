using System.ComponentModel;
using System.Text.Json;
using DigitalBrain.Capabilities.Connections.Integrations;
using DigitalBrain.Runtime.Http.Surface;
using Microsoft.Extensions.Logging;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

using IntoChat.OS.Kernel.Mcp;
using IntoChat.OS.Host.Configuration;
using IntoChat.OS.Host.Kernel;

namespace IntoChat.OS.Kernel.Mcp.Tools;

[McpServerToolType]
internal sealed class NeuronTools(NeuronSurface surface, McpCaller caller, ILogger<NeuronTools> logger)
{
    private readonly ILogger _logger = logger;
    [McpServerTool(Name = NeuronSurfaceTools.ListName), Description(NeuronSurfaceTools.ListDescription)]
    public Task<CallToolResult> List(
        [Description("Optional full contract type name to list one type only.")] string? contract = null,
        CancellationToken cancellationToken = default)
        => McpToolResults.ExecuteAsync<NeuronTools>(async () =>
        {
            caller.Stamp(NeuronSurfaceTools.ListName);
            var instances = await surface.List(contract, cancellationToken).ConfigureAwait(false);
            return McpToolResults.Json(instances, KernelMcpJsonContext.Default.IReadOnlyListNeuronInstance);
        }, _logger);

    [McpServerTool(Name = NeuronSurfaceTools.SearchName), Description(NeuronSurfaceTools.SearchDescription)]
    public Task<CallToolResult> Search(
        [Description("Case-insensitive search query matching neuron contract names or summaries.")] string query,
        CancellationToken cancellationToken = default)
        => McpToolResults.ExecuteAsync<NeuronTools>(async () =>
        {
            caller.Stamp(NeuronSurfaceTools.SearchName);
            var hits = await surface.Search(query, cancellationToken).ConfigureAwait(false);
            return McpToolResults.Json(hits, KernelMcpJsonContext.Default.IReadOnlyListNeuronTypeHit);
        }, _logger);

    // A failure the caller can act on returns as an isError result: "{Type}: {Message}"
    // (clipped, never a stack trace). Anything else stays the generic MCP error.
    [McpServerTool(Name = NeuronSurfaceTools.GetName), Description(NeuronSurfaceTools.GetDescription)]
    public Task<CallToolResult> Get(
        [Description("Full contract type name of the neuron.")] string contract,
        [Description("Primary key of the neuron instance.")] string key,
        CancellationToken cancellationToken = default)
        => McpToolResults.ExecuteAsync<NeuronTools>(async () =>
        {
            caller.Stamp(NeuronSurfaceTools.GetName);
            return McpToolResults.Text(await surface.Get(contract, key, cancellationToken));
        }, _logger);

    [McpServerTool(Name = NeuronSurfaceTools.CallName), Description(NeuronSurfaceTools.CallDescription)]
    public Task<CallToolResult> Call(
        [Description("Full contract type name of the neuron.")] string contract,
        [Description("Primary key of the neuron instance.")] string key,
        [Description("Method name on the neuron contract to invoke.")] string method,
        [Description("JSON object of named arguments (or an array of positional arguments), omitting CancellationToken.")] string arguments = "{}",
        CancellationToken cancellationToken = default)
        => McpToolResults.ExecuteAsync<NeuronTools>(async () =>
        {
            caller.Stamp(NeuronSurfaceTools.CallName);
            var result = await surface.Call(contract, key, method, arguments, cancellationToken);
            return result is { } element ? McpToolResults.Text(element.GetRawText()) : new CallToolResult { Content = [] };
        }, _logger);
}
