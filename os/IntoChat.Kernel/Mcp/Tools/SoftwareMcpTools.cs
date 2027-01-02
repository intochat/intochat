using System.ComponentModel;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

namespace IntoChat.Kernel.Mcp.Tools;

[McpServerToolType]
internal sealed class SoftwareMcpTools(McpCaller caller, SoftwareMcpCatalog catalog, ILogger<SoftwareMcpTools> logger) : KernelToolBase(caller, logger)
{
    internal const string ListName = "software_mcp_list";

    [McpServerTool(Name = ListName, ReadOnly = true), Description("List the software on this IntoChat that has its own MCP server (such as figcraft and passenger) and the path to connect to for its full set of tools.")]
    public Task<CallToolResult> ListSoftware()
        => ExecuteAsync<SoftwareMcpTools>(() =>
        {
            _ = StampNonGuest(ListName);
            return Task.FromResult(McpToolResults.Json(
                [.. catalog.List().Select(static server => new SoftwareMcpEntry(server.Name, server.Title, $"/mcp/{server.Name}", server.RequiresLocalMachine))],
                KernelMcpJsonContext.Default.SoftwareMcpEntryArray));
        });
}

internal sealed record SoftwareMcpEntry(string Name, string Title, string Path, bool ThisComputerOnly);
