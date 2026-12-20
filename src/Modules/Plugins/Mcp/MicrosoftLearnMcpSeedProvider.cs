using Microsoft.Extensions.Configuration;

namespace IntoChat.OS.Modules.Mcp;

internal sealed class MicrosoftLearnMcpSeedProvider(IConfiguration configuration) : IMcpConnectionSeedProvider
{
    public const string ConnectionName = "microsoft-learn";
    public const string DefaultEndpointUrl = "https://learn.microsoft.com/api/mcp";
    public const string EnabledConfigKey = "IntoChatOS:Mcp:MicrosoftLearn:Enabled";
    public const string EndpointConfigKey = "IntoChatOS:Mcp:MicrosoftLearn:Endpoint";

    public ValueTask<McpConnectionSeed?> ResolveAsync(string ownerBrainId, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        var enabledRaw = configuration[EnabledConfigKey];
        if (string.Equals(enabledRaw, "false", StringComparison.OrdinalIgnoreCase))
        {
            return ValueTask.FromResult<McpConnectionSeed?>(null);
        }

        var url = string.IsNullOrWhiteSpace(configuration[EndpointConfigKey])
            ? DefaultEndpointUrl
            : configuration[EndpointConfigKey]!.Trim();
        var config = new McpConnectionConfig(
            Url: url,
            Title: "Microsoft Learn Documentation MCP",
            ConfirmationMode: McpConfirmationMode.None);

        return ValueTask.FromResult<McpConnectionSeed?>(new McpConnectionSeed(ConnectionName, config));
    }
}
