namespace DigitalBrain;

public interface IBrain
{
    BrainId Id { get; }

    T Get<T>() where T : class;

    T Get<T>(string key) where T : class;

    T Get<T>(NeuronId id) where T : class;

    ValueTask Publish<TSignal>(TSignal signal, CancellationToken ct = default) where TSignal : Signal;

    IAsyncEnumerable<BrainEvent<TSignal>> On<TSignal>(string? from = null, CancellationToken ct = default)
        where TSignal : Signal;

    IAsyncEnumerable<BrainEvent<Signal>> On(Type[] signalTypes, string? from = null, CancellationToken ct = default);

    IAsyncEnumerable<BrainEvent<TSignal>> On<TSignal>(object source, CancellationToken ct = default)
        where TSignal : Signal
        => On<TSignal>(BrainSourceFilter.Resolve(source), ct);

    IAsyncEnumerable<BrainEvent<Signal>> On<T1, T2>(CancellationToken ct = default)
        where T1 : Signal
        where T2 : Signal
        => On([typeof(T1), typeof(T2)], null, ct);

    IAsyncEnumerable<BrainEvent<Signal>> On<T1, T2>(object source, CancellationToken ct = default)
        where T1 : Signal
        where T2 : Signal
        => On([typeof(T1), typeof(T2)], BrainSourceFilter.Resolve(source), ct);

    IAsyncEnumerable<BrainEvent<Signal>> On<T1, T2, T3>(CancellationToken ct = default)
        where T1 : Signal
        where T2 : Signal
        where T3 : Signal
        => On([typeof(T1), typeof(T2), typeof(T3)], null, ct);

    IAsyncEnumerable<BrainEvent<Signal>> On<T1, T2, T3>(object source, CancellationToken ct = default)
        where T1 : Signal
        where T2 : Signal
        where T3 : Signal
        => On([typeof(T1), typeof(T2), typeof(T3)], BrainSourceFilter.Resolve(source), ct);

    IAsyncEnumerable<BrainEvent<Signal>> On(Type[] signalTypes, object source, CancellationToken ct = default)
        => On(signalTypes, BrainSourceFilter.Resolve(source), ct);
}

public sealed record BrainEvent<TSignal>(
    long Sequence,
    NeuronId Publisher,
    string TraceId,
    DateTimeOffset Timestamp,
    TSignal Signal) where TSignal : Signal;
