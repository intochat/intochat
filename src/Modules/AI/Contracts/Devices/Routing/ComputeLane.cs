using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;
using IntoChat.OS.Modules.Apps;
using IntoChat.OS.Modules.Devices.Link;

namespace IntoChat.OS.Modules.Devices;

/// <summary>
/// One kind of work the kernel can run on an owner's Paired PC over the Circle relay: the Plane 1 code sandbox,
/// a Mode B resource (consented folders or the [PersonOnly] console) or Plane 2 engineering. The router, the
/// relay transport and the relay client each run every lane through one code path driven by this descriptor.
/// </summary>
/// <param name="Name">Short lane name used in logs and stream errors.</param>
/// <param name="Route">The relay's <see cref="DeviceRoutes"/> dispatch route.</param>
/// <param name="IsEligible">Whether a node consents to and advertises this lane; checked against both the local registry and the relay's node list.</param>
/// <param name="Dispatch">Serializes the brain, the target machine and the request into the relay dispatch body.</param>
/// <param name="ResponseJson">Wire type of the PC's answer.</param>
/// <param name="Timeout">How long a dispatch may run, given the request and the configured availability budget.</param>
/// <param name="StampExecutedBy">Records the machine that ran the request when the PC's answer leaves it blank.</param>
/// <param name="Target">What the route decision says it routes, for <see cref="ComputeRouteDecision.Reason"/>.</param>
/// <param name="Fallback">Where callers fall back when no node is eligible, for <see cref="ComputeRouteDecision.Reason"/>.</param>
/// <param name="Stream">Set for long-running lanes whose PC answers with NDJSON progress frames; the timeout then bounds the whole exchange.</param>
public sealed record ComputeLane<TRequest, TResponse>(
    string Name,
    string Route,
    Func<ConnectedComputeNode, bool> IsEligible,
    Func<string, string, TRequest, byte[]> Dispatch,
    JsonTypeInfo<TResponse> ResponseJson,
    Func<TRequest, TimeSpan, TimeSpan> Timeout,
    Func<TResponse, string, TResponse> StampExecutedBy,
    string Target,
    string Fallback,
    ComputeLaneStream<TRequest, TResponse>? Stream = null)
    where TRequest : class
    where TResponse : class;

/// <summary>NDJSON progress decoding for a streaming <see cref="ComputeLane{TRequest,TResponse}"/>.</summary>
/// <param name="Decode">Decodes one NDJSON line into the terminal result it carries and the error it reports.</param>
/// <param name="Failure">Builds the fail-closed answer for a stream that broke a cap or ended without a terminal result.</param>
public sealed record ComputeLaneStream<TRequest, TResponse>(
    Func<string, Task<ComputeLaneFrame<TResponse>>> Decode,
    Func<TRequest, string, string, TResponse> Failure)
    where TRequest : class
    where TResponse : class;

/// <summary>One decoded NDJSON frame: the terminal result if the frame carries one, and the error it reports.</summary>
public readonly record struct ComputeLaneFrame<TResponse>(TResponse? Result, string? Error)
    where TResponse : class;

/// <summary>The connected-compute lanes the kernel dispatches to a Paired PC.</summary>
public static class ComputeLanes
{
    public static readonly ComputeLane<ConnectedSandboxRequest, ConnectedSandboxResponse> Sandbox = new(
        Name: "sandbox",
        Route: DeviceRoutes.SandboxDispatch,
        IsEligible: static node => node.IsEligibleForSovereignCompute,
        Dispatch: static (brain, machine, request) => Serialize(
            new BrainSandboxDispatchRequest(brain, machine, request),
            DeviceWireJson.Default.BrainSandboxDispatchRequest),
        ResponseJson: DeviceWireJson.Default.ConnectedSandboxResponse,
        Timeout: static (_, availability) => availability,
        StampExecutedBy: static (response, machine) => string.IsNullOrWhiteSpace(response.ExecutedByMachineId)
            ? response with { ExecutedByMachineId = machine }
            : response,
        Target: $"sovereign Plane 1 compute ({IWorkspaceSandbox.CapabilityId})",
        Fallback: "cloud or local sandbox");

