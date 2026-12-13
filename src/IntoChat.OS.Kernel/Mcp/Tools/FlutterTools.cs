using System.ComponentModel;
using System.Text.Json;
using DigitalBrain;
using DigitalBrain.Access;
using DigitalBrain.Neurons;
using IntoChat.OS.Modules.Flutter;
using IntoChat.OS.Modules.Identity.Contracts.Accounts;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

namespace IntoChat.OS.Kernel.Mcp.Tools;

/// <summary>
/// First-class MCP Flutter tools backed by <see cref="IFlutter"/> so Ino can read the running shell's
/// widget tree and runtime errors, and hot reload while coding.
/// </summary>
[McpServerToolType]
internal sealed class FlutterTools(INeuronProxies brain, McpCaller caller, ILogger<FlutterTools>? logger = null)
{
    private readonly ILogger _logger = (ILogger?)logger ?? NullLogger<FlutterTools>.Instance;

    private const string WidgetTreeName = "flutter_widget_tree";
    private const string RuntimeErrorsName = "flutter_runtime_errors";
    private const string HotReloadName = "flutter_hot_reload";

    private IFlutter Flutter(string tool)
    {
        var stamped = caller.Stamp(tool);
        if (GuestSurface.Is(stamped))
        {
            throw new UnauthorizedAccessException($"A guest session cannot use {tool}.");
        }

        return brain.Get<IFlutter>(new NeuronId(stamped.Brain, "flutter.ui", IFlutter.DefaultKey));
    }

    [McpServerTool(Name = WidgetTreeName), Description("Read the live Flutter widget tree from the running app.")]
    public Task<CallToolResult> WidgetTree(
        [Description("Return the compact summary tree instead of every widget node.")] bool summaryOnly = true,
        CancellationToken cancellationToken = default)
        => McpToolResults.ExecuteAsync<FlutterTools>(async () =>
        {
            var tree = await Flutter(WidgetTreeName).WidgetTree(summaryOnly, cancellationToken).ConfigureAwait(false);
            return McpToolResults.Json(tree, KernelMcpJsonContext.Default.FlutterWidgetTree);
        }, _logger);

    [McpServerTool(Name = RuntimeErrorsName), Description("Read runtime errors reported by the running Flutter app.")]
    public Task<CallToolResult> RuntimeErrors(CancellationToken cancellationToken = default)
        => McpToolResults.ExecuteAsync<FlutterTools>(async () =>
        {
            var errors = await Flutter(RuntimeErrorsName).RuntimeErrors(cancellationToken).ConfigureAwait(false);
            return McpToolResults.Json(errors, KernelMcpJsonContext.Default.FlutterRuntimeErrors);
        }, _logger);

    [McpServerTool(Name = HotReloadName), Description("Hot reload the running Flutter app so the next widget-tree read sees the edit.")]
    public Task<CallToolResult> HotReload(CancellationToken cancellationToken = default)
        => McpToolResults.ExecuteAsync<FlutterTools>(async () =>
        {
            var result = await Flutter(HotReloadName).HotReload(cancellationToken).ConfigureAwait(false);
            return McpToolResults.Json(result, KernelMcpJsonContext.Default.FlutterReloadResult);
        }, _logger);
}
