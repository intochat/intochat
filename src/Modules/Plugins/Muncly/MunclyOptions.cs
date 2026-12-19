using DigitalBrain.Modules.Options;
using IntoChat.OS.Modules.Plugins.ConnectorKit;

namespace IntoChat.Muncly;

public sealed class MunclyOptions : IModuleOptions
{
    public const string DefaultMcpServerName = "muncly-crm";
    internal const string EmbedHttpClientName = "muncly-embed";
    internal static readonly TimeSpan EmbedCheckBudget = TimeSpan.FromSeconds(5);

    [Setting]
    public string? BaseUrl { get; set; }

    [Setting]
    public string? ToolSets { get; set; }

    [Setting]
    public string[]? AllowedTools { get; set; }

    [Setting]
    public bool Enabled { get; set; } = true;

    public string? BuildMcpEndpointUrl()
    {
        if (string.IsNullOrWhiteSpace(BaseUrl) || !Uri.TryCreate(BaseUrl.Trim(), UriKind.Absolute, out var uri))
        {
            return null;
        }
        var root = uri.GetLeftPart(UriPartial.Authority).TrimEnd('/');
        var mcp = $"{root}/api/mcp";
        return !string.IsNullOrWhiteSpace(ToolSets) ? mcp + $"?sets={Uri.EscapeDataString(ToolSets.Trim())}" : mcp;
    }

    public void Validate()
    {
        if (!string.IsNullOrWhiteSpace(BaseUrl))
        {
            if (!Uri.TryCreate(BaseUrl.Trim(), UriKind.Absolute, out var uri)
                || !string.IsNullOrEmpty(uri.UserInfo)
                || string.IsNullOrWhiteSpace(uri.Host))
            {
                throw new ArgumentException("Muncly BaseUrl must be an absolute https URL (http is allowed only for loopback) without credentials.");
            }
            if (!HttpsEndpoint.IsValid(uri, requireHttps: true, allowLoopbackHttp: true))
            {
                throw new ArgumentException("Muncly BaseUrl must use https (http is allowed only for loopback).");
            }
        }
        if (AllowedTools is not null && AllowedTools.Any(string.IsNullOrWhiteSpace))
        {
            throw new ArgumentException("Muncly AllowedTools entries must be non-empty.");
        }
    }
}
