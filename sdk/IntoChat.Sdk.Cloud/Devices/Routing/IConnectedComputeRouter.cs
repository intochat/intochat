using IntoChat.Sdk.Cloud.Devices;
using IntoChat.Sdk.Cloud.Devices.Enrollment;
namespace IntoChat.Sdk.Cloud.Devices.Routing;

public interface IClientCodeSandboxConsent
{
    event Action<bool>? Changed;
    bool AllowClientCodeSandbox { get; }
    bool HasExplicitOverride { get; }
    bool Resolve(bool optionsDefault);
    void Set(bool allow);
}

public interface IClientEngineeringConsent
{
    event Action<bool>? Changed;
    bool AllowConnectedEngineering { get; }
    void SetAllowConnectedEngineering(bool allow);
}

public interface IConnectedComputeTransport
{
    Task<bool> ProbeAsync(BrainId brainId, ConnectedComputeNode node, CancellationToken ct = default);

    Task<TResponse?> ExecuteAsync<TRequest, TResponse>(
        ComputeLane<TRequest, TResponse> lane,
        BrainId brainId,
        ConnectedComputeNode node,
        TRequest request,
        CancellationToken ct = default)
        where TRequest : class
        where TResponse : class;
}

public interface ILocalSandboxExecutor
{
    Task<ConnectedSandboxResponse> ExecuteAsync(ConnectedSandboxRequest request, CancellationToken ct = default);
}

public interface IStreamingLocalSandboxExecutor : ILocalSandboxExecutor
{
    IAsyncEnumerable<SandboxStreamChunk> ExecuteStreamingAsync(ConnectedSandboxRequest request, CancellationToken ct = default);
}

public interface IConnectedComputeRouter
{
    static readonly TimeSpan DefaultAvailabilityTimeout = TimeSpan.FromMilliseconds(400);
    static readonly TimeSpan DefaultHeartbeatTtl = TimeSpan.FromSeconds(45);

    Task RecordHeartbeatAsync(BrainId brainId, ComputeCapabilityAdvertisement advertisement, CancellationToken ct = default);
    Task MarkOfflineAsync(BrainId brainId, string machineId, CancellationToken ct = default);
    Task<ConnectedComputeNode[]> ListNodesAsync(BrainId brainId, CancellationToken ct = default);

    Task<ComputeRouteDecision> ResolveRouteAsync<TRequest, TResponse>(
        ComputeLane<TRequest, TResponse> lane,
        BrainId brainId,
        CancellationToken ct = default)
        where TRequest : class
        where TResponse : class;

    Task<TResponse?> TryExecuteAsync<TRequest, TResponse>(
        ComputeLane<TRequest, TResponse> lane,
        BrainId brainId,
        TRequest request,
        string? preferredMachineId = null,
        CancellationToken ct = default)
        where TRequest : class
        where TResponse : class;

    Task<ComputeRouteDecision> ResolveRouteAsync(BrainId brainId, CancellationToken ct = default)
        => ResolveRouteAsync(ComputeLanes.Sandbox, brainId, ct);

    Task<ConnectedSandboxResponse?> TryExecuteOnConnectedClientAsync(
        BrainId brainId,
        ConnectedSandboxRequest request,
        CancellationToken ct = default)
        => TryExecuteAsync(ComputeLanes.Sandbox, brainId, request, preferredMachineId: null, ct);
}
