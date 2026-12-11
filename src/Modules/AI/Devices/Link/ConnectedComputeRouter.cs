using System.Collections.Concurrent;
using System.Text.Json;
using DigitalBrain;
using DigitalBrain.Identity.Local.Machine;
using DigitalBrain.Log;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace IntoChat.OS.Modules.Devices.Link;

/// <summary>
/// Dispatches any <see cref="ComputeLane{TRequest,TResponse}"/> to an owner's connected client as one
/// <see cref="RemoteSynapseCall"/> through <see cref="IRemoteSynapseTunnel"/>. Lane eligibility is checked by
/// <see cref="ConnectedComputeRouter"/> against its cached relay node list, so the probe only confirms the relay is configured.
/// </summary>
internal sealed class RelayConnectedComputeTransport(
    ICloudBrainRelayClient relay,
    IRemoteSynapseTunnel tunnel,
    IOptionsMonitor<DevicesOptions>? options = null,
    TimeProvider? clock = null) : IConnectedComputeTransport
{
    private readonly TimeProvider _clock = clock ?? TimeProvider.System;

    public async Task<bool> ProbeAsync(
        BrainId brainId,
        ConnectedComputeNode node,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(node);
        return await relay.IsConfiguredAsync(ct).ConfigureAwait(false);
    }

    // A unary lane's budget covers reaching the PC (the relay answers its headers once the PC has claimed the call); a
    // streaming lane's budget covers the whole exchange. Null when the PC is unavailable, the relay refused the call or
    // the budget ran out.
    public async Task<TResponse?> ExecuteAsync<TRequest, TResponse>(
        ComputeLane<TRequest, TResponse> lane,
        BrainId brainId,
        ConnectedComputeNode node,
        TRequest request,
        CancellationToken ct = default)
        where TRequest : class
        where TResponse : class
    {
        ArgumentNullException.ThrowIfNull(lane);
        ArgumentNullException.ThrowIfNull(node);
        ArgumentNullException.ThrowIfNull(request);
        if (!await relay.IsConfiguredAsync(ct).ConfigureAwait(false))
        {
            return null;
        }

        var availability = TimeSpan.FromMilliseconds(Math.Clamp(
            options?.CurrentValue.Compute.AvailabilityTimeoutMs ?? (int)IConnectedComputeRouter.DefaultAvailabilityTimeout.TotalMilliseconds,
            50,
            500));
        var call = new RemoteSynapseCall(
            CallId: Guid.NewGuid().ToString("N"),
            Capability: lane.Capability,
            PayloadJson: JsonSerializer.Serialize(request, lane.RequestJson),
            Streaming: lane.Stream is not null,
            TargetMachineId: node.MachineId);

        var budget = lane.Timeout(request, availability);
        try
        {
            if (lane.Stream is not { } stream)
            {
                var result = await tunnel.Call(brainId, call, reachWithin: budget, ct).ConfigureAwait(false);
                return result is { Ok: true, PayloadJson: { } payload } && !string.IsNullOrWhiteSpace(payload)
                    ? JsonSerializer.Deserialize(payload, lane.ResponseJson)
                    : null;
            }

            using var budgetCts = new CancellationTokenSource(budget, _clock);
            using var linkedCts = CancellationTokenSource.CreateLinkedTokenSource(ct, budgetCts.Token);
            TResponse? terminal = null;
            string? lastError = null;
            var answered = false;
            await foreach (var chunk in tunnel.Stream(brainId, call, linkedCts.Token).ConfigureAwait(false))
            {
                // The relay refused or timed out the call before the PC answered anything: unavailable, like a unary refusal.
                if (chunk.Done && !answered && chunk.PayloadJson is null && !string.IsNullOrWhiteSpace(chunk.Error))
                {
                    return null;
                }

                if (!string.IsNullOrWhiteSpace(chunk.PayloadJson))
                {
                    answered = true;
                    var frame = await stream.Decode(chunk.PayloadJson).ConfigureAwait(false);
                    terminal = frame.Result ?? terminal;
                    lastError = string.IsNullOrWhiteSpace(frame.Error) ? lastError : frame.Error;
                }

                lastError = string.IsNullOrWhiteSpace(chunk.Error) ? lastError : chunk.Error;
                if (chunk.Done)
                {
                    break;
                }
            }

            return terminal ?? stream.Failure(
                request,
                node.MachineId,
                lastError ?? $"Connected PC {lane.Name} stream ended without a terminal result.");
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            return null;
        }
        catch (DeviceUnavailableException)
        {
            return null;
        }
    }
}

