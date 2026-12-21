namespace DigitalBrain.Streams;

public enum StreamBackpressureMode
{
    Wait,
    DropOldest,
    DropNewest,
}

public sealed record InMemorySignalStreamOptions
{
    public static InMemorySignalStreamOptions Default { get; } = new();

    public int MaxRetainedPerTopic { get; init; } = 4096;

    public int SubscriberBufferCapacity { get; init; } = 1024;

    public StreamBackpressureMode BackpressureMode { get; init; } = StreamBackpressureMode.Wait;

    public InMemorySignalStreamOptions Validate()
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(MaxRetainedPerTopic, 1);
        ArgumentOutOfRangeException.ThrowIfLessThan(SubscriberBufferCapacity, 1);
        return this;
    }
}

public readonly record struct SignalStreamTopic(BrainId Brain, string SignalType)
{
    public override string ToString() => $"{Brain.Value}:{SignalType}";
}

public sealed record SequencedSignalEnvelope(long Cursor, SignalEnvelope Envelope);

public interface ISignalStream : IAsyncDisposable
{
    ValueTask<long> AppendAsync(SignalStreamTopic topic, SignalEnvelope envelope, CancellationToken ct = default);

    IAsyncEnumerable<SequencedSignalEnvelope> ReadAsync(
        SignalStreamTopic topic,
        string? durableSubscriptionId = null,
        long? resumeAfterCursor = null,
        CancellationToken ct = default);

    ValueTask CommitCursorAsync(
        SignalStreamTopic topic,
        string subscriptionId,
        long cursor,
        CancellationToken ct = default);

    ValueTask<long?> GetCommittedCursorAsync(
        SignalStreamTopic topic,
        string subscriptionId,
        CancellationToken ct = default);
}
