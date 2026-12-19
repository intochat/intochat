using System.Collections.Concurrent;
using System.Text.Json;
using DigitalBrain;
using DigitalBrain.Identity.Local.Machine;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace IntoChat.OS.Modules.Devices.Link;

internal sealed partial class ConnectedComputeRouter(
    ICloudBrainRelayClient? relay = null,
    MachineId? thisMachine = null,
    IOptionsMonitor<DevicesOptions>? options = null,
    TimeProvider? clock = null,
    IConnectedComputeTransport? transport = null,
    ILogger<ConnectedComputeRouter>? logger = null) : IConnectedComputeRouter
{
    internal static readonly TimeSpan RelayCacheFor = TimeSpan.FromSeconds(5);
    internal const int MaxTrackedBrains = 1024;
    internal const int MaxNodesPerBrain = 128;

    private readonly TimeProvider _clock = clock ?? TimeProvider.System;
    private readonly ILogger _logger = (ILogger?)logger ?? NullLogger<ConnectedComputeRouter>.Instance;
    private readonly ConcurrentDictionary<string, ConcurrentDictionary<string, TrackedComputeNode>> _nodesByBrain = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, DateTimeOffset> _relayRefreshedAt = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, BrainComputeNodesResponse?> _relaySnapshots = new(StringComparer.Ordinal);
    private readonly ConcurrentQueue<string> _brainTrackOrder = new();

    internal TimeSpan HeartbeatTtl
    {
        get
        {
            var seconds = options?.CurrentValue.Compute.HeartbeatTtlSeconds ?? (int)IConnectedComputeRouter.DefaultHeartbeatTtl.TotalSeconds;
            return TimeSpan.FromSeconds(Math.Clamp(seconds, 1, 3600));
        }
    }

    internal TimeSpan AvailabilityTimeout
    {
        get
        {
            var ms = options?.CurrentValue.Compute.AvailabilityTimeoutMs ?? (int)IConnectedComputeRouter.DefaultAvailabilityTimeout.TotalMilliseconds;
            return TimeSpan.FromMilliseconds(Math.Clamp(ms, 50, 500));
        }
    }

    public Task RecordHeartbeatAsync(
        BrainId brainId,
        ComputeCapabilityAdvertisement advertisement,
        CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(brainId.Value);
        ArgumentNullException.ThrowIfNull(advertisement);
        ArgumentException.ThrowIfNullOrWhiteSpace(advertisement.MachineId);
        ct.ThrowIfCancellationRequested();

        var brainNodes = GetOrAddBoundedBrainNodes(brainId.Value);
        var tracked = BuildTrackedNode(brainId.Value, advertisement, _clock.GetUtcNow());
        if (brainNodes.Count >= MaxNodesPerBrain && !brainNodes.ContainsKey(tracked.MachineId))
        {
            EvictOldestNode(brainNodes);
        }

        brainNodes[tracked.MachineId] = tracked;
        return Task.CompletedTask;
    }

    public Task<ProofResult> RecordAuthenticatedHeartbeatAsync(
        BrainId brainId,
        ReadOnlySpan<byte> machinePublicKeySpki,
        string machineProof,
        string httpMethod,
        Uri requestUrl,
        string accessToken,
        INonceCache nonceCache,
        ComputeCapabilityAdvertisement advertisement,
        CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(brainId.Value);
        ArgumentNullException.ThrowIfNull(advertisement);

        var proofResult = MachineProof.Verify(machinePublicKeySpki, machineProof, httpMethod, requestUrl, accessToken, _clock.GetUtcNow(), nonceCache);
        if (!proofResult.IsValid) { return Task.FromResult(proofResult); }

        var expectedThumbprint = DeviceKeys.Thumbprint(machinePublicKeySpki);
        if (!string.IsNullOrWhiteSpace(advertisement.KeyThumbprint)
            && !string.Equals(advertisement.KeyThumbprint, expectedThumbprint, StringComparison.Ordinal))
        {
            return Task.FromResult(new ProofResult(ProofError.Binding));
        }

        return RecordAndReturnValidAsync(brainId, advertisement with { KeyThumbprint = expectedThumbprint }, proofResult, ct);
    }

    public Task MarkOfflineAsync(BrainId brainId, string machineId, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(brainId.Value);
        ArgumentException.ThrowIfNullOrWhiteSpace(machineId);
        ct.ThrowIfCancellationRequested();

        if (_nodesByBrain.TryGetValue(brainId.Value, out var brainNodes) && brainNodes.TryGetValue(machineId.Trim(), out var existing))
        {
            brainNodes[existing.MachineId] = existing with { ExplicitlyOffline = true };
        }

        _relayRefreshedAt.TryRemove(brainId.Value, out _);
        return Task.CompletedTask;
    }

    public async Task<ConnectedComputeNode[]> ListNodesAsync(BrainId brainId, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(brainId.Value);
        ct.ThrowIfCancellationRequested();
        await RefreshFromRelayIfLinkedAsync(brainId, ct).ConfigureAwait(false);

        if (!_nodesByBrain.TryGetValue(brainId.Value, out var brainNodes) || brainNodes.IsEmpty) { return []; }

        var now = _clock.GetUtcNow();
        var ttl = HeartbeatTtl;
        return [.. brainNodes.Values
            .Select(node => ToPublicNode(node, now, ttl))
            .OrderByDescending(static n => n.IsEligibleForSovereignCompute)
            .ThenByDescending(static n => n.LastHeartbeatAt)
            .ThenBy(static n => n.MachineId, StringComparer.Ordinal)];
    }

    public async Task<ComputeRouteDecision> ResolveRouteAsync<TRequest, TResponse>(
        ComputeLane<TRequest, TResponse> lane,
        BrainId brainId,
        CancellationToken ct = default)
        where TRequest : class
        where TResponse : class
    {
        ArgumentNullException.ThrowIfNull(lane);
        var nodes = await ListNodesAsync(brainId, ct).ConfigureAwait(false);
        var eligible = EligibleFor(lane, nodes).FirstOrDefault();
        if (eligible is not null)
        {
            return new ComputeRouteDecision(
                ComputeExecutionTarget.ConnectedClient,
                eligible,
                $"Routing {lane.Target} to connected {eligible.ConsentMode} client '{eligible.DeviceName}' ({eligible.MachineId}).");
        }

        var reason = nodes.Length == 0
            ? $"No connected compute nodes registered for brain; falling back to {lane.Fallback}."
            : $"No online connected client consents to {lane.Name}; falling back to {lane.Fallback}.";
        return new ComputeRouteDecision(ComputeExecutionTarget.CloudSandbox, null, reason);
    }

    public async Task<TResponse?> TryExecuteAsync<TRequest, TResponse>(
        ComputeLane<TRequest, TResponse> lane,
        BrainId brainId,
        TRequest request,
        string? preferredMachineId = null,
        CancellationToken ct = default)
        where TRequest : class
        where TResponse : class
    {
        ArgumentNullException.ThrowIfNull(lane);
        ArgumentException.ThrowIfNullOrWhiteSpace(brainId.Value);
        ArgumentNullException.ThrowIfNull(request);
        ct.ThrowIfCancellationRequested();
        if (transport is null) { return null; }

        var nodes = await ListNodesAsync(brainId, ct).ConfigureAwait(false);
        var preferred = preferredMachineId?.Trim();
        var candidates = EligibleFor(lane, nodes)
            .Where(n => string.IsNullOrEmpty(preferred) || string.Equals(n.MachineId, preferred, StringComparison.Ordinal))
            .ToArray();
        if (candidates.Length == 0) { return null; }

        var snapshot = await RelaySnapshotAsync(brainId, ct).ConfigureAwait(false);
        return await DispatchToFirstEligibleAsync(lane, brainId, request, candidates, snapshot, ct).ConfigureAwait(false);
    }

    private async Task<TResponse?> DispatchToFirstEligibleAsync<TRequest, TResponse>(
        ComputeLane<TRequest, TResponse> lane,
        BrainId brainId,
        TRequest request,
        ConnectedComputeNode[] candidates,
        RelaySnapshot snapshot,
        CancellationToken ct)
        where TRequest : class
        where TResponse : class
    {
        var availabilityBudget = AvailabilityTimeout;
        foreach (var candidate in candidates)
        {
            if (!await ProbeWithinBudgetAsync(lane, brainId, candidate, snapshot, availabilityBudget, ct).ConfigureAwait(false))
            {
                await MarkOfflineAsync(brainId, candidate.MachineId, ct).ConfigureAwait(false);
                continue;
            }

            try
            {
                var response = await transport!.ExecuteAsync(lane, brainId, candidate, request, ct).ConfigureAwait(false);
                if (response is not null) { return lane.StampExecutedBy(response, candidate.MachineId); }
                await MarkOfflineAsync(brainId, candidate.MachineId, ct).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
            catch (Exception error) when (IsDisconnectOrUnavailable(error, ct))
            {
                LogDispatchFailed(_logger, error, candidate.MachineId, lane.Name, brainId.Value);
                await MarkOfflineAsync(brainId, candidate.MachineId, ct).ConfigureAwait(false);
            }
        }

        return null;
    }

    private async Task<ProofResult> RecordAndReturnValidAsync(
        BrainId brainId,
        ComputeCapabilityAdvertisement advertisement,
        ProofResult result,
        CancellationToken ct)
    {
        await RecordHeartbeatAsync(brainId, advertisement, ct).ConfigureAwait(false);
        return result;
    }
}
