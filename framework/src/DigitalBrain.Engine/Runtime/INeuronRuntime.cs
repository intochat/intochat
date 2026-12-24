using System.Diagnostics.CodeAnalysis;

namespace DigitalBrain.Engine;

public interface INeuronRuntime : IAsyncDisposable
{
    ValueTask MountAsync(ILocalNeuron neuron, CancellationToken ct = default);

    ValueTask<bool> UnmountAsync(NeuronId id, CancellationToken ct = default);

    ValueTask<IReadOnlyList<Signal>> ExecuteAsync(
        NeuronId id,
        ReadOnlyMemory<Signal> signals,
        CancellationToken ct = default);

    bool TryGetMountedNeuron(NeuronId id, [NotNullWhen(true)] out ILocalNeuron? neuron)
    {
        neuron = null;
        return false;
    }
}
