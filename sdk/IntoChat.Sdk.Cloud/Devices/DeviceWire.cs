using IntoChat.Sdk.AI;
using IntoChat.Sdk.Cloud.Link;
using System.Text.Json;
using System.Text.Json.Serialization;
using IntoChat.Sdk.AI.Agents;
using IntoChat.Sdk.AI.Audio;
using IntoChat.Sdk.AI.Knowledge;
using IntoChat.Sdk.AI.Models;

namespace IntoChat.Sdk.Cloud.Devices;

public static class CircleRoutes
{
    public const string Prefix = "/circle/v1";
    public const string Enroll = Prefix + "/enroll";
    public const string Refresh = Prefix + "/refresh";
    public const string Leave = Prefix + "/leave";
    public const string Status = Prefix + "/status";
    public const string Journal = Prefix + "/journal/{brainId}";
    public const string JournalSnapshot = Prefix + "/journal/{brainId}/snapshot";
    public const string Store = Prefix + "/store";
    public const string StorePackage = Prefix + "/store/{publisher}/{name}/{version}";
    public const string Files = Prefix + "/files/{brainId}/{**path}";
    public const string MachineProofHeader = "X-Machine-Proof";
    public const string InstallIdHeader = "X-IntoChat-Install-Id";

    public static string JournalFor(string brainId) => Prefix + "/journal/" + Uri.EscapeDataString(brainId);
    public static string JournalSnapshotFor(string brainId) => JournalFor(brainId) + "/snapshot";
    public static string StorePackageFor(string publisher, string name, string version)
        => Prefix + "/store/" + Uri.EscapeDataString(publisher) + "/" + Uri.EscapeDataString(name) + "/" + Uri.EscapeDataString(version);

    public static string FilesFor(string brainId, string path)
    {
        ArgumentNullException.ThrowIfNull(path);
        var segments = path.Split('/', StringSplitOptions.RemoveEmptyEntries).Select(Uri.EscapeDataString);
        return Prefix + "/files/" + Uri.EscapeDataString(brainId) + "/" + string.Join('/', segments);
    }
}

public static class DeviceRoutes
{
    public const string Models = CircleRoutes.Prefix + "/models";
    public const int WaitSeconds = 25;
    public const string Catalog = CircleRoutes.Prefix + "/compute/models";
    public const string Chat = CircleRoutes.Prefix + "/compute/chat";
    public const string ComputeCapability = CircleRoutes.Prefix + "/compute/capability";
    public const string ComputeNodes = CircleRoutes.Prefix + "/compute/nodes";
    public const string TunnelNext = CircleRoutes.Prefix + "/tunnel/next";
    public const string TunnelResult = CircleRoutes.Prefix + "/tunnel/{callId}/result";
    public const string TunnelStream = CircleRoutes.Prefix + "/tunnel/{callId}/stream";
    public const string TunnelDispatch = CircleRoutes.Prefix + "/tunnel/dispatch";

    public static string TunnelResultFor(string callId) => CircleRoutes.Prefix + "/tunnel/" + Uri.EscapeDataString(callId) + "/result";
    public static string TunnelStreamFor(string callId) => CircleRoutes.Prefix + "/tunnel/" + Uri.EscapeDataString(callId) + "/stream";
}

public sealed record EnrollRequest(string Code, string MachinePublicKeySpki, string MachineId, string MachineName, string OsDescription, string? InstallId = null);
public sealed record CircleInfo(string Id, string Name, string Role);
public sealed record CircleEndpoints(string Journal, string Store, string Files);
public sealed record EnrollResponse(
    string MachineCredentialId, string AccessToken, DateTimeOffset AccessExpiresAt,
    string RefreshToken, DateTimeOffset RefreshExpiresAt, CircleInfo Circle, bool PendingAccount, CircleEndpoints Endpoints);

[JsonConverter(typeof(JsonStringEnumConverter<EnrollErrorKind>))]
public enum EnrollErrorKind
{
    [JsonStringEnumMemberName("rejected")] Rejected,
    [JsonStringEnumMemberName("expired")] Expired,
    [JsonStringEnumMemberName("rate_limited")] RateLimited,
}

public sealed record EnrollError(EnrollErrorKind Kind);
public sealed record RefreshRequest(string RefreshToken);
public sealed record CircleStatusResponse(string CircleId, string CircleName, string Role, bool PendingAccount, bool Revoked, string MachineId);

