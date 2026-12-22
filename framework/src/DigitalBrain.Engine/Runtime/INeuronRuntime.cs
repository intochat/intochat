namespace DigitalBrain.Engine.Runtime;

public interface INeuronRuntime : IAsyncDisposable
{
    ValueTask MountAsync(INeuron neuron, CancellationToken ct = default);

    ValueTask<bool> UnmountAsync(NeuronId id, CancellationToken ct = default);

    ValueTask<IReadOnlyList<Signal>> ExecuteAsync(
        NeuronId id,
        ReadOnlyMemory<Signal> signals,
        CancellationToken ct = default);
}
