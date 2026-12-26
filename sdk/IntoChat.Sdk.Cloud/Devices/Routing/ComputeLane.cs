using IntoChat.Sdk.Cloud.Devices;
using IntoChat.Sdk.Cloud.Devices.Enrollment;
using System.Text.Json.Serialization.Metadata;
using IntoChat.Sdk.Cloud.Link;

namespace IntoChat.Sdk.Cloud.Devices.Routing;

public interface IComputeLaneStream<TRequest, TResponse>
    where TRequest : class where TResponse : class
{
    Task<ComputeLaneFrame<TResponse>> Decode(string line);
    TResponse Failure(TRequest request, string error, string machineId);
}

public abstract class ComputeLane<TRequest, TResponse>(
    string name,
    string capability,
    JsonTypeInfo<TRequest> requestJson,
    JsonTypeInfo<TResponse> responseJson,
    string target,
    string fallback,
    IComputeLaneStream<TRequest, TResponse>? stream = null)
    where TRequest : class where TResponse : class
{
    public string Name { get; } = name;
    public string Capability { get; } = capability;
    public JsonTypeInfo<TRequest> RequestJson { get; } = requestJson;
    public JsonTypeInfo<TResponse> ResponseJson { get; } = responseJson;
    public string Target { get; } = target;
    public string Fallback { get; } = fallback;
    public IComputeLaneStream<TRequest, TResponse>? Stream { get; } = stream;

    public abstract bool IsEligible(ConnectedComputeNode node);
    public abstract TimeSpan Timeout(TRequest request, TimeSpan availability);
    public abstract TResponse StampExecutedBy(TResponse response, string machineId);
}

public readonly record struct ComputeLaneFrame<TResponse>(TResponse? Result, string? Error) where TResponse : class;

public static class ComputeLanes
{
    public static readonly ComputeLane<ConnectedSandboxRequest, ConnectedSandboxResponse> Sandbox = new SandboxComputeLane();
    public static readonly ComputeLane<PcResourceRequest, PcResourceResponse> Folders = new PcResourceComputeLane(
        "folders", static node => node.IsEligibleForWindowsFolderGateway, "Mode B consented folders (IWindowsFolderGateway)");
    public static readonly ComputeLane<PcResourceRequest, PcResourceResponse> Console = new PcResourceComputeLane(
        "console", static node => node.IsEligibleForConsole, "Mode B [PersonOnly] console (IConsole)");

    private sealed class SandboxComputeLane() : ComputeLane<ConnectedSandboxRequest, ConnectedSandboxResponse>(
        "sandbox",
        RemoteSynapseCapabilities.Sandbox,
        DeviceWireJson.Default.ConnectedSandboxRequest,
        DeviceWireJson.Default.ConnectedSandboxResponse,
        $"sovereign Plane 1 compute ({ClientComputeConsentPolicy.CodeSandboxCapability})",
        "cloud or local sandbox")
    {
        public override bool IsEligible(ConnectedComputeNode node) => node.IsEligibleForSovereignCompute;
        public override TimeSpan Timeout(ConnectedSandboxRequest request, TimeSpan availability) => availability;
        public override ConnectedSandboxResponse StampExecutedBy(ConnectedSandboxResponse response, string machineId)
            => string.IsNullOrWhiteSpace(response.ExecutedByMachineId) ? response with { ExecutedByMachineId = machineId } : response;
    }

    private sealed class PcResourceComputeLane(string name, Func<ConnectedComputeNode, bool> isEligible, string target)
        : ComputeLane<PcResourceRequest, PcResourceResponse>(
            name,
            RemoteSynapseCapabilities.PcResource,
            DeviceWireJson.Default.PcResourceRequest,
            DeviceWireJson.Default.PcResourceResponse,
            target,
            "no PC resource access")
    {
        public override bool IsEligible(ConnectedComputeNode node) => isEligible(node);
        public override TimeSpan Timeout(PcResourceRequest request, TimeSpan availability)
            => TimeSpan.FromSeconds(Math.Clamp(request.TimeoutSeconds, 5, 270) + 10);
        public override PcResourceResponse StampExecutedBy(PcResourceResponse response, string machineId)
            => string.IsNullOrWhiteSpace(response.ExecutedByMachineId) ? response with { ExecutedByMachineId = machineId } : response;
    }
}
