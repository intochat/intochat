namespace DigitalBrain.Kernel;

public interface IClusterListeners
{
    Task<IAsyncDisposable> Listen<TSignal>(string listener, Func<NeuronId, TSignal, CancellationToken, Task> handler) where TSignal : Signal;
}
