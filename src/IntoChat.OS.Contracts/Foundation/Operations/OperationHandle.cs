using System.Collections.Concurrent;
using System.Diagnostics.CodeAnalysis;
using Microsoft.Extensions.Logging;

namespace DigitalBrain.Operations;

internal static partial class OperationPlanRegistry
{
    private static readonly ConcurrentDictionary<string, OperationPlan> Plans = new();
    public static void Register(string id, OperationPlan plan) => Plans[id] = plan;
    public static OperationPlan? Take(string id) => Plans.TryRemove(id, out var plan) ? plan : null;
    public static void Remove(string id) => _ = Plans.TryRemove(id, out _);
}

public sealed partial class OperationHandle : IOperation, IDisposable
{
    private readonly CancellationTokenSource _cancellation = new();
    private readonly TaskCompletionSource<OperationResult> _done = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly IOperationNeuron _neuron;
    private readonly TimeProvider _time;
    private readonly OperationRegistry _registry;
    private readonly bool _driven;
    private readonly ILogger _logger;
    private DateTimeOffset _lastReport = DateTimeOffset.MinValue;
    private int _completing;

    internal OperationHandle(OperationId id, BrainId brain, IOperationNeuron neuron, TimeProvider time, OperationRegistry registry, bool driven, ILogger logger)
    {
        Id = id;
        Brain = brain;
        _neuron = neuron;
        _time = time;
        _registry = registry;
        _driven = driven;
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
        if (driven) { _ = MonitorAsync(); }
    }

    public OperationId Id { get; }
    public BrainId Brain { get; }
    public CancellationToken Cancellation => _cancellation.Token;
    public Task<OperationResult> Completion => _done.Task;

    [SuppressMessage("Design", "CA1031:Do not catch general exception types", Justification = "Background polling logs errors without crashing.")]
    private async Task MonitorAsync()
    {
        try
        {
            while (!_done.Task.IsCompleted && !_cancellation.IsCancellationRequested)
            {
                await Task.Delay(TimeSpan.FromMilliseconds(100), _time).ConfigureAwait(false);
                var state = await _neuron.Get().ConfigureAwait(false);
                if (state is { Phase: OperationPhase.Done, Result: { } result }) { NotifyDone(result); break; }
            }
        }
        catch (OperationCanceledException error) when (_cancellation.IsCancellationRequested) { _ = error; }
        catch (Exception error) when (error is not OutOfMemoryException) { Warn_Monitoring_operation_neuron_state_fa(_logger, error); }
    }

    public async ValueTask Report(double fraction)
    {
        if (_cancellation.IsCancellationRequested || Volatile.Read(ref _completing) != 0) { return; }
        var now = _time.GetUtcNow();
        await _gate.WaitAsync().ConfigureAwait(false);
        try
        {
            if (_cancellation.IsCancellationRequested || (fraction < 1 && now - _lastReport < TimeSpan.FromMilliseconds(250))) { return; }
            _lastReport = now;
            if (!await _neuron.Progress(fraction).ConfigureAwait(false)) { await _cancellation.CancelAsync().ConfigureAwait(false); }
        }
        finally { _gate.Release(); }
    }

    public async ValueTask Complete(OperationResult result)
    {
        ArgumentNullException.ThrowIfNull(result);
        if (Interlocked.Exchange(ref _completing, 1) != 0) { return; }
        await _gate.WaitAsync().ConfigureAwait(false);
        try
        {
            var saved = await _neuron.Complete(result).ConfigureAwait(false);
            _ = _done.TrySetResult(saved.Result ?? result);
        }
        catch (Exception error) when (error is not OutOfMemoryException) { _ = _done.TrySetException(error); throw; }
        finally { _gate.Release(); _registry.Remove(Id); }
    }

    internal void NotifyDone(OperationResult result) { _ = _done.TrySetResult(result); _registry.Remove(Id); }

    internal async Task RequestCancel()
    {
        await _cancellation.CancelAsync().ConfigureAwait(false);
        if (!_driven) { await Complete(new OperationResult.Cancelled()).ConfigureAwait(false); }
    }

    internal void Fault(Exception error) { _ = _done.TrySetException(error); _registry.Remove(Id); }
    public void Dispose() { _cancellation.Dispose(); _gate.Dispose(); }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Monitoring operation neuron state failed.")]
    private static partial void Warn_Monitoring_operation_neuron_state_fa(ILogger logger, Exception exception);
}

public sealed partial class OperationRegistry
{
    private readonly ConcurrentDictionary<OperationId, OperationHandle> _running = new();
    public void Add(OperationHandle operation) => _running[operation.Id] = operation;
    public bool TryGet(OperationId id, out OperationHandle operation) => _running.TryGetValue(id, out operation!);
    public void Remove(OperationId id) => _ = _running.TryRemove(id, out _);
}
