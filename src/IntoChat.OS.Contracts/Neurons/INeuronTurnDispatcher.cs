namespace IntoChat.OS.Neurons;

public interface INeuronTurnDispatcher
{
    IAsyncEnumerable<Signal> ProcessAsync(
        Neuron neuron,
        ReadOnlyMemory<Signal> signals,
        CancellationToken ct = default);
}
