using System.Text.Json;
using System.Text.Json.Serialization;
using DigitalBrain;
using IntoChat.OS.Modules.Devices;
using IntoChat.OS.Modules.Devices.Link;

namespace IntoChat.OS.Modules.Apps.Flows;

[JsonSerializable(typeof(ConnectedEngineeringRequest))]
[JsonSerializable(typeof(ConnectedEngineeringChangeSet))]
[JsonSerializable(typeof(ConnectedEngineeringResponse))]
[JsonSerializable(typeof(EngineeringStreamChunk))]
public sealed partial class EngineeringJson : JsonSerializerContext;

[JsonSourceGenerationOptions(JsonSerializerDefaults.Web)]
[JsonSerializable(typeof(ConnectedEngineeringRequest))]
[JsonSerializable(typeof(ConnectedEngineeringChangeSet))]
[JsonSerializable(typeof(ConnectedEngineeringResponse))]
[JsonSerializable(typeof(EngineeringStreamChunk))]
public sealed partial class EngineeringWireJson : JsonSerializerContext;

public static class EngineeringComputeLanes
{
    public static readonly ComputeLane<ConnectedEngineeringRequest, ConnectedEngineeringResponse> Engineering = new(
        Name: "engineering",
        Capability: RemoteSynapseCapabilities.Engineering,
        IsEligible: static node => node.IsEligibleForConnectedEngineering,
        RequestJson: EngineeringWireJson.Default.ConnectedEngineeringRequest,
        ResponseJson: EngineeringWireJson.Default.ConnectedEngineeringResponse,
        Timeout: static (request, _) => TimeSpan.FromSeconds(Math.Clamp(request.TimeoutSeconds, 15, 900)),
        StampExecutedBy: static (response, machine) => string.IsNullOrWhiteSpace(response.ExecutedByMachineId)
            ? response with { ExecutedByMachineId = machine }
            : response,
        Target: "Plane 2 self-improving engineering (IEngineerRuns) [$0 Azure compute]",
        Fallback: "local AgentDevSlots or Cloud ACA Job",
        Stream: EngineeringStream(onProgress: null));

    public static ComputeLane<ConnectedEngineeringRequest, ConnectedEngineeringResponse> EngineeringReportingTo(
        Func<EngineeringStreamChunk, Task>? onProgress)
        => onProgress is null ? Engineering : Engineering with { Stream = EngineeringStream(onProgress) };

    private static ComputeLaneStream<ConnectedEngineeringRequest, ConnectedEngineeringResponse> EngineeringStream(
        Func<EngineeringStreamChunk, Task>? onProgress)
        => new(
            Decode: async payloadJson =>
            {
                var chunk = JsonSerializer.Deserialize(payloadJson, EngineeringWireJson.Default.EngineeringStreamChunk);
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
}

public static class ConnectedEngineeringRouting
{
    public static Task<ComputeRouteDecision> ResolveEngineeringRouteAsync(this IConnectedComputeRouter router, BrainId brainId, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(router);
        return router.ResolveRouteAsync(EngineeringComputeLanes.Engineering, brainId, ct);
    }

    public static Task<ConnectedEngineeringResponse?> TryExecuteEngineeringOnConnectedClientAsync(
        this IConnectedComputeRouter router,
        BrainId brainId,
        ConnectedEngineeringRequest request,
        Func<EngineeringStreamChunk, Task>? onProgress = null,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(router);
        return router.TryExecuteAsync(EngineeringComputeLanes.EngineeringReportingTo(onProgress), brainId, request, preferredMachineId: null, ct);
    }
}
