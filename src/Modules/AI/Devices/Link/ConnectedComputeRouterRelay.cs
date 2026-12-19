using System.Collections.Concurrent;
using System.Text.Json;
using DigitalBrain;
using Microsoft.Extensions.Logging;

namespace IntoChat.OS.Modules.Devices.Link;

internal sealed partial class ConnectedComputeRouter
{
    private ConcurrentDictionary<string, TrackedComputeNode> GetOrAddBoundedBrainNodes(string brainKey)
    {
        if (_nodesByBrain.TryGetValue(brainKey, out var existing)) { return existing; }

        var created = new ConcurrentDictionary<string, TrackedComputeNode>(StringComparer.Ordinal);
        if (_nodesByBrain.TryAdd(brainKey, created))
        {
            _brainTrackOrder.Enqueue(brainKey);
            while (_nodesByBrain.Count > MaxTrackedBrains && _brainTrackOrder.TryDequeue(out var oldest))
            {
                _nodesByBrain.TryRemove(oldest, out _);
                _relayRefreshedAt.TryRemove(oldest, out _);
                _relaySnapshots.TryRemove(oldest, out _);
            }

            return created;
        }

        return _nodesByBrain[brainKey];
    }

    private static void EvictOldestNode(ConcurrentDictionary<string, TrackedComputeNode> brainNodes)
    {
        var oldestKey = brainNodes.Values.OrderBy(static n => n.LastHeartbeatAt).Select(static n => n.MachineId).FirstOrDefault();
        if (oldestKey is not null) { brainNodes.TryRemove(oldestKey, out _); }
    }

    private static TrackedComputeNode BuildTrackedNode(string brainId, ComputeCapabilityAdvertisement advertisement, DateTimeOffset now)
    {
        var deviceName = string.IsNullOrWhiteSpace(advertisement.DeviceName) ? advertisement.MachineId : advertisement.DeviceName.Trim();
        var runtime = string.IsNullOrWhiteSpace(advertisement.SandboxRuntime) ? "unit-host" : advertisement.SandboxRuntime.Trim();
        var capabilities = advertisement.AdvertisedCapabilities?.Where(static c => !string.IsNullOrWhiteSpace(c)).Select(static c => c.Trim()).Distinct(StringComparer.Ordinal).ToArray();
        var folderLabels = advertisement.ConsentedFolderLabels?.Where(static l => !string.IsNullOrWhiteSpace(l)).Select(static l => l.Trim()).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        return new TrackedComputeNode(
            brainId, advertisement.MachineId.Trim(), deviceName, advertisement.ConsentMode, advertisement.SandboxReady, runtime, now,
            advertisement.KeyThumbprint, advertisement.AllowClientCodeSandbox, capabilities, advertisement.AllowWindowsFolderGateway,
            advertisement.AllowConsole, folderLabels, advertisement.ConsoleRequiresPersonApproval, advertisement.AllowConnectedEngineering, ExplicitlyOffline: false);
    }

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
        if (snapshot.Linked && !snapshot.ListsEligible(candidate, lane)) { return false; }

