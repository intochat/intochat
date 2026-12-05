namespace DigitalBrain;

/// <summary>
/// A brain: resolves typed neuron contracts, publishes signals, and streams journaled events within one <see cref="BrainId"/>.
/// </summary>
public interface IBrain
{
    /// <summary>This brain's identifier.</summary>
    BrainId Id { get; }

    /// <summary>Resolves the default neuron of <typeparamref name="T"/> in this brain.</summary>
    T Get<T>() where T : class;

    /// <summary>Resolves the neuron of <typeparamref name="T"/> at <paramref name="key"/> in this brain.</summary>
    T Get<T>(string key) where T : class;

    /// <summary>Resolves the neuron of <typeparamref name="T"/> at <paramref name="id"/>.</summary>
    T Get<T>(NeuronId id) where T : class;

    /// <summary>Publishes <paramref name="signal"/> into this brain's signal log.</summary>
    ValueTask Publish<TSignal>(TSignal signal, CancellationToken ct = default) where TSignal : Signal;

    /// <summary>Streams journaled <typeparamref name="TSignal"/> events published in this brain after subscription opens.</summary>
    IAsyncEnumerable<BrainEvent<TSignal>> On<TSignal>(string? from = null, CancellationToken ct = default)
        where TSignal : Signal;

    /// <summary>Streams journaled events matching any of <paramref name="signalTypes"/> published in this brain after subscription opens.</summary>
    IAsyncEnumerable<BrainEvent<Signal>> On(Type[] signalTypes, string? from = null, CancellationToken ct = default);
}

/// <summary>A journaled signal observed from an <see cref="IBrain"/> stream.</summary>
public sealed record BrainEvent<TSignal>(
    long Sequence,
    NeuronId Publisher,
    string TraceId,
    DateTimeOffset Timestamp,
    TSignal Signal) where TSignal : Signal;
