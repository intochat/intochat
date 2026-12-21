using System.Runtime.CompilerServices;
using DigitalBrain.Vectors;

namespace DigitalBrain.Testing;

public class DelegateNeuron : NeuronBase
{
    private readonly Func<IReadOnlyList<SignalEnvelope>, CancellationToken, IAsyncEnumerable<Signal>> _handler;
    private int _activationCount;

    public DelegateNeuron(
        NeuronId id,
        Func<SignalEnvelope, IEnumerable<Signal>> syncHandler,
        ActivationThreshold? threshold = null,
        AuthorityRing ring = AuthorityRing.Owner,
        PackId? packId = null)
        : this(id, WrapSync(syncHandler), threshold, ring, packId)
    {
    }

    public DelegateNeuron(
        NeuronId id,
        Func<IReadOnlyList<SignalEnvelope>, CancellationToken, IAsyncEnumerable<Signal>> asyncHandler,
        ActivationThreshold? threshold = null,
        AuthorityRing ring = AuthorityRing.Owner,
        PackId? packId = null)
        : base(id, threshold)
    {
        ArgumentNullException.ThrowIfNull(asyncHandler);
        _handler = asyncHandler;
        Ring = ring;
        PackId = packId;
    }

    public AuthorityRing Ring { get; }

    public PackId? PackId { get; }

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

    protected override IAsyncEnumerable<Signal> ReactAsync(SignalEnvelope stimulus, CancellationToken ct = default)
        => _handler([stimulus], ct);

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

public sealed class SemanticDelegateNeuron : DelegateNeuron, ISemanticNeuron
{
    public SemanticDelegateNeuron(
        NeuronId id,
        EmbeddingVector meaning,
        Func<SignalEnvelope, IEnumerable<Signal>> syncHandler,
        ActivationThreshold? threshold = null,
        AuthorityRing ring = AuthorityRing.Owner,
        PackId? packId = null)
        : base(id, syncHandler, threshold, ring, packId)
    {
        ArgumentNullException.ThrowIfNull(meaning);
        Meaning = meaning;
    }

    public SemanticDelegateNeuron(
        NeuronId id,
        EmbeddingVector meaning,
        Func<IReadOnlyList<SignalEnvelope>, CancellationToken, IAsyncEnumerable<Signal>> asyncHandler,
        ActivationThreshold? threshold = null,
        AuthorityRing ring = AuthorityRing.Owner,
        PackId? packId = null)
        : base(id, asyncHandler, threshold, ring, packId)
    {
        ArgumentNullException.ThrowIfNull(meaning);
        Meaning = meaning;
    }

    public EmbeddingVector Meaning { get; }
}
