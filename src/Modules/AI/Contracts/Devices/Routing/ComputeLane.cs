using System.Text.Json.Serialization.Metadata;
using IntoChat.OS.Modules.Devices.Link;

namespace IntoChat.OS.Modules.Devices;

public sealed record ComputeLane<TRequest, TResponse>(
    string Name, string Capability, Func<ConnectedComputeNode, bool> IsEligible,
    JsonTypeInfo<TRequest> RequestJson, JsonTypeInfo<TResponse> ResponseJson,
    Func<TRequest, TimeSpan, TimeSpan> Timeout, Func<TResponse, string, TResponse> StampExecutedBy,
    string Target, string Fallback, ComputeLaneStream<TRequest, TResponse>? Stream = null)
    where TRequest : class where TResponse : class;

public sealed record ComputeLaneStream<TRequest, TResponse>(
    Func<string, Task<ComputeLaneFrame<TResponse>>> Decode, Func<TRequest, string, string, TResponse> Failure)
    where TRequest : class where TResponse : class;

public readonly record struct ComputeLaneFrame<TResponse>(TResponse? Result, string? Error) where TResponse : class;

public static class ComputeLanes
{
    public static readonly ComputeLane<ConnectedSandboxRequest, ConnectedSandboxResponse> Sandbox = new(
        "sandbox", RemoteSynapseCapabilities.Sandbox, static node => node.IsEligibleForSovereignCompute,
        DeviceWireJson.Default.ConnectedSandboxRequest, DeviceWireJson.Default.ConnectedSandboxResponse,
        static (_, availability) => availability,
        static (response, machine) => string.IsNullOrWhiteSpace(response.ExecutedByMachineId) ? response with { ExecutedByMachineId = machine } : response,
        $"sovereign Plane 1 compute ({ClientComputeConsentPolicy.CodeSandboxCapability})", "cloud or local sandbox");

    public static readonly ComputeLane<PcResourceRequest, PcResourceResponse> Folders = Resource(
        "folders", static node => node.IsEligibleForWindowsFolderGateway, "Mode B consented folders (IWindowsFolderGateway)");

    public static readonly ComputeLane<PcResourceRequest, PcResourceResponse> Console = Resource(
        "console", static node => node.IsEligibleForConsole, "Mode B [PersonOnly] console (IConsole)");

    private static ComputeLane<PcResourceRequest, PcResourceResponse> Resource(string name, Func<ConnectedComputeNode, bool> isEligible, string target)
        => new(
            name, RemoteSynapseCapabilities.PcResource, isEligible,
            DeviceWireJson.Default.PcResourceRequest, DeviceWireJson.Default.PcResourceResponse,
            static (request, _) => TimeSpan.FromSeconds(Math.Clamp(request.TimeoutSeconds, 5, 270) + 10),
            static (response, machine) => string.IsNullOrWhiteSpace(response.ExecutedByMachineId) ? response with { ExecutedByMachineId = machine } : response,
            target, "no PC resource access");
}
