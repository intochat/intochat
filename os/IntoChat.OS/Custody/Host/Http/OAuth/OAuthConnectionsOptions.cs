using IntoChat.Capabilities.Connections;
using IntoChat.Sdk.Connectors.Connections;
using IntoChat.Sdk.Orleans;

namespace IntoChat.Host.Http.OAuth;

public sealed class OAuthConnectionsOptions
{
    public const string DefaultProductName = "DigitalBrain";
    public const string DefaultHttpClientName = "DigitalBrain.Connections.OAuth";
    public const string DefaultMeteredHttpClientName = "DigitalBrain.Connections.OAuth.Metered";
    public const string DefaultDeviceHttpClientName = "DigitalBrain.Connections.OAuthDevice";

    public static string SectionName => ConnectionsConfiguration.SectionName;
    public Uri? PublicOrigin { get; set; }
    public string ProductName { get; set; } = DefaultProductName;
    public string? ConfigHint { get; set; }
    public string HttpClientName { get; set; } = DefaultHttpClientName;
    public string MeteredHttpClientName { get; set; } = DefaultMeteredHttpClientName;
    public string DeviceHttpClientName { get; set; } = DefaultDeviceHttpClientName;
    public Dictionary<string, string> TokenEndpoints { get; set; } = new(StringComparer.Ordinal);
    public Dictionary<string, string> DeviceAuthorizationEndpoints { get; set; } = new(StringComparer.Ordinal);
    public TimeSpan LoginLifetime { get; set; } = TimeSpan.FromMinutes(10);
    public int PendingLoginCapacity { get; set; } = 128;

    internal string ResolvedProductName => string.IsNullOrWhiteSpace(ProductName) ? DefaultProductName : ProductName;
    internal string ResolvedConfigHint => string.IsNullOrWhiteSpace(ConfigHint) ? ConnectionsConfiguration.PublicOriginKey : ConfigHint;
    internal string ResolvedHttpClientName => string.IsNullOrWhiteSpace(HttpClientName) ? DefaultHttpClientName : HttpClientName;
    internal string ResolvedMeteredHttpClientName => string.IsNullOrWhiteSpace(MeteredHttpClientName) ? DefaultMeteredHttpClientName : MeteredHttpClientName;
    internal string ResolvedDeviceHttpClientName => string.IsNullOrWhiteSpace(DeviceHttpClientName) ? DefaultDeviceHttpClientName : DeviceHttpClientName;
}
