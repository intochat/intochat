using System.Text.Json.Serialization;
using DigitalBrain;
using DigitalBrain.Rules;
using DigitalBrain.UI;
using IntoChat.ComputeFabric;
using IntoChat.Mesh;
using IntoChat.SystemLifecycle;
using IntoChat.OS.Apps.Settings.Fields;
using IntoChat.OS.Contracts;
using IntoChat.OS.Host.Configuration;
using IntoChat.OS.Modules.Apps;
using IntoChat.OS.Modules.Devices;
using IntoChat.OS.Modules.Devices.Link;
using IntoChat.OS.UI;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using static IntoChat.OS.UI.Kit;

namespace IntoChat.OS.Apps.Settings.Sections;


public sealed record DevicesSettingsState(
    bool IsCloudTopology = false,
    string CloudLinkUrl = DeviceEnrollUri.DefaultCloudUrl,
    LinkState DeviceLinkState = LinkState.NotJoined,
    string? DeviceLinkServer = null,
    string? DeviceLinkCircleId = null,
    DateTimeOffset? DeviceLinkLastContactedAt = null,
    string[]? DeviceLinkCapabilities = null,
    bool AllowClientCodeSandbox = false,
    bool AllowWindowsFolderGateway = false,
    bool AllowConsole = false,
    bool AllowConnectedEngineering = false,
    bool AllowLanMobile = false,
    bool ShowManualPairingForm = false,
    string? DevicePairingFeedback = null,
    bool DevicePairingFeedbackIsError = false,
    SettingsEnrolledDeviceRow[]? EnrolledDevices = null,
    IReadOnlyList<UserVariableEntry>? Variables = null)
{
    public DevicesSettingsState()
        : this(AllowClientCodeSandbox: ClientComputeConsentPolicy.DefaultAllowClientCodeSandboxForCurrentPlatform())
    {
    }

    [JsonIgnore] public string? MintedEnrollmentCode { get; init; }
    [JsonIgnore] public DateTimeOffset? MintedEnrollmentExpiresAt { get; init; }
    [JsonIgnore] public string? MintedEnrollmentHandoffUri { get; init; }
    [JsonIgnore] public string? PendingEnrollmentServerOrigin { get; init; }
    [JsonIgnore] public DateTimeOffset? PendingEnrollmentExpiresAt { get; init; }
    [JsonIgnore] public ComputeFabricSnapshot? ComputeFabric { get; init; }
    [JsonIgnore] public NvidiaPairPinTicket? ActivePairPinTicket { get; init; }
    [JsonIgnore] public MeshStatusSnapshot? MeshStatus { get; init; }
    [JsonIgnore] public SystemUpdateSnapshot? SystemUpdate { get; init; }
    [JsonIgnore] public SiliconValidationReport? SiliconSelfTest { get; init; }
    [JsonIgnore] public string? SovereignPeerInviteUri { get; init; }
    [JsonIgnore] public string? SovereignPeerInviteQrSvg { get; init; }
    [JsonIgnore] public IntoChat.Mesh.Domain.MeshTunnelSupervisorStatus? MeshTunnelStatus { get; init; }
    [JsonIgnore] public IntoChat.OS.Modules.Infrastructure.Cloud.IntoChatCloudSnapshot? IntoChatCloud { get; init; }

    public DevicesSettingsState ToggleManualPairing() => this with
    {
        ShowManualPairingForm = !ShowManualPairingForm,
        DevicePairingFeedback = null,
        DevicePairingFeedbackIsError = false,
    };

    [IgnoreExplore]
    public DevicesSettingsState WithFeedback(string feedback, bool isError = false, bool clearPending = false)
        => clearPending
            ? this with { PendingEnrollmentServerOrigin = null, PendingEnrollmentExpiresAt = null, DevicePairingFeedback = feedback, DevicePairingFeedbackIsError = isError }
            : this with { DevicePairingFeedback = feedback, DevicePairingFeedbackIsError = isError };

    [IgnoreExplore]
    public bool? GetConsent(string key, bool inModels, ModelsBillingSettingsState models) => key switch
    {
        SettingsControls.AllowClientCodeSandbox => inModels ? models.AllowClientCodeSandbox : AllowClientCodeSandbox,
        SettingsControls.AllowWindowsFolderGateway => AllowWindowsFolderGateway,
        SettingsControls.AllowConsole => AllowConsole,
        SettingsControls.AllowConnectedEngineering => AllowConnectedEngineering,
        SettingsControls.AllowLanMobile => AllowLanMobile,
        _ => null,
    };

    [IgnoreExplore]
    public DevicesSettingsState WithConsent(string key, bool isOn) => key switch
    {
        SettingsControls.AllowClientCodeSandbox => this with { AllowClientCodeSandbox = isOn },
        SettingsControls.AllowWindowsFolderGateway => this with { AllowWindowsFolderGateway = isOn },
        SettingsControls.AllowConsole => this with { AllowConsole = isOn },
        SettingsControls.AllowLanMobile => this with { AllowLanMobile = isOn },
        _ => this with { AllowConnectedEngineering = isOn },
    };

    [IgnoreExplore]
    public DevicesSettingsState ApplyLinkStatus(LinkStatus status, bool preserveStoredToggles = false)
    {
        var vars = Variables ?? [];
        bool HasVar(string k) => preserveStoredToggles && vars.Any(v => string.Equals(v.Key, k, StringComparison.Ordinal));
        return this with
        {
            DeviceLinkState = status.State,
            DeviceLinkServer = status.Server?.AbsoluteUri.TrimEnd('/'),
            DeviceLinkCircleId = status.CircleId,
            DeviceLinkLastContactedAt = status.LastContactedAt,
            DeviceLinkCapabilities = status.AdvertisedCapabilities ?? [],
            AllowClientCodeSandbox = HasVar(ClientComputeConsentPolicy.SettingsVariableKey) ? AllowClientCodeSandbox : status.AllowClientCodeSandbox,
            AllowWindowsFolderGateway = HasVar(ClientComputeConsentPolicy.AllowWindowsFolderGatewayVariableKey) ? AllowWindowsFolderGateway : status.AllowWindowsFolderGateway,
            AllowConsole = HasVar(ClientComputeConsentPolicy.AllowConsoleVariableKey) ? AllowConsole : status.AllowConsole,
            AllowConnectedEngineering = HasVar(ClientComputeConsentPolicy.AllowConnectedEngineeringVariableKey) ? AllowConnectedEngineering : status.AllowConnectedEngineering,
        };
    }
}

public sealed record SettingsEnrolledDeviceRow(
    string MachineId,
    string DeviceName,
    bool Online,
    bool Revoked,
    DateTimeOffset EnrolledAt,
    DateTimeOffset? LastHeartbeatAt,
    string[] AdvertisedCapabilities,
    string[] ConsentedFolders);
