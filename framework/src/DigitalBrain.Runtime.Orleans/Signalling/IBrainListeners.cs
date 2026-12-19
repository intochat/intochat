namespace DigitalBrain.Runtime.Orleans.Signalling;

public interface IBrainListeners
{
    Task<IAsyncDisposable> Listen<TSignal>(BrainId brain, Func<TSignal, CancellationToken, Task> handler) where TSignal : Signal;
}
