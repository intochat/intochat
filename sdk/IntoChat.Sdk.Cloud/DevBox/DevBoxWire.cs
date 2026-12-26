using System.Text.Json.Serialization;
using IntoChat.Sdk.AI.Devices;
using IntoChat.Sdk.Cloud.Devices;
using IntoChat.Sdk.Cloud.Devices.Enrollment;
using IntoChat.Sdk.Cloud.Devices.Routing;

namespace IntoChat.Sdk.Cloud.DevBox;

[JsonSerializable(typeof(DevBoxPlacementKind))]
[JsonSerializable(typeof(DevBoxLifecycleState))]
[JsonSerializable(typeof(DevBoxPlacement))]
[JsonSerializable(typeof(DevBoxSpec))]
[JsonSerializable(typeof(WorktreeLease))]
[JsonSerializable(typeof(DevBoxInfo))]
[JsonSerializable(typeof(DevBoxCommandResult))]
[JsonSerializable(typeof(DevBoxAspireResource))]
[JsonSerializable(typeof(DevBoxAspireResource[]))]
[JsonSerializable(typeof(DevBoxAspireSpan))]
[JsonSerializable(typeof(DevBoxAspireSpan[]))]
[JsonSerializable(typeof(DevBoxAspireLogLine))]
[JsonSerializable(typeof(DevBoxAspireLogLine[]))]
[JsonSerializable(typeof(DevBoxAspireStatus))]
[JsonSerializable(typeof(DevBoxReadyChanged))]
[JsonSerializable(typeof(DevBoxGitChanged))]
[JsonSerializable(typeof(DevBoxWorkspaceMutated))]
[JsonSerializable(typeof(AspireHostLifecycleChanged))]
[JsonSerializable(typeof(AspireResourceStateChanged))]
[JsonSerializable(typeof(AspireSpanErrored))]
[JsonSerializable(typeof(DevBoxAgentRequest))]
[JsonSerializable(typeof(DevBoxAgentResponse))]
[JsonSerializable(typeof(InoWorktreeSession))]
[JsonSerializable(typeof(InoWorktreeSession[]))]
[JsonSerializable(typeof(InoDartDiagnostic))]
[JsonSerializable(typeof(InoDartDiagnostic[]))]
[JsonSerializable(typeof(InoDartOutlineItem))]
[JsonSerializable(typeof(InoDartOutlineItem[]))]
[JsonSerializable(typeof(InoWorktreeCommitResult))]
[JsonSerializable(typeof(InoDelegatedMissionResult))]
public sealed partial class DevBoxJson : JsonSerializerContext;

public interface ILocalDevBoxExecutor
{
    Task<DevBoxAgentResponse> ExecuteAsync(DevBoxAgentRequest request, CancellationToken ct = default);
}

public static class DevBoxComputeLanes
{
    public static readonly ComputeLane<DevBoxAgentRequest, DevBoxAgentResponse> DevBox = new DevBoxComputeLane();

    private sealed class DevBoxComputeLane() : ComputeLane<DevBoxAgentRequest, DevBoxAgentResponse>(
        name: "devbox",
        capability: DevBoxTunnelProtocol.RemoteSynapseCapability,
        requestJson: DevBoxWireJson.Default.DevBoxAgentRequest,
        responseJson: DevBoxWireJson.Default.DevBoxAgentResponse,
        target: "DevBox workspace execution (IDevBox)",
        fallback: "Cloud DevBox container or local direct workspace")
    {
        public override bool IsEligible(ConnectedComputeNode node) => node.IsEligibleForConnectedEngineering;
        public override TimeSpan Timeout(DevBoxAgentRequest request, TimeSpan availability)
            => TimeSpan.FromSeconds(Math.Clamp(request.TimeoutSeconds, 15, 900));
        public override DevBoxAgentResponse StampExecutedBy(DevBoxAgentResponse response, string machineId)
            => string.IsNullOrWhiteSpace(response.ExecutedByMachineId)
                ? response with { ExecutedByMachineId = machineId }
                : response;
    }
}
