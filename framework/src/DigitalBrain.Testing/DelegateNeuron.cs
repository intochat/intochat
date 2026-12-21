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

    public override IAsyncEnumerable<Signal> ReactAsync(
        IReadOnlyList<SignalEnvelope> stimuli,
        CancellationToken ct = default)
    {
        _ = Interlocked.Increment(ref _activationCount);
        return _handler(stimuli, ct);
    }

    private static Func<IReadOnlyList<SignalEnvelope>, CancellationToken, IAsyncEnumerable<Signal>> WrapSync(
        Func<SignalEnvelope, IEnumerable<Signal>> syncHandler)
    {
        ArgumentNullException.ThrowIfNull(syncHandler);
        return (stimuli, ct) => EnumerateSync(stimuli, syncHandler, ct).ToAsyncEnumerable();
    }

    private static IEnumerable<Signal> EnumerateSync(
        IReadOnlyList<SignalEnvelope> stimuli,
        Func<SignalEnvelope, IEnumerable<Signal>> syncHandler,
        CancellationToken ct)
    {
        foreach (var stimulus in stimuli)
        {
            ct.ThrowIfCancellationRequested();
            foreach (var signal in syncHandler(stimulus))
            {
                yield return signal;
            }
        }
    }
}
