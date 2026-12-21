using System.Collections.Concurrent;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading.Channels;

namespace DigitalBrain.Streams;

[JsonConverter(typeof(SubscriptionIdJsonConverter))]
public readonly record struct SubscriptionId
{
    public SubscriptionId(string value)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(value);
        if (value.Length > 160 || value.Any(char.IsControl))
        {
            throw new ArgumentException("SubscriptionId must be 1-160 printable characters.", nameof(value));
        }

        Value = value;
    }

    public string Value { get; }

    public static SubscriptionId Parse(string text) => new(text);

    public static SubscriptionId NewEphemeral(SignalTypeId signalType)
        => new($"subscription:{signalType.Value}:{Guid.NewGuid():N}");

    public override string ToString() => Value ?? string.Empty;
}

public sealed class SubscriptionIdJsonConverter : JsonConverter<SubscriptionId>
{
    public override SubscriptionId Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
        => new(reader.GetString() ?? throw new JsonException("SubscriptionId cannot be null."));

    public override void Write(Utf8JsonWriter writer, SubscriptionId value, JsonSerializerOptions options)
    {
        ArgumentNullException.ThrowIfNull(writer);
        writer.WriteStringValue(value.ToString());
    }
}

[JsonConverter(typeof(StreamCursorJsonConverter))]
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

    public bool IsAfter(StreamCursor other) => Sequence > other.Sequence;

    public int CompareTo(StreamCursor other) => Sequence.CompareTo(other.Sequence);

    public override string ToString() => Sequence.ToString(CultureInfo.InvariantCulture);
}

public sealed class StreamCursorJsonConverter : JsonConverter<StreamCursor>
{
    public override StreamCursor Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
        => new(reader.GetInt64());

    public override void Write(Utf8JsonWriter writer, StreamCursor value, JsonSerializerOptions options)
    {
        ArgumentNullException.ThrowIfNull(writer);
        writer.WriteNumberValue(value.Sequence);
    }
}

public readonly record struct SignalStreamTopic(BrainId Brain, SignalTypeId SignalType)
{
    public override string ToString() => $"{Brain.Value}:{SignalType.Value}";
}

public sealed record SequencedSignalEnvelope(StreamCursor Cursor, SignalEnvelope Envelope);

public interface ISignalStreamFabric
{
    ValueTask<StreamCursor> AppendAsync(SignalStreamTopic topic, SignalEnvelope envelope, CancellationToken ct = default);

    IAsyncEnumerable<SequencedSignalEnvelope> ReadFromCursorAsync(
        SignalStreamTopic topic,
        SubscriptionId subscriptionId,
        StreamCursor? resumeAfterCursor = null,
        CancellationToken ct = default);

    ValueTask<StreamCursor?> GetCommittedCursorAsync(SubscriptionId subscriptionId, CancellationToken ct = default);
}

public sealed class InMemoryCursorSignalStreamFabric : ISignalStreamFabric
{
    private readonly ConcurrentDictionary<SignalStreamTopic, TopicPartitionLog> _partitions = new();
    private readonly ConcurrentDictionary<SubscriptionId, StreamCursor> _committedCursors = new();

    public ValueTask<StreamCursor> AppendAsync(
        SignalStreamTopic topic,
        SignalEnvelope envelope,
        CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        var log = _partitions.GetOrAdd(topic, static _ => new TopicPartitionLog());
        return ValueTask.FromResult(log.Append(envelope));
    }

    public async IAsyncEnumerable<SequencedSignalEnvelope> ReadFromCursorAsync(
        SignalStreamTopic topic,
        SubscriptionId subscriptionId,
        StreamCursor? resumeAfterCursor = null,
        [EnumeratorCancellation] CancellationToken ct = default)
    {
        if (string.IsNullOrEmpty(subscriptionId.Value))
        {
            throw new ArgumentException("ReadFromCursorAsync requires a valid SubscriptionId.", nameof(subscriptionId));
        }

        var log = _partitions.GetOrAdd(topic, static _ => new TopicPartitionLog());
        var startAfter = resumeAfterCursor
                         ?? (_committedCursors.TryGetValue(subscriptionId, out var committed) ? committed : StreamCursor.Start);

        await foreach (var item in log.ReadFromAsync(startAfter, ct))
        {
            _committedCursors[subscriptionId] = item.Cursor;
            yield return item;
        }
    }

    public ValueTask<StreamCursor?> GetCommittedCursorAsync(SubscriptionId subscriptionId, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        return ValueTask.FromResult<StreamCursor?>(
            _committedCursors.TryGetValue(subscriptionId, out var cursor) ? cursor : null);
    }

    private sealed class TopicPartitionLog
    {
        private readonly Lock _gate = new();
        private readonly List<SequencedSignalEnvelope> _records = [];
        private readonly List<ChannelWriter<SequencedSignalEnvelope>> _liveSubscribers = [];
        private long _sequence;

        public StreamCursor Append(SignalEnvelope envelope)
        {
            SequencedSignalEnvelope record;
            ChannelWriter<SequencedSignalEnvelope>[] subscribers;
            lock (_gate)
            {
                record = new SequencedSignalEnvelope(new StreamCursor(++_sequence), envelope);
                _records.Add(record);
                subscribers = [.. _liveSubscribers];
            }

            foreach (var writer in subscribers) { _ = writer.TryWrite(record); }
            return record.Cursor;
        }

        public async IAsyncEnumerable<SequencedSignalEnvelope> ReadFromAsync(
            StreamCursor afterCursor,
            [EnumeratorCancellation] CancellationToken ct)
        {
            var liveChannel = Channel.CreateUnbounded<SequencedSignalEnvelope>();
            SequencedSignalEnvelope[] replaySlice;
            lock (_gate)
            {
                replaySlice = [.. _records.Where(r => r.Cursor.IsAfter(afterCursor))];
                _liveSubscribers.Add(liveChannel.Writer);
            }

            try
            {
                var watermark = afterCursor;
                foreach (var historical in replaySlice)
                {
                    watermark = historical.Cursor;
                    yield return historical;
                }

                await foreach (var live in liveChannel.Reader.ReadAllAsync(ct))
                {
                    if (!live.Cursor.IsAfter(watermark)) { continue; }
                    watermark = live.Cursor;
                    yield return live;
                }
            }
            finally
            {
                lock (_gate) { _ = _liveSubscribers.Remove(liveChannel.Writer); }
                _ = liveChannel.Writer.TryComplete();
            }
        }
    }
}
