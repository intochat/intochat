using System.Collections.Concurrent;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text.Json.Serialization;
using System.Threading.Channels;
using DigitalBrain.Configuration;
using DigitalBrain.Serialization;
using Microsoft.Extensions.Options;

namespace DigitalBrain.Streams;

[JsonConverter(typeof(ParsableStringJsonConverter<SubscriptionId>))]
public readonly record struct SubscriptionId : IParsable<SubscriptionId>
{
    public SubscriptionId(string value)
    {
        if (!IsValid(value)) { throw new ArgumentException("SubscriptionId must be 1-160 printable characters.", nameof(value)); }
        Value = value;
    }

    public string Value { get; }

    public static SubscriptionId Parse(string s, IFormatProvider? provider = null)
        => TryParse(s, provider, out var id) ? id : throw new FormatException($"'{s}' is not a valid SubscriptionId.");

    public static bool TryParse([NotNullWhen(true)] string? s, IFormatProvider? provider, out SubscriptionId result)
    {
        result = default;
        if (!IsValid(s)) { return false; }
        result = new SubscriptionId(s);
        return true;
    }

    public static bool IsValid([NotNullWhen(true)] string? value)
        => !string.IsNullOrWhiteSpace(value) && value.Length <= 160 && !value.Any(char.IsControl);

    public override string ToString() => Value ?? string.Empty;
}

public readonly record struct StreamCursor : IComparable<StreamCursor>
{
    public static StreamCursor Start { get; } = new(0L);

    public StreamCursor(long sequence)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(sequence);
        Sequence = sequence;
    }

    public long Sequence { get; }

    public static bool operator <(StreamCursor left, StreamCursor right) => left.Sequence < right.Sequence;
    public static bool operator <=(StreamCursor left, StreamCursor right) => left.Sequence <= right.Sequence;
    public static bool operator >(StreamCursor left, StreamCursor right) => left.Sequence > right.Sequence;
    public static bool operator >=(StreamCursor left, StreamCursor right) => left.Sequence >= right.Sequence;

    public int CompareTo(StreamCursor other) => Sequence.CompareTo(other.Sequence);

    public override string ToString() => Sequence.ToString(CultureInfo.InvariantCulture);
}

public readonly record struct SignalStreamTopic(BrainId Brain, SignalTypeId SignalType)
{
    public override string ToString() => $"{Brain.Value}:{SignalType.Value}";
}

public sealed record SequencedSignalEnvelope(StreamCursor Cursor, SignalEnvelope Envelope);

public interface ISignalStream : IAsyncDisposable
{
    ValueTask<StreamCursor> AppendAsync(SignalStreamTopic topic, SignalEnvelope envelope, CancellationToken ct = default);

    IAsyncEnumerable<SequencedSignalEnvelope> ReadAsync(
        SignalStreamTopic topic,
        SubscriptionId? durableSubscriptionId = null,
        StreamCursor? resumeAfterCursor = null,
        CancellationToken ct = default);

    ValueTask<StreamCursor?> GetCommittedCursorAsync(
        SignalStreamTopic topic,
        SubscriptionId subscriptionId,
        CancellationToken ct = default);
}

public sealed class InMemorySignalStream : ISignalStream
{
    private readonly int _maxRetainedPerTopic;
    private readonly int _subscriberBufferCapacity;
    private readonly BoundedChannelFullMode _fullMode;
    private readonly ConcurrentDictionary<SignalStreamTopic, BoundedTopicPartitionLog> _partitions = new();
    private readonly ConcurrentDictionary<(SignalStreamTopic Topic, SubscriptionId SubscriptionId), StreamCursor> _committedCursors = new();

    public InMemorySignalStream(IOptions<BrainOptions>? options = null)
    {
        var opts = options?.Value ?? new BrainOptions();
        if (options is not null) { opts.EnsureValid(); }
        _maxRetainedPerTopic = opts.Streams.MaxRetainedSignalsPerTopic;
        _subscriberBufferCapacity = opts.Streams.SubscriberBufferCapacity;
        _fullMode = opts.Streams.BackpressureMode == StreamBackpressureMode.DropNewest
            ? BoundedChannelFullMode.DropNewest
            : BoundedChannelFullMode.DropOldest;
    }

    public ValueTask<StreamCursor> AppendAsync(SignalStreamTopic topic, SignalEnvelope envelope, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(envelope);
        ct.ThrowIfCancellationRequested();
        var log = _partitions.GetOrAdd(topic, _ => new BoundedTopicPartitionLog(_maxRetainedPerTopic, _subscriberBufferCapacity, _fullMode));
        return ValueTask.FromResult(log.Append(envelope));
    }