        using var probeTimeout = new CancellationTokenSource(availabilityBudget, _clock);
        using var probeCts = CancellationTokenSource.CreateLinkedTokenSource(ct, probeTimeout.Token);
        try
        {
            return await transport!.ProbeAsync(brainId, candidate, probeCts.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch (Exception error) when (IsDisconnectOrUnavailable(error, ct))
        {
            LogProbeUnavailable(_logger, error, candidate.MachineId, (long)Math.Round(availabilityBudget.TotalMilliseconds), brainId.Value);
            return false;
        }
    }

    private async Task<RelaySnapshot> RelaySnapshotAsync(BrainId brainId, CancellationToken ct)
    {
        if (relay is null || !await relay.IsConfiguredAsync(ct).ConfigureAwait(false)) { return new RelaySnapshot(Linked: false, Answer: null); }
        _relaySnapshots.TryGetValue(brainId.Value, out var answer);
        return new RelaySnapshot(Linked: true, answer);
    }

    private async Task RefreshFromRelayIfLinkedAsync(BrainId brainId, CancellationToken ct)
    {
        if (relay is null || !await relay.IsConfiguredAsync(ct).ConfigureAwait(false)) { return; }

        var now = _clock.GetUtcNow();
        if (_relayRefreshedAt.TryGetValue(brainId.Value, out var lastRefresh) && now - lastRefresh < RelayCacheFor) { return; }

        using var refreshTimeout = new CancellationTokenSource(AvailabilityTimeout, _clock);
        using var bounded = CancellationTokenSource.CreateLinkedTokenSource(ct, refreshTimeout.Token);
        try
        {
            var answer = await relay.BrainComputeNodesAsync(brainId.Value, bounded.Token).ConfigureAwait(false);
            SetBoundedRelayState(brainId.Value, now, answer is not null && string.Equals(answer.Brain, brainId.Value, StringComparison.Ordinal) ? answer : null);
            if (answer is not null && string.Equals(answer.Brain, brainId.Value, StringComparison.Ordinal))
            {
                await RecordRelayNodesAsync(brainId, answer, ct).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch (Exception error) when (IsDisconnectOrUnavailable(error, ct) || error is InvalidDataException or JsonException)
        {
            SetBoundedRelayState(brainId.Value, now, null);
            LogRelayRefreshFailed(_logger, error, brainId.Value);
        }
    }

    private void SetBoundedRelayState(string brainKey, DateTimeOffset now, BrainComputeNodesResponse? snapshot)
    {
        if (_relayRefreshedAt.Count >= MaxTrackedBrains && !_relayRefreshedAt.ContainsKey(brainKey))
        {
            var oldest = _relayRefreshedAt.OrderBy(static kv => kv.Value).Select(static kv => kv.Key).FirstOrDefault();
            if (oldest is not null)
            {
                _relayRefreshedAt.TryRemove(oldest, out _);
                _relaySnapshots.TryRemove(oldest, out _);
            }
        }

        _relayRefreshedAt[brainKey] = now;
        _relaySnapshots[brainKey] = snapshot;
    }

    private async Task RecordRelayNodesAsync(BrainId brainId, BrainComputeNodesResponse answer, CancellationToken ct)
    {
        foreach (var advertised in answer.Nodes)
        {
            if (string.IsNullOrWhiteSpace(advertised.MachineId)) { continue; }
            if (thisMachine is not null && string.Equals(advertised.MachineId, thisMachine.Value, StringComparison.Ordinal)) { continue; }
            await RecordHeartbeatAsync(brainId, advertised, ct).ConfigureAwait(false);
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Swallowed failure: connected client '{MachineId}' failed during {LaneName} dispatch for brain '{BrainId}'; falling back")]
    private static partial void LogDispatchFailed(ILogger logger, Exception error, string machineId, string laneName, string brainId);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Swallowed failure: connected client '{MachineId}' unavailable or timed out ({BudgetMs} ms budget) for brain '{BrainId}'")]
    private static partial void LogProbeUnavailable(ILogger logger, Exception error, string machineId, long budgetMs, string brainId);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Swallowed failure: refreshing connected compute nodes from relay for brain '{BrainId}'")]
    private static partial void LogRelayRefreshFailed(ILogger logger, Exception error, string brainId);

    private static IEnumerable<ConnectedComputeNode> EligibleFor<TRequest, TResponse>(
        ComputeLane<TRequest, TResponse> lane,
        ConnectedComputeNode[] nodes)
        where TRequest : class
        where TResponse : class
        => nodes.Where(lane.IsEligible).OrderByDescending(static n => n.LastHeartbeatAt).ThenBy(static n => n.MachineId, StringComparer.Ordinal);

    private static bool IsDisconnectOrUnavailable(Exception error, CancellationToken callerCt)
        => error is HttpRequestException or IOException or TimeoutException or DeviceUnavailableException or DeviceLinkRevokedException
            || (error is OperationCanceledException && !callerCt.IsCancellationRequested);

    private static ConnectedComputeNode ToPublicNode(TrackedComputeNode tracked, DateTimeOffset now, TimeSpan ttl)
    {
        var isOnline = !tracked.ExplicitlyOffline && (now - tracked.LastHeartbeatAt) <= ttl;
        return new ConnectedComputeNode(
            tracked.BrainId, tracked.MachineId, tracked.DeviceName, tracked.ConsentMode, tracked.SandboxReady, tracked.SandboxRuntime,
            isOnline ? ComputeNodeStatus.Online : ComputeNodeStatus.Offline, tracked.LastHeartbeatAt, tracked.KeyThumbprint,
            tracked.AllowClientCodeSandbox, tracked.AdvertisedCapabilities, tracked.AllowWindowsFolderGateway, tracked.AllowConsole,
            tracked.ConsentedFolderLabels, tracked.ConsoleRequiresPersonApproval, tracked.AllowConnectedEngineering);
    }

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
                brain, advertised.MachineId, advertised.DeviceName, advertised.ConsentMode, advertised.SandboxReady,
                advertised.SandboxRuntime, ComputeNodeStatus.Online, advertised.HeartbeatAt, advertised.KeyThumbprint,
                advertised.AllowClientCodeSandbox, advertised.AdvertisedCapabilities, advertised.AllowWindowsFolderGateway,
                advertised.AllowConsole, advertised.ConsentedFolderLabels, advertised.ConsoleRequiresPersonApproval,
                advertised.AllowConnectedEngineering);
    }

    private sealed record TrackedComputeNode(
        string BrainId, string MachineId, string DeviceName, ComputeConsentMode ConsentMode, bool SandboxReady, string SandboxRuntime,
        DateTimeOffset LastHeartbeatAt, string? KeyThumbprint, bool AllowClientCodeSandbox, string[]? AdvertisedCapabilities,
        bool AllowWindowsFolderGateway, bool AllowConsole, string[]? ConsentedFolderLabels, bool ConsoleRequiresPersonApproval,
        bool AllowConnectedEngineering, bool ExplicitlyOffline);
}
