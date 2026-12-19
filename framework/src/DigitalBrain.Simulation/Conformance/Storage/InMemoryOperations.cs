using System.Collections.Concurrent;
using DigitalBrain.Operations;

namespace DigitalBrain.Testing.Conformance.Storage;

public interface IOperationsProbe
{
    Task<OperationResult> WaitFor(OperationId id, CancellationToken ct);
}

public sealed record InMemoryOperationEvent(OperationId Id, string Stage, double? Fraction, OperationResult? Result);

public sealed class InMemoryOperations : IOperations, IOperationsProbe
{
    private readonly ConcurrentDictionary<OperationId, Handle> _operations = new();
    private readonly ConcurrentQueue<InMemoryOperationEvent> _events = new();
    private int _next;

    public IReadOnlyList<InMemoryOperationEvent> Events => [.. _events];

    public OperationPlan PlanOf(OperationId id) => Get(id).Plan;

    public Task<IOperation> Start(OperationPlan plan, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(plan);
        var handle = new Handle(this, new OperationId($"mop-{Interlocked.Increment(ref _next)}"), plan);
        _operations[handle.Id] = handle;
        _events.Enqueue(new InMemoryOperationEvent(handle.Id, "started", null, null));
        return Task.FromResult<IOperation>(handle);
    }

    public async Task Cancel(OperationId id, CancellationToken ct) => await Get(id).Cancel().ConfigureAwait(false);

    public Task<OperationResult> WaitFor(OperationId id, CancellationToken ct) => Get(id).Done.Task.WaitAsync(ct);

    private Handle Get(OperationId id) =>
        _operations.TryGetValue(id, out var handle) ? handle : throw new KeyNotFoundException($"No operation {id}.");

    private sealed class Handle(InMemoryOperations owner, OperationId id, OperationPlan plan) : IOperation, IDisposable
    {
        private readonly CancellationTokenSource _cancellation = new();
        private readonly Lock _completionGate = new();

        public OperationId Id { get; } = id;

        public OperationPlan Plan { get; } = plan;

        public TaskCompletionSource<OperationResult> Done { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public CancellationToken Cancellation => _cancellation.Token;

        public void Dispose() => _cancellation.Dispose();

        public ValueTask Report(double fraction)
        {
            owner._events.Enqueue(new InMemoryOperationEvent(Id, "progress", Math.Clamp(fraction, 0, 1), null));
            return ValueTask.CompletedTask;
        }

        public ValueTask Complete(OperationResult result)
        {
            ArgumentNullException.ThrowIfNull(result);
            lock (_completionGate)
            {
                if (!Done.Task.IsCompleted)
                {
                    owner._events.Enqueue(new InMemoryOperationEvent(Id, "done", null, result));
                    Done.SetResult(result);
                }
            }
            return ValueTask.CompletedTask;
        }

        public async Task Cancel()
        {
            await _cancellation.CancelAsync().ConfigureAwait(false);
            await Complete(new OperationResult.Cancelled()).ConfigureAwait(false);
        }
    }
}
