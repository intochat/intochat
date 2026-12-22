namespace DigitalBrain.Capabilities.Connections.Connectors;

public sealed record OAuthDeviceMethod(
    string Id,
    string DeviceAuthorizationEndpoint,
    string TokenEndpoint,
    string[] Scopes,
    string? DefaultClientId = null,
    string? IntegrationId = null,
    string ClientIdField = "ClientId",
    string? DisplayName = null)
{
    public Dictionary<string, string> AuthorizationParameters { get; init; } = new(StringComparer.Ordinal);
}
