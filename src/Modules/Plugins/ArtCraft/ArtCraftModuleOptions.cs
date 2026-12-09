using DigitalBrain.Modules.Options;

namespace IntoChat.OS.Modules.ArtCraft;

/// <summary>
/// Configuration for the ArtCraft MCP suite and kernel-served WASM studios.
/// One unified MCP suite server (<see cref="BaseUrl"/>) exposes every upstream studio at
/// <c>{BaseUrl}/servers/{studioId}/mcp</c>; individual studios may still override via <see cref="McpEndpoints"/>.
/// </summary>
public sealed class ArtCraftModuleOptions : IModuleOptions
{
    public static string[] HostedOrigins =>
        [.. ArtCraftCatalog.All.Select(static app => $"http://localhost:{app.DefaultWebPort}")];

    public bool Host { get; set; } = true;

    /// <summary>When true, the local ArtCraft MCP suite container registers with Aspire <c>.WithExplicitStart()</c>.</summary>
    public bool ExplicitStartAll { get; set; }

    /// <summary>Base URL of the unified ArtCraft MCP suite server (e.g. <c>http://intochat-prod-artcraft-mcp:8000</c>).</summary>
    public string? BaseUrl { get; set; }

    /// <summary>Container mount root where Brain workspaces live inside the MCP suite container (defaults to <c>/workspaces</c>).</summary>
    public string WorkspaceMountRoot { get; set; } = ArtCraftWorkspaceMount.DefaultMountRoot;

    /// <summary>Optional public CDN/Blob base URL serving extracted ArtCraft WASM bundles at <c>{WebCdnBaseUrl}/{id}-{version}/</c>.</summary>
    public string? WebCdnBaseUrl { get; set; }

    /// <summary>Azure Blob container name holding extracted ArtCraft WASM bundles when <see cref="WebCdnBaseUrl"/> is unset.</summary>
    public string WebBlobContainer { get; set; } = "artcraft-web";

    /// <summary>Optional container registry prefix (e.g. <c>ghcr.io/intochat</c>); when unset, builds <c>craft-mcp.Dockerfile</c> locally.</summary>
    public string? ImageRegistry { get; set; }

    /// <summary>Immutable tag for the prebuilt <c>os-artcraft-mcp</c> suite image.</summary>
    public string ImageTag { get; set; } = "v1.0.0";

    /// <summary>Optional per-studio Streamable-HTTP MCP URL overrides.</summary>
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
        if (!string.IsNullOrWhiteSpace(BaseUrl) && (!Uri.TryCreate(BaseUrl, UriKind.Absolute, out var baseUri) || baseUri.Scheme is not ("http" or "https")))
        {
            throw new ArgumentException($"ArtCraft BaseUrl '{BaseUrl}' must be an absolute http(s) URL.");
        }

        if (!string.IsNullOrWhiteSpace(WebCdnBaseUrl) && (!Uri.TryCreate(WebCdnBaseUrl, UriKind.Absolute, out var cdnUri) || cdnUri.Scheme is not ("http" or "https")))
        {
            throw new ArgumentException($"ArtCraft WebCdnBaseUrl '{WebCdnBaseUrl}' must be an absolute http(s) URL.");
        }

        foreach (var url in McpEndpoints.Values)
        {
            if (url is not null && (!Uri.TryCreate(url, UriKind.Absolute, out var uri) || uri.Scheme is not ("http" or "https")))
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
