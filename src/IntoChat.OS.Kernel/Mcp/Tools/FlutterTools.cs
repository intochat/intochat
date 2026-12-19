using System.ComponentModel;
using DigitalBrain;
using DigitalBrain.Neurons;
using IntoChat.OS.Modules.Flutter;
using Microsoft.Extensions.Logging;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

namespace IntoChat.OS.Kernel.Mcp.Tools;

[McpServerToolType]
internal sealed class FlutterTools(INeuronProxies brain, McpCaller caller, ILogger<FlutterTools> logger)
    : KernelToolBase(caller, logger)
{
    private const string WidgetTreeName = "flutter_widget_tree";
    private const string RuntimeErrorsName = "flutter_runtime_errors";
    private const string HotReloadName = "flutter_hot_reload";

    private IFlutter Flutter(string tool)
        => brain.Get<IFlutter>(new NeuronId(StampNonGuest(tool).Brain, "flutter.ui", IFlutter.DefaultKey));

    [McpServerTool(Name = WidgetTreeName), Description("Read the live Flutter widget tree from the running app.")]
    public Task<CallToolResult> WidgetTree(
        [Description("Return the compact summary tree instead of every widget node.")] bool summaryOnly = true,
        CancellationToken cancellationToken = default)
        => ExecuteAsync<FlutterTools>(async () =>
        {
            var tree = await Flutter(WidgetTreeName).WidgetTree(summaryOnly, cancellationToken).ConfigureAwait(false);
            return McpToolResults.Json(tree, KernelMcpJsonContext.Default.FlutterWidgetTree);
        });

    [McpServerTool(Name = RuntimeErrorsName), Description("Read runtime errors reported by the running Flutter app.")]
    public Task<CallToolResult> RuntimeErrors(CancellationToken cancellationToken = default)
        => ExecuteAsync<FlutterTools>(async () =>
        {
            var errors = await Flutter(RuntimeErrorsName).RuntimeErrors(cancellationToken).ConfigureAwait(false);
            return McpToolResults.Json(errors, KernelMcpJsonContext.Default.FlutterRuntimeErrors);
        });

    [McpServerTool(Name = HotReloadName), Description("Hot reload the running Flutter app so the next widget-tree read sees the edit.")]
    public Task<CallToolResult> HotReload(CancellationToken cancellationToken = default)
        => ExecuteAsync<FlutterTools>(async () =>
        {
            var result = await Flutter(HotReloadName).HotReload(cancellationToken).ConfigureAwait(false);
            return McpToolResults.Json(result, KernelMcpJsonContext.Default.FlutterReloadResult);
        });
}
