namespace DigitalBrain.Engine;

public interface ILocalNeuron
{
    NeuronId Id { get; }

    ValueTask OnActivatedAsync(CancellationToken ct = default) => ValueTask.CompletedTask;

    ValueTask OnDeactivatedAsync(CancellationToken ct = default) => ValueTask.CompletedTask;

    IAsyncEnumerable<Signal> ProcessAsync(
        ReadOnlyMemory<Signal> signals,
        CancellationToken ct = default);
}
