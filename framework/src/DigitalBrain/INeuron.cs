namespace DigitalBrain;

public interface INeuron
{
    NeuronId Id { get; }

    ValueTask OnActivatedAsync(CancellationToken ct = default) => ValueTask.CompletedTask;

    ValueTask OnDeactivatedAsync(CancellationToken ct = default) => ValueTask.CompletedTask;

    IAsyncEnumerable<Signal> ProcessAsync(
        ReadOnlyMemory<Signal> signals,
        CancellationToken ct = default);
}

public abstract class NeuronBase : INeuron
{
    protected NeuronBase(NeuronId id)
    {
        if (id.IsEmpty) { throw new ArgumentException("NeuronBase requires a valid NeuronId.", nameof(id)); }
        Id = id;
    }

    public NeuronId Id { get; }

    public virtual ValueTask OnActivatedAsync(CancellationToken ct = default) => ValueTask.CompletedTask;

    public virtual ValueTask OnDeactivatedAsync(CancellationToken ct = default) => ValueTask.CompletedTask;

    public abstract IAsyncEnumerable<Signal> ProcessAsync(
        ReadOnlyMemory<Signal> signals,
        CancellationToken ct = default);
}
