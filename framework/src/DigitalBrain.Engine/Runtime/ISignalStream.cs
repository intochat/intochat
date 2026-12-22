namespace DigitalBrain.Engine.Runtime;

public interface ISignalStream : IAsyncDisposable
{
    ValueTask PublishAsync(BrainId brainId, Impulse<Signal> impulse, CancellationToken ct = default);

    IAsyncEnumerable<Impulse<TSignal>> SubscribeAsync<TSignal>(
        BrainId brainId,
        NeuronTarget source,
        CancellationToken ct = default) where TSignal : Signal;
}
