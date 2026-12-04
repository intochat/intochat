using IntoChat.OS.Modules.Mcp;
using Microsoft.Extensions.Configuration;

namespace IntoChat.Aspire.Bridge;

/// <summary>
/// Registers the .NET Aspire Dashboard's built-in MCP server (<c>ASPIRE_DASHBOARD_MCP_ENDPOINT_URL</c>)
/// as an IntoChat MCP connection so brains/agents can inspect live resources, console logs, structured logs, and traces.
/// </summary>
internal sealed class AspireMcpSeedProvider(IConfiguration configuration) : IMcpConnectionSeedProvider
{
    public const string EndpointUrlKey = "ASPIRE_DASHBOARD_MCP_ENDPOINT_URL";
    public const string ApiKeyKey = "ASPIRE_DASHBOARD_MCP_API_KEY";
    public const string ConnectionName = "aspire";

    public ValueTask<McpConnectionSeed?> ResolveAsync(string ownerBrainId, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        var rawUrl = configuration[EndpointUrlKey];
        if (string.IsNullOrWhiteSpace(rawUrl)
            || !Uri.TryCreate(rawUrl.Trim(), UriKind.Absolute, out var uri)
            || (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
        {
            return ValueTask.FromResult<McpConnectionSeed?>(null);
        }

        var apiKey = configuration[ApiKeyKey];
        var hasApiKey = !string.IsNullOrWhiteSpace(apiKey);
        var config = new McpConnectionConfig(
            Url: uri.AbsoluteUri.TrimEnd('/'),
            Title: ".NET Aspire MCP",
            HeaderName: hasApiKey ? "x-mcp-api-key" : null,
            HeaderPrefix: hasApiKey ? string.Empty : null,
            ConfirmationMode: McpConfirmationMode.Changes);

        return ValueTask.FromResult<McpConnectionSeed?>(new McpConnectionSeed(
            Name: ConnectionName,
            Config: config,
            Token: hasApiKey ? apiKey!.Trim() : null));
    }
}
