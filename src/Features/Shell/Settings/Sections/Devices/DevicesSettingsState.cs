using System.Text.Json.Serialization;
using DigitalBrain.Rules;
using IntoChat.ComputeFabric;
using IntoChat.Mesh;
using IntoChat.OS.Apps.Settings.Fields;
using IntoChat.OS.Contracts;
using IntoChat.OS.Modules.Apps;
using IntoChat.OS.Modules.Devices;
using IntoChat.OS.Modules.Devices.Link;
using IntoChat.OS.Modules.Identity.Contracts.Devices;
using IntoChat.OS.Modules.Infrastructure.Cloud;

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
    [JsonIgnore] public HostSystemUpdateSnapshot? SystemUpdate { get; init; }
    [JsonIgnore] public HostSiliconReport? SiliconSelfTest { get; init; }
    [JsonIgnore] public string? SovereignPeerInviteUri { get; init; }
    [JsonIgnore] public string? SovereignPeerInviteQrSvg { get; init; }
    [JsonIgnore] public HostMeshTunnelStatus? MeshTunnelStatus { get; init; }
    [JsonIgnore] public IntoChatCloudSnapshot? IntoChatCloud { get; init; }

    public DevicesSettingsState ToggleManualPairing() => this with
    {
        ShowManualPairingForm = !ShowManualPairingForm,
        DevicePairingFeedback = null,
        DevicePairingFeedbackIsError = false,
    };

    [IgnoreExplore]
    public DevicesSettingsState WithFeedback(string feedback, bool isError = false, bool clearPending = false) => clearPending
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
    public DevicesSettingsState ApplyLinkStatus(LinkStatus status) => this with
    {
        DeviceLinkState = status.State,
        DeviceLinkServer = status.Server?.AbsoluteUri.TrimEnd('/'),
        DeviceLinkCircleId = status.CircleId,
        DeviceLinkLastContactedAt = status.LastContactedAt,
        DeviceLinkCapabilities = status.AdvertisedCapabilities ?? [],
        AllowClientCodeSandbox = status.AllowClientCodeSandbox,
        AllowWindowsFolderGateway = status.AllowWindowsFolderGateway,
        AllowConsole = status.AllowConsole,
        AllowConnectedEngineering = status.AllowConnectedEngineering,
    };

    [IgnoreExplore]
    public DevicesSettingsState ApplyAuthorityConsent(DeviceConsentState authorityState) => this with
    {
        AllowClientCodeSandbox = authorityState.AllowClientCodeSandbox,
        AllowWindowsFolderGateway = authorityState.AllowWindowsFolderGateway,
        AllowConsole = authorityState.AllowConsole,
        AllowConnectedEngineering = authorityState.AllowConnectedEngineering,
        AllowLanMobile = authorityState.AllowLanMobile,
    };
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
