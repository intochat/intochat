using IntoChat.Mcp;
using IntoChat.Sdk.Tools;
using Microsoft.Extensions.Configuration;

namespace IntoChat.Aspire.Bridge;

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

        return ValueTask.FromResult<McpConnectionSeed?>(new McpConnectionSeed(ConnectionName, config));
    }
}
