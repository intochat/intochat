using System.ComponentModel;
using IntoChat.OS.Kernel.Auth;
using IntoChat.OS.Modules.Identity.Accounts;
using Microsoft.Extensions.Logging;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

namespace IntoChat.OS.Kernel.Mcp.Tools;

[McpServerToolType]
internal sealed class InternalPageTools(InternalPageInspector inspector, McpCaller caller, ILogger<InternalPageTools> logger)
{
    private const string InspectName = "inspect_os_page";
    private readonly ILogger _logger = logger;

    [McpServerTool(Name = InspectName), Description("Inspect an internal IntoChat OS page (e.g. '/orleans/', '/devui/') in a headless browser using an authenticated one-time launch ticket, returning HTTP status, title, and console errors.")]
    public Task<CallToolResult> InspectOsPageAsync(
        [Description("Safe relative OS path starting with '/', such as '/orleans/' or '/devui/'.")] string relativePath,
        CancellationToken cancellationToken = default)
        => McpToolResults.ExecuteAsync<InternalPageTools>(async () =>
        {
            var stamped = caller.Stamp(InspectName);
            var principal = AccountSession.SessionUser(stamped);
            var report = await inspector.InspectAsync(principal, relativePath, cancellationToken).ConfigureAwait(false);
            return McpToolResults.Json(report, KernelMcpJsonContext.Default.InternalPageReport);
        }, _logger);
}