    public static readonly ComputeLane<PcResourceRequest, PcResourceResponse> Folders = Resource(
        "folders",
        static node => node.IsEligibleForWindowsFolderGateway,
        "Mode B consented folders (IWindowsFolderGateway)");

    public static readonly ComputeLane<PcResourceRequest, PcResourceResponse> Console = Resource(
        "console",
        static node => node.IsEligibleForConsole,
        "Mode B [PersonOnly] console (IConsole)");

    public static readonly ComputeLane<ConnectedEngineeringRequest, ConnectedEngineeringResponse> Engineering = new(
        Name: "engineering",
        Route: DeviceRoutes.EngineeringDispatch,
        IsEligible: static node => node.IsEligibleForConnectedEngineering,
        Dispatch: static (brain, machine, request) => Serialize(
            new BrainEngineeringDispatchRequest(brain, machine, request),
            DeviceWireJson.Default.BrainEngineeringDispatchRequest),
        ResponseJson: DeviceWireJson.Default.ConnectedEngineeringResponse,
        Timeout: static (request, _) => TimeSpan.FromSeconds(Math.Clamp(request.TimeoutSeconds, 15, 900)),
        StampExecutedBy: static (response, machine) => string.IsNullOrWhiteSpace(response.ExecutedByMachineId)
            ? response with { ExecutedByMachineId = machine }
            : response,
        Target: "Plane 2 self-improving engineering (IEngineerRuns) [$0 Azure compute]",
        Fallback: "local AgentDevSlots or Cloud ACA Job",
        Stream: EngineeringStream(onProgress: null));

    /// <summary>The engineering lane, reporting each NDJSON progress frame to <paramref name="onProgress"/>.</summary>
    public static ComputeLane<ConnectedEngineeringRequest, ConnectedEngineeringResponse> EngineeringReportingTo(
        Func<EngineeringStreamChunk, Task>? onProgress)
        => onProgress is null ? Engineering : Engineering with { Stream = EngineeringStream(onProgress) };

    private static ComputeLane<PcResourceRequest, PcResourceResponse> Resource(
        string name,
        Func<ConnectedComputeNode, bool> isEligible,
        string target)
        => new(
            Name: name,
            Route: DeviceRoutes.ResourceDispatch,
            IsEligible: isEligible,
            Dispatch: static (brain, machine, request) => Serialize(
                new BrainResourceDispatchRequest(brain, machine, request),
                DeviceWireJson.Default.BrainResourceDispatchRequest),
            ResponseJson: DeviceWireJson.Default.PcResourceResponse,
            Timeout: static (request, _) => TimeSpan.FromSeconds(Math.Clamp(request.TimeoutSeconds, 5, 270) + 10),
            StampExecutedBy: static (response, machine) => string.IsNullOrWhiteSpace(response.ExecutedByMachineId)
                ? response with { ExecutedByMachineId = machine }
                : response,
            Target: target,
            Fallback: "no PC resource access");

    private static ComputeLaneStream<ConnectedEngineeringRequest, ConnectedEngineeringResponse> EngineeringStream(
        Func<EngineeringStreamChunk, Task>? onProgress)
        => new(
            Decode: async line =>
            {
                var chunk = JsonSerializer.Deserialize(line, DeviceWireJson.Default.EngineeringStreamChunk);
                if (chunk is null)
                {
                    return default;
                }

                if (onProgress is not null)
                {
                    await onProgress(chunk).ConfigureAwait(false);
                }

                return new ComputeLaneFrame<ConnectedEngineeringResponse>(chunk.Result, chunk.Error);
            },
            Failure: static (request, machine, error) => new ConnectedEngineeringResponse(
                Ok: false,
                RunId: request.RunId,
                Error: error,
                ExecutedByMachineId: machine));

    private static byte[] Serialize<T>(T value, JsonTypeInfo<T> typeInfo)
        => Encoding.UTF8.GetBytes(JsonSerializer.Serialize(value, typeInfo));
}
