using IntoChat.OS.Modules.Mcp;
using Microsoft.Extensions.Configuration;

namespace IntoChat.Aspire.Bridge;

/// <summary>
/// Registers the .NET Aspire CLI's built-in MCP server (<c>aspire mcp start --non-interactive</c>)
/// as a first-class IntoChat MCP connection (<c>{brain}/connection/mcp/aspire</c>) so brains/agents
/// can inspect live resources, console logs, structured logs, traces, and guarded commands.
/// </summary>
internal sealed class AspireMcpSeedProvider(IConfiguration configuration) : IMcpConnectionSeedProvider
{
    public const string AppHostDirectoryKey = "IntoChatOS:AppHostDirectory";
    public const string ConnectionName = "aspire";

    public ValueTask<McpConnectionSeed?> ResolveAsync(string ownerBrainId, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        var appHostDir = configuration[AppHostDirectoryKey];
        if (string.IsNullOrWhiteSpace(appHostDir))
        {
            return ValueTask.FromResult<McpConnectionSeed?>(null);
        }

        var config = new McpConnectionConfig(
            Url: "stdio://aspire",
            Title: ".NET Aspire MCP",
            ConfirmationMode: McpConfirmationMode.Changes,
            Command: "aspire",
            Arguments: ["mcp", "start", "--non-interactive"],
            WorkingDirectory: appHostDir.Trim());

        return ValueTask.FromResult<McpConnectionSeed?>(new McpConnectionSeed(
            Name: ConnectionName,
            Config: config));
    }
}
