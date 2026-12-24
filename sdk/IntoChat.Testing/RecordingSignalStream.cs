using System.Collections.Concurrent;
using DigitalBrain.Engine;

namespace IntoChat.Testing;

public sealed class RecordingSignalStream : ISignalStream
{
    private readonly InMemorySignalStream _inner = new();
    private readonly ConcurrentQueue<Impulse<Signal>> _recorded = new();

    public ValueTask PublishAsync(BrainId brainId, Impulse<Signal> impulse, CancellationToken ct = default)
    {
        _recorded.Enqueue(impulse);
        return _inner.PublishAsync(brainId, impulse, ct);
    }

    public IAsyncEnumerable<Impulse<TSignal>> SubscribeAsync<TSignal>(BrainId brainId, NeuronTarget source, CancellationToken ct = default)
        where TSignal : Signal
        => _inner.SubscribeAsync<TSignal>(brainId, source, ct);

    public ValueTask DisposeAsync() => _inner.DisposeAsync();

    public IReadOnlyList<Impulse<Signal>> AllImpulses => [.. _recorded];

    public IReadOnlyList<TSignal> OfType<TSignal>() where TSignal : Signal
        => [.. _recorded.Select(static i => i.Signal).OfType<TSignal>()];
}
