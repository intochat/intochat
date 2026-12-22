using System.Text.Json.Serialization;
using IntoChat.OS.Capabilities.Connections.Catalog;

namespace IntoChat.OS.Apps.Settings.Sections;

public sealed record ConnectionsSettingsState(
    ConnectionRow[]? Rows = null,
    ConnectorOfferRow[]? Offers = null,
    string[]? ManagedControls = null,
    bool? WebhooksTunnelOn = null,
    bool WebhooksTunnelManaged = false,
    bool WebhooksTunnelOwner = false)
{
    public bool IsManaged(string control) => (ManagedControls ?? []).Contains(control, StringComparer.Ordinal);

    [JsonIgnore] public string? DeviceFlowId { get; init; }
    [JsonIgnore] public string? DeviceFlowUserCode { get; init; }
    [JsonIgnore] public string? DeviceFlowVerificationUri { get; init; }
    [JsonIgnore] public string? DeviceFlowStatus { get; init; }

    [IgnoreExplore]
    public ConnectionsSettingsState ClearDeviceFlow(string? status = null) => this with
    {
        DeviceFlowId = null,
        DeviceFlowUserCode = null,
        DeviceFlowVerificationUri = null,
        DeviceFlowStatus = status,
    };
}