[GenerateSerializer, Alias("devices.link.advertised-model")]
public sealed record AdvertisedModel([property: Id(0)] string Id, [property: Id(1)] string Name, [property: Id(2)] string Family, [property: Id(3)] Abilities Can);

[GenerateSerializer, Alias("devices.link.models-report")]
public sealed record ModelsReport([property: Id(0)] string DeviceName, [property: Id(1)] AdvertisedModel[] Models);

[GenerateSerializer, Alias("devices.link.device-message")]
public sealed record DeviceMessage([property: Id(0)] string Role, [property: Id(1)] string Text);

[GenerateSerializer, Alias("devices.link.device-chat-job")]
public sealed record DeviceChatJob(
    [property: Id(0)] string JobId, [property: Id(1)] string Model, [property: Id(2)] DeviceMessage[] Messages,
    [property: Id(3)] float? Temperature, [property: Id(4)] int? MaxOutputTokens, [property: Id(5)] string? TraceParent);

[GenerateSerializer, Alias("devices.link.device-chunk")]
public sealed record DeviceChunk(
    [property: Id(0)] string? Delta, [property: Id(1)] bool Done = false, [property: Id(2)] string? Error = null,
    [property: Id(3)] int? InputTokens = null, [property: Id(4)] int? OutputTokens = null);

public sealed record BrainDeviceModels(string MachineId, string DeviceName, AdvertisedModel[] Models);
public sealed record BrainDevicesResponse(string Brain, BrainDeviceModels[] Devices);
public sealed record BrainChatRequest(string Brain, string Device, DeviceChatJob Job);
public sealed record BrainComputeNodesResponse(string Brain, ComputeCapabilityAdvertisement[] Nodes);

[JsonSourceGenerationOptions(JsonSerializerDefaults.Web)]
[JsonSerializable(typeof(BrainDeviceModels))]
[JsonSerializable(typeof(BrainDevicesResponse))]
[JsonSerializable(typeof(BrainChatRequest))]
[JsonSerializable(typeof(BrainComputeNodesResponse))]
[JsonSerializable(typeof(RemoteSynapseCall))]
[JsonSerializable(typeof(RemoteSynapseResult))]
[JsonSerializable(typeof(RemoteSynapseChunk))]
[JsonSerializable(typeof(PcResourceRequest))]
[JsonSerializable(typeof(PcResourceResponse))]
[JsonSerializable(typeof(SandboxStreamChunk))]
[JsonSerializable(typeof(FolderResourcePayload))]
[JsonSerializable(typeof(ConsoleResourcePayload))]
[JsonSerializable(typeof(FolderResourceResult))]
[JsonSerializable(typeof(ConsoleResourceResult))]
[JsonSerializable(typeof(ConnectedResourceEntry))]
[JsonSerializable(typeof(ConnectedResourceEntry[]))]
[JsonSerializable(typeof(ConnectedPcResourceNode))]
[JsonSerializable(typeof(ConnectedPcResourceNode[]))]
[JsonSerializable(typeof(RemotePcShellOutcome))]
[JsonSerializable(typeof(PendingDeviceEnrollmentInfo))]
[JsonSerializable(typeof(ComputeConsentMode))]
[JsonSerializable(typeof(ClientDevicePlatform))]
[JsonSerializable(typeof(ComputeNodeStatus))]
[JsonSerializable(typeof(ComputeExecutionTarget))]
[JsonSerializable(typeof(ComputeCapabilityAdvertisement))]
[JsonSerializable(typeof(ConnectedComputeNode))]
[JsonSerializable(typeof(ConnectedComputeNode[]))]
[JsonSerializable(typeof(ConnectedSandboxRequest))]
[JsonSerializable(typeof(ConnectedSandboxResponse))]
[JsonSerializable(typeof(EnrollRequest))]
[JsonSerializable(typeof(EnrollResponse))]
[JsonSerializable(typeof(EnrollError))]
[JsonSerializable(typeof(RefreshRequest))]
[JsonSerializable(typeof(CircleStatusResponse))]
[JsonSerializable(typeof(MachineProofHeader))]
[JsonSerializable(typeof(MachineProofPayload))]
[JsonSerializable(typeof(AdvertisedModel))]
[JsonSerializable(typeof(ModelsReport))]
[JsonSerializable(typeof(DeviceMessage))]
[JsonSerializable(typeof(DeviceChatJob))]
[JsonSerializable(typeof(DeviceChunk))]
[JsonSerializable(typeof(LinkState))]
[JsonSerializable(typeof(LinkStatus))]
public sealed partial class DeviceWireJson : JsonSerializerContext;
