using System.Runtime.CompilerServices;

namespace DigitalBrain.Testing;

public sealed class DelegateNeuron : NeuronBase
{
    private readonly Func<IReadOnlyList<SignalEnvelope>, CancellationToken, IAsyncEnumerable<Signal>> _handler;
    private int _activationCount;

    public DelegateNeuron(
        NeuronId id,
        Func<SignalEnvelope, IEnumerable<Signal>> syncHandler,
        float? threshold = null,
        Embedding? meaning = null)
        : this(id, WrapSync(syncHandler), threshold, meaning)
    {
    }

    public DelegateNeuron(
        NeuronId id,
        Func<IReadOnlyList<SignalEnvelope>, CancellationToken, IAsyncEnumerable<Signal>> asyncHandler,
        float? threshold = null,
        Embedding? meaning = null)
        : base(id, threshold, meaning)
    {
        ArgumentNullException.ThrowIfNull(asyncHandler);
        _handler = asyncHandler;
    }

    public int ActivationCount => Volatile.Read(ref _activationCount);

    public override async IAsyncEnumerable<Signal> ReactAsync(
        IReadOnlyList<SignalEnvelope> stimuli,
        [EnumeratorCancellation] CancellationToken ct = default)
    {
        _ = Interlocked.Increment(ref _activationCount);
        await foreach (var emitted in _handler(stimuli, ct))
        {
            yield return emitted;
        }
    }

    private static Func<IReadOnlyList<SignalEnvelope>, CancellationToken, IAsyncEnumerable<Signal>> WrapSync(
        Func<SignalEnvelope, IEnumerable<Signal>> syncHandler)
    {
        ArgumentNullException.ThrowIfNull(syncHandler);
        return (stimuli, ct) => EnumerateSyncAsync(stimuli, syncHandler, ct);
    }

    private static async IAsyncEnumerable<Signal> EnumerateSyncAsync(
        IReadOnlyList<SignalEnvelope> stimuli,
        Func<SignalEnvelope, IEnumerable<Signal>> syncHandler,
        [EnumeratorCancellation] CancellationToken ct)
    {
        foreach (var stimulus in stimuli)
        {
            ct.ThrowIfCancellationRequested();
            foreach (var signal in syncHandler(stimulus))
            {
                yield return signal;
            }
        }

        await Task.CompletedTask;
    }
}
