using DigitalBrain.Modules.Options;
using IntoChat.OS.Modules.Plugins.ConnectorKit;

namespace IntoChat.OS.Modules.ArtCraft;

public sealed class ArtCraftModuleOptions : IModuleOptions
{
    public static string[] HostedOrigins =>
        [.. ArtCraftCatalog.All.Select(static app => $"http://localhost:{app.DefaultWebPort}")];

    public bool Host { get; set; } = true;

    public bool ExplicitStartAll { get; set; }

    public string? BaseUrl { get; set; }

    public string WorkspaceMountRoot { get; set; } = ArtCraftWorkspaceMount.DefaultMountRoot;

    public string WebBlobContainer { get; set; } = "artcraft-web";

    public string? ImageRegistry { get; set; }

    public string ImageTag { get; set; } = "v1.0.0";

    public Dictionary<string, string?> McpEndpoints { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    public string? ResolveMcpUrl(StudioId studio)
    {
        if (McpEndpoints.TryGetValue(studio.Value, out var explicitUrl) && !string.IsNullOrWhiteSpace(explicitUrl))
        {
            return explicitUrl.Trim();
        }

        return !string.IsNullOrWhiteSpace(BaseUrl) && studio.Descriptor.HasUpstreamMcp
            ? $"{BaseUrl.Trim().TrimEnd('/')}/servers/{studio.Value}/mcp"
            : null;
    }

    public string? GetMcp(string appId)
        => StudioId.TryParse(appId, out var studio) ? ResolveMcpUrl(studio) : null;

    public void SetMcp(string appId, string? url)
        => McpEndpoints[StudioId.Parse(appId).Value] = url;

    public ArtCraftModuleOptions WithHostedApps()
    {
        Host = true;
        return this;
    }

    public void Validate()
    {
        if (!string.IsNullOrWhiteSpace(BaseUrl) && !HttpsEndpoint.TryParseHttp(BaseUrl, out _))
        {
            throw new ArgumentException($"ArtCraft BaseUrl '{BaseUrl}' must be an absolute http(s) URL.");
        }

        foreach (var url in McpEndpoints.Values)
        {
            if (url is not null && !HttpsEndpoint.TryParseHttp(url, out _))
            {
                throw new ArgumentException($"ArtCraft endpoint '{url}' must be an absolute http(s) URL.");
            }
        }
    }

    internal (ArtCraftAppDescriptor Descriptor, string? McpUrl, string WebPath) For(StudioId studio)
    {
        var descriptor = studio.Descriptor;
        return (descriptor, ResolveMcpUrl(studio), descriptor.StaticWebPath);
    }
}