/// <summary>
/// Tracks per-brain connected compute capability advertisements and heartbeats, and routes
/// Plane 1 code-orchestration sandbox execution to an owner's consented connected client advertising
/// <see cref="IntoChat.OS.Modules.Apps.IWorkspaceSandbox.CapabilityId"/> with fast (&lt;500 ms) unavailability/disconnect detection and transparent fallback.
/// </summary>
internal sealed partial class ConnectedComputeRouter(
    ICloudBrainRelayClient? relay = null,
    MachineId? thisMachine = null,
    IOptionsMonitor<DevicesOptions>? options = null,
    TimeProvider? clock = null,
    IConnectedComputeTransport? transport = null,
    ILogger<ConnectedComputeRouter>? logger = null) : IConnectedComputeRouter
{
    internal static readonly TimeSpan RelayCacheFor = TimeSpan.FromSeconds(5);

    private readonly TimeProvider _clock = clock ?? TimeProvider.System;
    private readonly ILogger _logger = (ILogger?)logger ?? NullLogger<ConnectedComputeRouter>.Instance;
    private readonly ConcurrentDictionary<string, ConcurrentDictionary<string, TrackedComputeNode>> _nodesByBrain = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, DateTimeOffset> _relayRefreshedAt = new(StringComparer.Ordinal);

    // The relay's last node list per brain (null when it could not answer); probes check lane eligibility against it.
    private readonly ConcurrentDictionary<string, BrainComputeNodesResponse?> _relaySnapshots = new(StringComparer.Ordinal);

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

        var now = _clock.GetUtcNow();
        var brainNodes = _nodesByBrain.GetOrAdd(
            brainId.Value,
            static _ => new ConcurrentDictionary<string, TrackedComputeNode>(StringComparer.Ordinal));

        var deviceName = string.IsNullOrWhiteSpace(advertisement.DeviceName)
            ? advertisement.MachineId
            : advertisement.DeviceName.Trim();
        var runtime = string.IsNullOrWhiteSpace(advertisement.SandboxRuntime)
            ? "unit-host"
            : advertisement.SandboxRuntime.Trim();
        var capabilities = advertisement.AdvertisedCapabilities?
            .Where(static c => !string.IsNullOrWhiteSpace(c))
            .Select(static c => c.Trim())
            .Distinct(StringComparer.Ordinal)
            .ToArray();

        var folderLabels = advertisement.ConsentedFolderLabels?
            .Where(static l => !string.IsNullOrWhiteSpace(l))
            .Select(static l => l.Trim())
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();

        var tracked = new TrackedComputeNode(
            BrainId: brainId.Value,
            MachineId: advertisement.MachineId.Trim(),
            DeviceName: deviceName,
            ConsentMode: advertisement.ConsentMode,
            SandboxReady: advertisement.SandboxReady,
            SandboxRuntime: runtime,
            LastHeartbeatAt: now,
            KeyThumbprint: advertisement.KeyThumbprint,
            AllowClientCodeSandbox: advertisement.AllowClientCodeSandbox,
            AdvertisedCapabilities: capabilities,
            AllowWindowsFolderGateway: advertisement.AllowWindowsFolderGateway,
            AllowConsole: advertisement.AllowConsole,
            ConsentedFolderLabels: folderLabels,
            ConsoleRequiresPersonApproval: advertisement.ConsoleRequiresPersonApproval,
            AllowConnectedEngineering: advertisement.AllowConnectedEngineering,
            ExplicitlyOffline: false);

        brainNodes[tracked.MachineId] = tracked;
        return Task.CompletedTask;
    }

    /// <summary>
    /// Verifies a P-256 <see cref="MachineProof"/> signature and key thumbprint binding before accepting a
    /// compute capability advertisement and heartbeat over the paired device channel.
    /// </summary>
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

        var proofResult = MachineProof.Verify(
            machinePublicKeySpki,
            machineProof,
            httpMethod,
            requestUrl,
            accessToken,
            _clock.GetUtcNow(),
            nonceCache);

        if (!proofResult.IsValid)
        {
            return Task.FromResult(proofResult);
        }

        var expectedThumbprint = DeviceKeys.Thumbprint(machinePublicKeySpki);
        if (!string.IsNullOrWhiteSpace(advertisement.KeyThumbprint)
            && !string.Equals(advertisement.KeyThumbprint, expectedThumbprint, StringComparison.Ordinal))
        {
            return Task.FromResult(new ProofResult(ProofError.Binding));
        }

        var boundAdvertisement = advertisement with { KeyThumbprint = expectedThumbprint };
        return RecordAndReturnValidAsync(brainId, boundAdvertisement, proofResult, ct);
    }

    public Task MarkOfflineAsync(
        BrainId brainId,
        string machineId,
        CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(brainId.Value);
        ArgumentException.ThrowIfNullOrWhiteSpace(machineId);
        ct.ThrowIfCancellationRequested();

        if (_nodesByBrain.TryGetValue(brainId.Value, out var brainNodes)
            && brainNodes.TryGetValue(machineId.Trim(), out var existing))
        {
            brainNodes[existing.MachineId] = existing with { ExplicitlyOffline = true };
        }

        _relayRefreshedAt.TryRemove(brainId.Value, out _);
        return Task.CompletedTask;
    }

    public async Task<ConnectedComputeNode[]> ListNodesAsync(
        BrainId brainId,
        CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(brainId.Value);
        ct.ThrowIfCancellationRequested();

        await RefreshFromRelayIfLinkedAsync(brainId, ct).ConfigureAwait(false);

        if (!_nodesByBrain.TryGetValue(brainId.Value, out var brainNodes) || brainNodes.IsEmpty)
        {
            return [];
        }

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

        if (transport is null)
        {
            return null;
        }

        var nodes = await ListNodesAsync(brainId, ct).ConfigureAwait(false);
        var preferred = preferredMachineId?.Trim();
        var candidates = EligibleFor(lane, nodes)
            .Where(n => string.IsNullOrEmpty(preferred) || string.Equals(n.MachineId, preferred, StringComparison.Ordinal))
            .ToArray();
        if (candidates.Length == 0)
        {
            return null;
        }

        var snapshot = await RelaySnapshotAsync(brainId, ct).ConfigureAwait(false);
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
                var response = await transport.ExecuteAsync(lane, brainId, candidate, request, ct).ConfigureAwait(false);
                if (response is null)
                {
                    await MarkOfflineAsync(brainId, candidate.MachineId, ct).ConfigureAwait(false);
                    continue;
                }

                return lane.StampExecutedBy(response, candidate.MachineId);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                throw;
            }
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

    // A linked relay is the authority on what each node consents to now: a candidate its last node list does not show
    // as eligible for this lane is refused before dispatch, whatever the local registry last heard.
    private async Task<bool> ProbeWithinBudgetAsync<TRequest, TResponse>(
        ComputeLane<TRequest, TResponse> lane,
        BrainId brainId,
        ConnectedComputeNode candidate,
        RelaySnapshot snapshot,
        TimeSpan availabilityBudget,
        CancellationToken ct)
        where TRequest : class
        where TResponse : class
    {
        if (snapshot.Linked && !snapshot.ListsEligible(candidate, lane))
        {
            return false;
        }

        using var probeTimeout = new CancellationTokenSource(availabilityBudget, _clock);
        using var probeCts = CancellationTokenSource.CreateLinkedTokenSource(ct, probeTimeout.Token);

        try
        {
            return await transport!.ProbeAsync(brainId, candidate, probeCts.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception error) when (IsDisconnectOrUnavailable(error, ct))
        {
            LogProbeUnavailable(_logger, error, candidate.MachineId, (long)Math.Round(availabilityBudget.TotalMilliseconds), brainId.Value);
            return false;
        }
    }

    private async Task<RelaySnapshot> RelaySnapshotAsync(BrainId brainId, CancellationToken ct)
    {
        if (relay is null || !await relay.IsConfiguredAsync(ct).ConfigureAwait(false))
        {
            return new RelaySnapshot(Linked: false, Answer: null);
        }

        _relaySnapshots.TryGetValue(brainId.Value, out var answer);
        return new RelaySnapshot(Linked: true, answer);
    }

    private async Task RefreshFromRelayIfLinkedAsync(BrainId brainId, CancellationToken ct)
    {
        if (relay is null || !await relay.IsConfiguredAsync(ct).ConfigureAwait(false))
        {
            return;
        }

        var now = _clock.GetUtcNow();
        if (_relayRefreshedAt.TryGetValue(brainId.Value, out var lastRefresh) && now - lastRefresh < RelayCacheFor)
        {
            return;
        }

        using var refreshTimeout = new CancellationTokenSource(AvailabilityTimeout, _clock);
        using var bounded = CancellationTokenSource.CreateLinkedTokenSource(ct, refreshTimeout.Token);

        try
        {
            var answer = await relay.BrainComputeNodesAsync(brainId.Value, bounded.Token).ConfigureAwait(false);
            _relayRefreshedAt[brainId.Value] = now;
            if (answer is null || !string.Equals(answer.Brain, brainId.Value, StringComparison.Ordinal))
            {
                _relaySnapshots[brainId.Value] = null;
                return;
            }

            _relaySnapshots[brainId.Value] = answer;

            foreach (var advertised in answer.Nodes)
            {
                if (string.IsNullOrWhiteSpace(advertised.MachineId))
                {
                    continue;
                }

                if (thisMachine is not null && string.Equals(advertised.MachineId, thisMachine.Value, StringComparison.Ordinal))
                {
                    continue;
                }

                await RecordHeartbeatAsync(brainId, advertised, ct).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception error) when (IsDisconnectOrUnavailable(error, ct) || error is InvalidDataException or JsonException)
        {
            _relayRefreshedAt[brainId.Value] = now;
            _relaySnapshots[brainId.Value] = null;
            LogRelayRefreshFailed(_logger, error, brainId.Value);
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Swallowed failure: connected client '{MachineId}' failed during {LaneName} dispatch for brain '{BrainId}'; falling back")]
    private static partial void LogDispatchFailed(ILogger logger, Exception error, string machineId, string laneName, string brainId);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Swallowed failure: connected client '{MachineId}' unavailable or timed out ({BudgetMs} ms budget) for brain '{BrainId}'")]
    private static partial void LogProbeUnavailable(ILogger logger, Exception error, string machineId, long budgetMs, string brainId);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Swallowed failure: refreshing connected compute nodes from relay for brain '{BrainId}'")]
    private static partial void LogRelayRefreshFailed(ILogger logger, Exception error, string brainId);

    // Freshest heartbeat first, so failover tries the node most likely to still be reachable.
    private static IEnumerable<ConnectedComputeNode> EligibleFor<TRequest, TResponse>(
        ComputeLane<TRequest, TResponse> lane,
        ConnectedComputeNode[] nodes)
        where TRequest : class
        where TResponse : class
        => nodes
            .Where(lane.IsEligible)
            .OrderByDescending(static n => n.LastHeartbeatAt)
            .ThenBy(static n => n.MachineId, StringComparer.Ordinal);

    private static bool IsDisconnectOrUnavailable(Exception error, CancellationToken callerCt)
        => error is HttpRequestException
            or IOException
            or TimeoutException
            or DeviceUnavailableException
            or DeviceLinkRevokedException
            || (error is OperationCanceledException && !callerCt.IsCancellationRequested);

    private static ConnectedComputeNode ToPublicNode(TrackedComputeNode tracked, DateTimeOffset now, TimeSpan ttl)
    {
        var isOnline = !tracked.ExplicitlyOffline && (now - tracked.LastHeartbeatAt) <= ttl;
        return new ConnectedComputeNode(
            BrainId: tracked.BrainId,
            MachineId: tracked.MachineId,
            DeviceName: tracked.DeviceName,
            ConsentMode: tracked.ConsentMode,
            SandboxReady: tracked.SandboxReady,
            SandboxRuntime: tracked.SandboxRuntime,
            Status: isOnline ? ComputeNodeStatus.Online : ComputeNodeStatus.Offline,
            LastHeartbeatAt: tracked.LastHeartbeatAt,
            KeyThumbprint: tracked.KeyThumbprint,
            AllowClientCodeSandbox: tracked.AllowClientCodeSandbox,
            AdvertisedCapabilities: tracked.AdvertisedCapabilities,
            AllowWindowsFolderGateway: tracked.AllowWindowsFolderGateway,
            AllowConsole: tracked.AllowConsole,
            ConsentedFolderLabels: tracked.ConsentedFolderLabels,
            ConsoleRequiresPersonApproval: tracked.ConsoleRequiresPersonApproval,
            AllowConnectedEngineering: tracked.AllowConnectedEngineering);
    }

    // The relay's node list as this dispatch saw it. Linked without an answer means the relay could not list nodes,
    // so no candidate can be confirmed.
    private readonly record struct RelaySnapshot(bool Linked, BrainComputeNodesResponse? Answer)
    {
        public bool ListsEligible<TRequest, TResponse>(ConnectedComputeNode candidate, ComputeLane<TRequest, TResponse> lane)
            where TRequest : class
            where TResponse : class
            => Answer is { } answer
                && answer.Nodes.Any(advertised =>
                    string.Equals(advertised.MachineId, candidate.MachineId, StringComparison.Ordinal)
                    && lane.IsEligible(AsOnlineNode(answer.Brain, advertised)));

        private static ConnectedComputeNode AsOnlineNode(string brain, ComputeCapabilityAdvertisement advertised)
            => new(
                BrainId: brain,
                MachineId: advertised.MachineId,
                DeviceName: advertised.DeviceName,
                ConsentMode: advertised.ConsentMode,
                SandboxReady: advertised.SandboxReady,
                SandboxRuntime: advertised.SandboxRuntime,
                Status: ComputeNodeStatus.Online,
                LastHeartbeatAt: advertised.HeartbeatAt,
                KeyThumbprint: advertised.KeyThumbprint,
                AllowClientCodeSandbox: advertised.AllowClientCodeSandbox,
                AdvertisedCapabilities: advertised.AdvertisedCapabilities,
                AllowWindowsFolderGateway: advertised.AllowWindowsFolderGateway,
                AllowConsole: advertised.AllowConsole,
                ConsentedFolderLabels: advertised.ConsentedFolderLabels,
                ConsoleRequiresPersonApproval: advertised.ConsoleRequiresPersonApproval,
                AllowConnectedEngineering: advertised.AllowConnectedEngineering);
    }

    private sealed record TrackedComputeNode(
        string BrainId,
        string MachineId,
        string DeviceName,
        ComputeConsentMode ConsentMode,
        bool SandboxReady,
        string SandboxRuntime,
        DateTimeOffset LastHeartbeatAt,
        string? KeyThumbprint,
        bool AllowClientCodeSandbox,
        string[]? AdvertisedCapabilities,
        bool AllowWindowsFolderGateway,
        bool AllowConsole,
        string[]? ConsentedFolderLabels,
        bool ConsoleRequiresPersonApproval,
        bool AllowConnectedEngineering,
        bool ExplicitlyOffline);
}
