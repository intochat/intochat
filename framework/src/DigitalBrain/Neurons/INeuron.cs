using System.Runtime.CompilerServices;

namespace DigitalBrain;

public interface INeuron
{
    NeuronId Id { get; }

    ActivationThreshold? Threshold => null;

    AuthorityRing Ring => AuthorityRing.Owner;

    PackId? PackId => null;

    ValueTask OnActivatedAsync(CancellationToken ct = default) => ValueTask.CompletedTask;

    ValueTask OnDeactivatedAsync(CancellationToken ct = default) => ValueTask.CompletedTask;

    IAsyncEnumerable<Signal> ReactAsync(IReadOnlyList<SignalEnvelope> stimuli, CancellationToken ct = default);
}

public abstract class NeuronBase(NeuronId id, ActivationThreshold? threshold = null) : INeuron
{
    public NeuronId Id { get; } = id;

    public ActivationThreshold? Threshold { get; } = threshold;

    public virtual async IAsyncEnumerable<Signal> ReactAsync(
        IReadOnlyList<SignalEnvelope> stimuli,
        [EnumeratorCancellation] CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(stimuli);
        foreach (var stimulus in stimuli)
        {
            await foreach (var emitted in ReactAsync(stimulus, ct))
            {
                yield return emitted;
            }
        }
    }

    protected abstract IAsyncEnumerable<Signal> ReactAsync(SignalEnvelope stimulus, CancellationToken ct = default);
}
