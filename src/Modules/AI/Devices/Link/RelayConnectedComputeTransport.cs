using System.Text.Json;
using DigitalBrain;
using Microsoft.Extensions.Options;

namespace IntoChat.OS.Modules.Devices.Link;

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
        if (!await relay.IsConfiguredAsync(ct).ConfigureAwait(false)) { return null; }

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

            return await ExecuteStreamAsync(brainId, node, lane, stream, request, call, budget, ct).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested) { return null; }
        catch (DeviceUnavailableException) { return null; }
    }

    private async Task<TResponse?> ExecuteStreamAsync<TRequest, TResponse>(
        BrainId brainId,
        ConnectedComputeNode node,
        ComputeLane<TRequest, TResponse> lane,
        ComputeLaneStream<TRequest, TResponse> stream,
        TRequest request,
        RemoteSynapseCall call,
        TimeSpan budget,
        CancellationToken ct)
        where TRequest : class
        where TResponse : class
    {
        using var budgetCts = new CancellationTokenSource(budget, _clock);
        using var linkedCts = CancellationTokenSource.CreateLinkedTokenSource(ct, budgetCts.Token);
        TResponse? terminal = null;
        string? lastError = null;
        var answered = false;

        await foreach (var chunk in tunnel.Stream(brainId, call, linkedCts.Token).ConfigureAwait(false))
        {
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
            if (chunk.Done) { break; }
        }

        return terminal ?? stream.Failure(request, node.MachineId, lastError ?? $"Connected PC {lane.Name} stream ended without a terminal result.");
    }
}