    public async IAsyncEnumerable<SequencedSignalEnvelope> ReadAsync(
        SignalStreamTopic topic,
        SubscriptionId? durableSubscriptionId = null,
        StreamCursor? resumeAfterCursor = null,
        [EnumeratorCancellation] CancellationToken ct = default)
    {
        var log = _partitions.GetOrAdd(topic, _ => new BoundedTopicPartitionLog(_maxRetainedPerTopic, _subscriberBufferCapacity, _fullMode));
        var startAfter = ResolveStartCursor(topic, durableSubscriptionId, resumeAfterCursor);

        await foreach (var item in log.SubscribeFromAsync(startAfter, ct))
        {
            yield return item;
            if (durableSubscriptionId is { } durableId)
            {
                _committedCursors[(topic, durableId)] = item.Cursor;
            }
        }
    }

    public ValueTask<StreamCursor?> GetCommittedCursorAsync(
        SignalStreamTopic topic,
        SubscriptionId subscriptionId,
        CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        return ValueTask.FromResult<StreamCursor?>(
            _committedCursors.TryGetValue((topic, subscriptionId), out var cursor) ? cursor : null);
    }

    public ValueTask DisposeAsync()
    {
        foreach (var partition in _partitions.Values) { partition.CompleteAllSubscribers(); }
        _partitions.Clear();
        return ValueTask.CompletedTask;
    }

    private StreamCursor ResolveStartCursor(SignalStreamTopic topic, SubscriptionId? durableId, StreamCursor? explicitCursor)
    {
        if (explicitCursor is { } cursor) { return cursor; }
        if (durableId is { } id && _committedCursors.TryGetValue((topic, id), out var saved)) { return saved; }
        return StreamCursor.Start;
    }

    private sealed class BoundedTopicPartitionLog(int maxRetained, int subscriberCapacity, BoundedChannelFullMode fullMode)
    {
        private readonly Lock _gate = new();
        private readonly Queue<SequencedSignalEnvelope> _retained = new();
        private readonly List<ChannelWriter<SequencedSignalEnvelope>> _subscribers = [];
        private long _sequence;

        public StreamCursor Append(SignalEnvelope envelope)
        {
            lock (_gate)
            {
                var record = new SequencedSignalEnvelope(new StreamCursor(++_sequence), envelope);
                if (!envelope.IsEphemeral)
                {
                    _retained.Enqueue(record);
                    while (_retained.Count > maxRetained) { _ = _retained.Dequeue(); }
                }

                for (var i = 0; i < _subscribers.Count; i++) { _ = _subscribers[i].TryWrite(record); }
                return record.Cursor;
            }
        }

        public void CompleteAllSubscribers()
        {
            lock (_gate)
            {
                for (var i = 0; i < _subscribers.Count; i++) { _ = _subscribers[i].TryComplete(); }
                _subscribers.Clear();
            }
        }

        public async IAsyncEnumerable<SequencedSignalEnvelope> SubscribeFromAsync(
            StreamCursor afterCursor,
            [EnumeratorCancellation] CancellationToken ct)
        {
            var (channel, replaySlice) = OpenSubscriptionChannel(afterCursor);
            try
            {
                var watermark = afterCursor;
                foreach (var item in replaySlice) { watermark = item.Cursor; yield return item; }
                await foreach (var live in channel.Reader.ReadAllAsync(ct))
                {
                    if (live.Cursor <= watermark) { continue; }
                    watermark = live.Cursor;
                    yield return live;
                }
            }
            finally
            {
                lock (_gate) { _ = _subscribers.Remove(channel.Writer); }
                _ = channel.Writer.TryComplete();
            }
        }

        private (Channel<SequencedSignalEnvelope> Channel, SequencedSignalEnvelope[] Replay) OpenSubscriptionChannel(StreamCursor afterCursor)
        {
            var channel = Channel.CreateBounded<SequencedSignalEnvelope>(new BoundedChannelOptions(subscriberCapacity)
            {
                FullMode = fullMode, SingleReader = true, SingleWriter = false,
            });
            lock (_gate)
            {
                SequencedSignalEnvelope[] replay = [.. _retained.Where(r => r.Cursor > afterCursor)];
                _subscribers.Add(channel.Writer);
                return (channel, replay);
            }
        }
    }
}
