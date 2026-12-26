using System.ComponentModel;
using IntoChat.Host.Http.Surface;
using IntoChat.Sdk.Identity.Http;
using IntoChat.Sdk.Sandbox.Hosting;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

namespace IntoChat.Kernel.Mcp.Tools;

[McpServerToolType]
internal sealed class NeuronTools(NeuronSurface surface, McpCaller caller, ILogger<NeuronTools> logger)
    : KernelToolBase(caller, logger)
{
    [McpServerTool(Name = NeuronSurfaceTools.ListName), Description(NeuronSurfaceTools.ListDescription)]
    public Task<CallToolResult> List(
        [Description("Optional full contract type name to list one type only.")] string? contract = null,
        CancellationToken cancellationToken = default)
        => ExecuteAsync<NeuronTools>(async () =>
        {
            _ = Stamp(NeuronSurfaceTools.ListName);
            var instances = await surface.List(contract, cancellationToken).ConfigureAwait(false);
            return McpToolResults.Json(instances, KernelMcpJsonContext.Default.IReadOnlyListNeuronInstance);
        });

    [McpServerTool(Name = NeuronSurfaceTools.SearchName), Description(NeuronSurfaceTools.SearchDescription)]
    public Task<CallToolResult> Search(
        [Description("Case-insensitive search query matching neuron contract names or summaries.")] string query,
        CancellationToken cancellationToken = default)
        => ExecuteAsync<NeuronTools>(async () =>
        {
            _ = Stamp(NeuronSurfaceTools.SearchName);
            var hits = await surface.Search(query, cancellationToken).ConfigureAwait(false);
            return McpToolResults.Json(hits, KernelMcpJsonContext.Default.IReadOnlyListNeuronTypeHit);
        });

    [McpServerTool(Name = NeuronSurfaceTools.GetName), Description(NeuronSurfaceTools.GetDescription)]
    public Task<CallToolResult> Get(
        [Description("Full contract type name of the neuron.")] string contract,
        [Description("Primary key of the neuron instance.")] string key,
        CancellationToken cancellationToken = default)
        => ExecuteAsync<NeuronTools>(async () =>
        {
            _ = Stamp(NeuronSurfaceTools.GetName);
            return McpToolResults.Text(await surface.Get(contract, key, cancellationToken));
        });

    [McpServerTool(Name = NeuronSurfaceTools.CallName), Description(NeuronSurfaceTools.CallDescription)]
    public Task<CallToolResult> Call(
        [Description("Full contract type name of the neuron.")] string contract,
        [Description("Primary key of the neuron instance.")] string key,
        [Description("Method name on the neuron contract to invoke.")] string method,
        [Description("JSON object of named arguments (or an array of positional arguments), omitting CancellationToken.")] string arguments = "{}",
        CancellationToken cancellationToken = default)
        => ExecuteAsync<NeuronTools>(async () =>
        {
            _ = Stamp(NeuronSurfaceTools.CallName);
            var result = await surface.Call(contract, key, method, arguments, cancellationToken);
            return result is { } element ? McpToolResults.Text(element.GetRawText()) : new CallToolResult { Content = [] };
        });
}
