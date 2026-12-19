using System.Text.Json.Serialization;
using DigitalBrain;
using DigitalBrain.Capabilities.Connections;
using DigitalBrain.Capabilities.Connections.Catalog;
using DigitalBrain.Rules;
using DigitalBrain.UI;
using IntoChat.OS.Apps.Settings.Fields;
using IntoChat.OS.Modules.Apps;
using IntoChat.OS.UI;
using static IntoChat.OS.UI.Kit;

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
