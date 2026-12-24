using System.Runtime.CompilerServices;

using DigitalBrain.Engine;

namespace DigitalBrain.Testing;

public sealed class DelegateNeuron : ILocalNeuron
{
    private readonly Func<ReadOnlyMemory<Signal>, CancellationToken, IAsyncEnumerable<Signal>> _handler;
    private int _activationCount;

    public DelegateNeuron(
        NeuronId id,
        Func<Signal, IEnumerable<Signal>> syncHandler)
        : this(id, WrapSync(syncHandler))
    {
    }

    public DelegateNeuron(
        NeuronId id,
        Func<ReadOnlyMemory<Signal>, CancellationToken, ValueTask<IReadOnlyList<Signal>>> asyncBatchHandler)
        : this(id, WrapBatch(asyncBatchHandler))
    {
    }

    public DelegateNeuron(
        NeuronId id,
        Func<ReadOnlyMemory<Signal>, CancellationToken, IAsyncEnumerable<Signal>> asyncHandler)
    {
        if (id.IsEmpty) { throw new ArgumentException("NeuronId cannot be empty.", nameof(id)); }
        ArgumentNullException.ThrowIfNull(asyncHandler);
        Id = id;
        _handler = asyncHandler;
    }

    public NeuronId Id { get; }

    public int ActivationCount => Volatile.Read(ref _activationCount);

    public IAsyncEnumerable<Signal> ProcessAsync(
        ReadOnlyMemory<Signal> signals,
        CancellationToken ct = default)
    {
        _ = Interlocked.Increment(ref _activationCount);
        return _handler(signals, ct);
    }

    private static Func<ReadOnlyMemory<Signal>, CancellationToken, IAsyncEnumerable<Signal>> WrapSync(
        Func<Signal, IEnumerable<Signal>> syncHandler)
    {
        ArgumentNullException.ThrowIfNull(syncHandler);
        return (signals, ct) => EnumerateSyncAsync(signals, syncHandler, ct);
    }

    private static Func<ReadOnlyMemory<Signal>, CancellationToken, IAsyncEnumerable<Signal>> WrapBatch(
        Func<ReadOnlyMemory<Signal>, CancellationToken, ValueTask<IReadOnlyList<Signal>>> batchHandler)
    {
        ArgumentNullException.ThrowIfNull(batchHandler);
        return (signals, ct) => EnumerateBatchAsync(signals, batchHandler, ct);
    }

    private static async IAsyncEnumerable<Signal> EnumerateSyncAsync(
        ReadOnlyMemory<Signal> signals,
        Func<Signal, IEnumerable<Signal>> syncHandler,
        [EnumeratorCancellation] CancellationToken ct)
    {
        for (var i = 0; i < signals.Length; i++)
        {
            ct.ThrowIfCancellationRequested();
            foreach (var emitted in syncHandler(signals.Span[i]))
            {
                yield return emitted;
            }
        }

        await Task.CompletedTask;
    }

    private static async IAsyncEnumerable<Signal> EnumerateBatchAsync(
        ReadOnlyMemory<Signal> signals,
        Func<ReadOnlyMemory<Signal>, CancellationToken, ValueTask<IReadOnlyList<Signal>>> batchHandler,
        [EnumeratorCancellation] CancellationToken ct)
    {
        var results = await batchHandler(signals, ct);
        for (var i = 0; i < results.Count; i++)
        {
            yield return results[i];
        }
    }
}
