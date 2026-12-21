namespace DigitalBrain;

public interface INeuron
{
    NeuronId Id { get; }

    ActivationThreshold? Threshold => null;

    ValueTask OnActivatedAsync(CancellationToken ct = default) => ValueTask.CompletedTask;

    ValueTask OnDeactivatedAsync(CancellationToken ct = default) => ValueTask.CompletedTask;

    IAsyncEnumerable<Signal> ReactAsync(SignalEnvelope stimulus, CancellationToken ct = default);
}

public abstract class NeuronBase(NeuronId id, ActivationThreshold? threshold = null) : INeuron
{
    public NeuronId Id { get; } = id;

    public ActivationThreshold? Threshold { get; } = threshold;

    public abstract IAsyncEnumerable<Signal> ReactAsync(SignalEnvelope stimulus, CancellationToken ct = default);
}
