using DigitalBrain.Modules.Options;
using IntoChat.OS.Modules.Plugins.ConnectorKit;

namespace IntoChat.OS.Modules.Salesforce;

public sealed record SalesforceModuleOptions : IModuleOptions
{
    public Uri? McpEndpoint { get; set; }
    public bool HostMcp { get; set; }

    // A loopback endpoint is a local protocol fixture; it must be chosen explicitly.
    public bool AllowLoopbackMcp { get; set; }

    public void Validate()
    {
        if (McpEndpoint is { IsAbsoluteUri: false })
        { throw new ArgumentException("Salesforce endpoints must be absolute."); }
        if (AllowLoopbackMcp && (McpEndpoint is not { IsLoopback: true } local || !HttpsEndpoint.IsValid(local, requireHttps: false, allowLoopbackHttp: true)))
        { throw new ArgumentException("A local MCP endpoint must use loopback HTTP(S)."); }
    }

    internal Uri ResolveMcpEndpoint()
    {
        var uri = McpEndpoint ?? SalesforceModule.DefaultMcpEndpoint;
        if (AllowLoopbackMcp && HttpsEndpoint.IsCleanBase(uri, requireHttps: false, allowLoopbackHttp: true, directory: false) && uri.IsLoopback)
        {
            return uri;
        }
        if (!uri.IsAbsoluteUri
            || uri.Scheme != Uri.UriSchemeHttps || uri.Host != "api.salesforce.com" || !uri.IsDefaultPort
            || !uri.AbsolutePath.StartsWith("/platform/mcp/", StringComparison.Ordinal)
            || uri.UserInfo.Length != 0 || uri.Query.Length != 0 || uri.Fragment.Length != 0)
        {
            throw new InvalidOperationException(
                "The Salesforce MCP endpoint must be an HTTPS hosted MCP endpoint on api.salesforce.com.");
        }

        return uri;
    }
}
