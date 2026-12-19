using DigitalBrain;
using DigitalBrain.Kernel;
using Grpc.Core;
using IntoChat.OS.Kernel.Platform.Proto;
using IntoChat.OS.Modules.AI.Resonance;
using Microsoft.Extensions.DependencyInjection;

namespace IntoChat.OS.Kernel.Platform.BrainTelemetry;

public sealed partial class WholeBrainGraphService
{
    public async Task StreamAsync(
        StreamBrainActivityRequest request,
        IServerStreamWriter<BrainActivityFrameProto> responseStream,
        CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(responseStream);
        using var subscription = _hub?.Subscribe(request.BrainId);
        var currentSnapshot = await BuildSnapshotAsync(request.BrainId, request.IncludeTier2Constellations, ct).ConfigureAwait(false);
        await responseStream.WriteAsync(new BrainActivityFrameProto { Snapshot = currentSnapshot }, ct).ConfigureAwait(false);
        await WriteInitialReplayAsync(request, responseStream, ct).ConfigureAwait(false);

        using var writeGate = new SemaphoreSlim(1, 1);
        using var stopCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        var tasks = BuildStreamPumpTasks(request, subscription, currentSnapshot, responseStream, writeGate, stopCts.Token);
        await RunAndObserveStreamTasksAsync(tasks, stopCts).ConfigureAwait(false);
    }

    private async Task WriteInitialReplayAsync(
        StreamBrainActivityRequest request,
        IServerStreamWriter<BrainActivityFrameProto> responseStream,
        CancellationToken ct)
    {
        if (_hub is null || request.ReplaySeconds <= 0)
        {
            return;
        }

        var replay = _hub.GetReplay(request.BrainId, request.ReplaySeconds);
        if (replay.Count > 0)
        {
            await responseStream.WriteAsync(new BrainActivityFrameProto { Flights = _hub.ToFlightBatchProto(replay) }, ct).ConfigureAwait(false);
        }
    }

    private List<Task> BuildStreamPumpTasks(
        StreamBrainActivityRequest request,
        BrainActivityHub.ActivitySubscription? subscription,
        BrainGraphSnapshotProto currentSnapshot,
        IServerStreamWriter<BrainActivityFrameProto> responseStream,
        SemaphoreSlim writeGate,
        CancellationToken stopToken)
    {
        var tasks = new List<Task>(2);
        if (subscription is not null && _hub is not null)
        {
            tasks.Add(RunFlightPumpAsync(subscription, _hub, responseStream, writeGate, _time, stopToken));
        }

        tasks.Add(RunTopologyDeltaLoopAsync(request.BrainId, request.IncludeTier2Constellations, currentSnapshot, responseStream, writeGate, stopToken));
        return tasks;
    }

    private async Task RunAndObserveStreamTasksAsync(List<Task> tasks, CancellationTokenSource stopCts)
    {
        try
        {
            _ = await Task.WhenAny(tasks).ConfigureAwait(false);
        }
        finally
        {
            await stopCts.CancelAsync().ConfigureAwait(false);
            try
            {
                await Task.WhenAll(tasks).ConfigureAwait(false);
            }
            catch (OperationCanceledException ex)
            {
                _ = ex;
            }
            catch (Exception ex)
            {
                Warn_WholeBrainGraphService_stream_pump_e(_logger, ex);
            }
        }
    }

    private static async Task RunFlightPumpAsync(
        BrainActivityHub.ActivitySubscription subscription,
        BrainActivityHub hub,
        IServerStreamWriter<BrainActivityFrameProto> responseStream,
        SemaphoreSlim writeGate,
        TimeProvider time,
        CancellationToken ct)
    {
        var reader = subscription.Reader;
        var batch = new List<BrainActivityEvent>(MaxFlightBatchSize);
        using var microBatchTimer = new PeriodicTimer(BrainActivityHub.MicroBatchWindow, time);
        while (await reader.WaitToReadAsync(ct).ConfigureAwait(false))
        {
            DrainBatch(reader, batch);
            if (batch.Count < MaxFlightBatchSize && await microBatchTimer.WaitForNextTickAsync(ct).ConfigureAwait(false))
            {
                DrainBatch(reader, batch);
            }

            if (batch.Count == 0) { continue; }
            await WriteFrameAsync(responseStream, writeGate, new BrainActivityFrameProto { Flights = hub.ToFlightBatchProto(batch) }, ct).ConfigureAwait(false);
        }
    }

    private static void DrainBatch(System.Threading.Channels.ChannelReader<BrainActivityEvent> reader, List<BrainActivityEvent> batch)
    {
        batch.Clear();
        while (batch.Count < MaxFlightBatchSize && reader.TryRead(out var item))
        {
            batch.Add(item);
        }
    }

    private static async Task WriteFrameAsync(
        IServerStreamWriter<BrainActivityFrameProto> responseStream,
        SemaphoreSlim writeGate,
        BrainActivityFrameProto frame,
        CancellationToken ct)
    {
        await writeGate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            await responseStream.WriteAsync(frame, ct).ConfigureAwait(false);
        }
        finally
        {
            _ = writeGate.Release();
        }
    }

    private static async Task<long> LatestResonanceTickAsync(BrainResonanceCoordinator? coordinator, BrainId brain)
    {
        if (coordinator is null) { return -1L; }
        var delta = await coordinator.HostFor(brain).GetLatestVizDelta(brain).ConfigureAwait(false);
        return delta?.Tick ?? -1L;
    }

    private async Task RunTopologyDeltaLoopAsync(
        string brainId,
        bool includeTier2Constellations,
        BrainGraphSnapshotProto currentSnapshot,
        IServerStreamWriter<BrainActivityFrameProto> responseStream,
        SemaphoreSlim writeGate,
        CancellationToken ct)
    {
        var coordinator = _services.GetService<BrainResonanceCoordinator>();
        var targetBrain = new BrainId(brainId);
        var lastVersion = _hub?.GetTopologyVersion(brainId) ?? 0;
        var lastResonanceTick = await LatestResonanceTickAsync(coordinator, targetBrain).ConfigureAwait(false);
        var lastRefresh = _time.GetUtcNow();
        using var timer = new PeriodicTimer(TopologyCheckTick, _time);
        while (await timer.WaitForNextTickAsync(ct).ConfigureAwait(false))
        {
            var now = _time.GetUtcNow();
            var version = _hub?.GetTopologyVersion(brainId) ?? 0;
            var resTick = await LatestResonanceTickAsync(coordinator, targetBrain).ConfigureAwait(false);
            if (version == lastVersion && resTick == lastResonanceTick && now - lastRefresh < TopologyRefreshInterval) { continue; }
            lastVersion = version;
            lastResonanceTick = resTick;
            lastRefresh = now;
            var nextSnapshot = await BuildSnapshotAsync(brainId, includeTier2Constellations, ct).ConfigureAwait(false);
            if (ComputeDelta(currentSnapshot, nextSnapshot, nextSnapshot.ServerTimeMs) is not { } delta) { continue; }
            currentSnapshot = nextSnapshot;
            await WriteFrameAsync(responseStream, writeGate, new BrainActivityFrameProto { Delta = delta }, ct).ConfigureAwait(false);
        }
    }
}
