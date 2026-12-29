using System.Text.Json.Serialization;
using IntoChat.Sdk.Cloud.Devices.Enrollment;
using IntoChat.Sdk.Cloud.Devices.Routing;

namespace IntoChat.Sdk.Cloud.Devices;

[JsonConverter(typeof(JsonStringEnumConverter<ComputeNodeStatus>))]
public enum ComputeNodeStatus
{
    [JsonStringEnumMemberName("offline")] Offline = 0,
    [JsonStringEnumMemberName("online")] Online = 1,
}

[JsonConverter(typeof(JsonStringEnumConverter<ComputeExecutionTarget>))]
public enum ComputeExecutionTarget
{
    [JsonStringEnumMemberName("connected-client")] ConnectedClient = 0,
    [JsonStringEnumMemberName("cloud-sandbox")] CloudSandbox = 1,
    [JsonStringEnumMemberName("local-unit-host")] LocalUnitHost = 2,
}

[GenerateSerializer, Alias("devices.compute.capability")]
public sealed record ComputeCapabilityAdvertisement(
    [property: Id(0)] string MachineId,
    [property: Id(1)] string DeviceName,
    [property: Id(2)] ComputeConsentMode ConsentMode,
    [property: Id(3)] bool SandboxReady,
    [property: Id(4)] string SandboxRuntime,
    [property: Id(5)] string OsDescription,
    [property: Id(6)] int MaxConcurrency,
    [property: Id(7)] DateTimeOffset HeartbeatAt,
    [property: Id(8)] string? KeyThumbprint = null,
    [property: Id(9)] bool AllowClientCodeSandbox = false,
    [property: Id(10)] string[]? AdvertisedCapabilities = null,
    [property: Id(11)] bool AllowWindowsFolderGateway = false,
    [property: Id(12)] bool AllowConsole = false,
    [property: Id(13)] string[]? ConsentedFolderLabels = null,
    [property: Id(14)] bool ConsoleRequiresPersonApproval = true,
    [property: Id(15)] bool AllowConnectedEngineering = false);

[GenerateSerializer, Alias("devices.compute.node")]
public sealed record ConnectedComputeNode(
    [property: Id(0)] string BrainId,
    [property: Id(1)] string MachineId,
    [property: Id(2)] string DeviceName,
    [property: Id(3)] ComputeConsentMode ConsentMode,
    [property: Id(4)] bool SandboxReady,
    [property: Id(5)] string SandboxRuntime,
    [property: Id(6)] ComputeNodeStatus Status,
    [property: Id(7)] DateTimeOffset LastHeartbeatAt,
    [property: Id(8)] string? KeyThumbprint = null,
    [property: Id(9)] bool AllowClientCodeSandbox = false,
    [property: Id(10)] string[]? AdvertisedCapabilities = null,
    [property: Id(11)] bool AllowWindowsFolderGateway = false,
    [property: Id(12)] bool AllowConsole = false,
    [property: Id(13)] string[]? ConsentedFolderLabels = null,
    [property: Id(14)] bool ConsoleRequiresPersonApproval = true,
    [property: Id(15)] bool AllowConnectedEngineering = false)
{
    public bool AdvertisesCodeSandbox => ClientComputeConsentPolicy.HasCodeSandboxCapability(AdvertisedCapabilities);
    public bool AdvertisesWindowsFolderGateway => ClientComputeConsentPolicy.HasWindowsFolderGatewayCapability(AdvertisedCapabilities);
    public bool AdvertisesConsole => ClientComputeConsentPolicy.HasConsoleCapability(AdvertisedCapabilities);
    public bool AdvertisesConnectedEngineering => ClientComputeConsentPolicy.HasConnectedEngineeringCapability(AdvertisedCapabilities);

    public bool IsEligibleForSovereignCompute =>
        Status == ComputeNodeStatus.Online
        && ClientComputeConsentPolicy.IsEligibleForCodeSandbox(ConsentMode, AllowClientCodeSandbox, SandboxReady, AdvertisedCapabilities);

    public bool IsEligibleForWindowsFolderGateway =>
        Status == ComputeNodeStatus.Online && AllowWindowsFolderGateway && AdvertisesWindowsFolderGateway;

    public bool IsEligibleForConsole =>
        Status == ComputeNodeStatus.Online && AllowConsole && AdvertisesConsole;

    public bool IsEligibleForConnectedEngineering =>
        Status == ComputeNodeStatus.Online
        && ClientComputeConsentPolicy.IsEligibleForConnectedEngineering(AllowConnectedEngineering, AdvertisedCapabilities);
}

public sealed record ComputeRouteDecision(
    ComputeExecutionTarget Target,
    ConnectedComputeNode? Node,
    string Reason);

[GenerateSerializer, Alias("devices.compute.sandbox-request")]
public sealed record ConnectedSandboxRequest(
    [property: Id(0)] string JobId,
    [property: Id(1)] string BrainId,
    [property: Id(2)] string AppKey,
    [property: Id(3)] string Version,
    [property: Id(4)] string Digest,
    [property: Id(5)] string AssemblyBase64,
    [property: Id(6)] string Command,
    [property: Id(7)] string? PayloadJson,
    [property: Id(8)] string? StateJson,
    [property: Id(9)] string? SettingsJson,
    [property: Id(10)] string? KernelCallbackUrl,
    [property: Id(11)] string AppToken,
    [property: Id(12)] string[] AllowedContracts);

[GenerateSerializer, Alias("devices.compute.sandbox-response")]
public sealed record ConnectedSandboxResponse(
    [property: Id(0)] bool Handled,
    [property: Id(1)] string? ResultJson,
    [property: Id(2)] string? UpdatedStateJson,
    [property: Id(3)] string? Error,
    [property: Id(4)] string? ExecutedByMachineId = null);
