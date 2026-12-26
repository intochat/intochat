using System.Text.Json.Serialization;
using IntoChat.Sdk.Connectors.Connections;

namespace IntoChat.Software.Settings.Internal.Settings.Sections.Connections;

internal sealed record ConnectionsSettingsState(
    ConnectionRow[]? Rows = null,
    ConnectorOfferRow[]? Offers = null,
    string[]? ManagedControls = null)
{
    public bool IsManaged(string control) => (ManagedControls ?? []).Contains(control, StringComparer.Ordinal);

    [JsonIgnore] public string? DeviceFlowId { get; init; }
    [JsonIgnore] public string? DeviceFlowUserCode { get; init; }
    [JsonIgnore] public string? DeviceFlowVerificationUri { get; init; }
    [JsonIgnore] public string? DeviceFlowStatus { get; init; }

    public ConnectionsSettingsState ClearDeviceFlow(string? status = null) => this with
    {
        DeviceFlowId = null,
        DeviceFlowUserCode = null,
        DeviceFlowVerificationUri = null,
        DeviceFlowStatus = status,
    };
}