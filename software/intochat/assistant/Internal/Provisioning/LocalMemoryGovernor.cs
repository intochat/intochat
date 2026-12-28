using IntoChat.Sdk.AI;
using IntoChat.Sdk.AI.Devices;
using IntoChat.Telemetry;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace IntoChat.Software.Assistant.Internal.Provisioning;

/// <summary>
/// Host-local GPU VRAM lease &amp; LRU eviction governor (strictly <see cref="IHostedService"/> +
/// <see cref="IAsyncDisposable"/>, never a migratable Orleans grain). Guarantees clean pre-swap
/// teardown of previous local <c>llama-server</c> processes before loading a larger model on
/// constrained VRAM GPUs (e.g., 16 GiB).
/// </summary>
internal sealed class LocalMemoryGovernor : IHostedService, IAsyncDisposable
{
    private const long GiB = 1024L * 1024L * 1024L;

    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly List<GpuSlot> _slots = [];
    private readonly TimeProvider _clock;
    private readonly ILogger<LocalMemoryGovernor>? _logger;
    private readonly TimeSpan _idleTimeout;
    private CancellationTokenSource? _loopCts;
    private Task? _loopTask;

    public LocalMemoryGovernor(
        TimeProvider clock,
        ILogger<LocalMemoryGovernor>? logger = null,
        long? usableVramBytes = null,
        TimeSpan? idleTimeout = null)
    {
        _clock = clock;
        _logger = logger;
        UsableVramBytes = usableVramBytes ?? (16L * GiB - LlamaCppVramFitCalculator.DefaultDesktopReserveCpuPerceptionBytes);
        _idleTimeout = idleTimeout ?? TimeSpan.FromMinutes(15);
    }

    public long UsableVramBytes { get; }

    public long ActiveAllocatedVramBytes
    {
        get
        {
            _gate.Wait();
            try
            {
                return _slots.Sum(static s => s.AllocatedVramBytes);
            }
            finally
            {
                _gate.Release();
            }
        }
    }

    public IReadOnlyList<ModelId> LoadedModels
    {
        get
        {
            _gate.Wait();
            try
            {
                return [.. _slots.Select(static s => s.ModelId)];
            }
            finally
            {
                _gate.Release();
            }
        }
    }

    public Task StartAsync(CancellationToken cancellationToken)
    {
        _loopCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        _loopTask = RunIdleEvictionLoopAsync(_loopCts.Token);
        return Task.CompletedTask;
    }

    public async Task StopAsync(CancellationToken cancellationToken)
    {
        if (_loopCts is not null)
        {
            await _loopCts.CancelAsync();
            if (_loopTask is not null)
            {
                try { await _loopTask; }
                catch (OperationCanceledException) { }
            }
        }

        await EvictAllAsync(cancellationToken);
    }

    public async Task AcquireGpuSlotAsync(
        ModelId modelId,
        long requiredVramBytes,
        Func<CancellationToken, ValueTask> unloadCallback,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(unloadCallback);
        var boundedRequired = Math.Max(0L, requiredVramBytes);

        await _gate.WaitAsync(ct);
        try
        {
            var existing = _slots.FirstOrDefault(s => string.Equals(s.ModelId.Value, modelId.Value, StringComparison.OrdinalIgnoreCase));
            if (existing is not null)
            {
                existing.LastUsedUtc = _clock.GetUtcNow();
                return;
            }

            while (_slots.Count > 0 && (_slots.Sum(static s => s.AllocatedVramBytes) + boundedRequired) > UsableVramBytes)
            {
                var lru = _slots.OrderBy(static s => s.LastUsedUtc).First();
                _slots.Remove(lru);
                _logger?.LogInformation("LocalMemoryGovernor evicting '{EvictedModel}' ({EvictedBytes} B) before loading '{IncomingModel}'.", lru.ModelId.Value, lru.AllocatedVramBytes, modelId.Value);
                await lru.UnloadCallback(ct);
                IntoChatTelemetry.MemoryGovernorEvictions.Add(
                    1,
                    new KeyValuePair<string, object?>("evicted_model", lru.ModelId.Value),
                    new KeyValuePair<string, object?>("incoming_model", modelId.Value));
            }

            _slots.Add(new GpuSlot(modelId, boundedRequired, _clock.GetUtcNow(), unloadCallback));
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task ReleaseGpuSlotAsync(ModelId modelId, CancellationToken ct = default)
    {
        await _gate.WaitAsync(ct);
        try
        {
            _slots.RemoveAll(s => string.Equals(s.ModelId.Value, modelId.Value, StringComparison.OrdinalIgnoreCase));
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task EvictAllAsync(CancellationToken ct = default)
    {
        List<GpuSlot> toEvict;
        await _gate.WaitAsync(ct);
        try
        {
            toEvict = [.. _slots];
            _slots.Clear();
        }
        finally
        {
            _gate.Release();
        }

        foreach (var slot in toEvict)
        {
            try
            {
                await slot.UnloadCallback(ct);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                _logger?.LogWarning(ex, "LocalMemoryGovernor failed to unload '{ModelId}' during shutdown.", slot.ModelId.Value);
            }
        }
    }

    public async ValueTask DisposeAsync()
    {
        await StopAsync(CancellationToken.None);
        _loopCts?.Dispose();
        _gate.Dispose();
    }

    private async Task RunIdleEvictionLoopAsync(CancellationToken ct)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromMinutes(1), _clock);
        while (await timer.WaitForNextTickAsync(ct))
        {
            var now = _clock.GetUtcNow();
            List<GpuSlot> expired = [];

            await _gate.WaitAsync(ct);
            try
            {
                for (var i = _slots.Count - 1; i >= 0; i--)
                {
                    if ((now - _slots[i].LastUsedUtc) >= _idleTimeout)
                    {
                        expired.Add(_slots[i]);
                        _slots.RemoveAt(i);
                    }
                }
            }
            finally
            {
                _gate.Release();
            }

            foreach (var slot in expired)
            {
                await slot.UnloadCallback(ct);
                IntoChatTelemetry.MemoryGovernorEvictions.Add(
                    1,
                    new KeyValuePair<string, object?>("evicted_model", slot.ModelId.Value),
                    new KeyValuePair<string, object?>("reason", "idle"));
            }
        }
    }

    private sealed class GpuSlot(
        ModelId modelId,
        long allocatedVramBytes,
        DateTimeOffset lastUsedUtc,
        Func<CancellationToken, ValueTask> unloadCallback)
    {
        public ModelId ModelId { get; } = modelId;
        public long AllocatedVramBytes { get; } = allocatedVramBytes;
        public DateTimeOffset LastUsedUtc { get; set; } = lastUsedUtc;
        public Func<CancellationToken, ValueTask> UnloadCallback { get; } = unloadCallback;
    }
}
