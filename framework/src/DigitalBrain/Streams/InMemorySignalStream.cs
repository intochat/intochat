using System.Collections.Concurrent;
using System.Runtime.CompilerServices;
using System.Threading.Channels;
using DigitalBrain.Configuration;

namespace DigitalBrain.Streams;

public sealed class InMemorySignalStream : ISignalStream
{
    private readonly int _maxRetainedPerTopic;
    private readonly int _subscriberBufferCapacity;
    private readonly BoundedChannelFullMode _fullMode;
    private readonly ConcurrentDictionary<SignalStreamTopic, BoundedTopicPartitionLog> _partitions = new();
    private readonly ConcurrentDictionary<(SignalStreamTopic Topic, SubscriptionId SubscriptionId), StreamCursor> _committedCursors = new();

    public InMemorySignalStream(BrainStreamConfig? config = null)
    {
        var cfg = config ?? new BrainStreamConfig();
        cfg.EnsureValid();
        _maxRetainedPerTopic = cfg.MaxRetainedSignalsPerTopic;
        _subscriberBufferCapacity = cfg.SubscriberBufferCapacity;
        _fullMode = cfg.BackpressureMode switch
        {
            StreamBackpressureMode.DropOldest => BoundedChannelFullMode.DropOldest,
            StreamBackpressureMode.DropNewest => BoundedChannelFullMode.DropNewest,
            _ => BoundedChannelFullMode.Wait,
        };
    }

    public ValueTask<StreamCursor> AppendAsync(SignalStreamTopic topic, SignalEnvelope envelope, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(envelope);
        ct.ThrowIfCancellationRequested();
        var log = _partitions.GetOrAdd(topic, _ => new BoundedTopicPartitionLog(_maxRetainedPerTopic, _subscriberBufferCapacity, _fullMode));
        return log.AppendAsync(envelope, ct);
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
                await CommitCursorAsync(topic, durableId, item.Cursor, ct);
            }
        }
    }

    public ValueTask CommitCursorAsync(
        SignalStreamTopic topic,
        SubscriptionId subscriptionId,
        StreamCursor cursor,
        CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        _ = _committedCursors.AddOrUpdate(
            (topic, subscriptionId),
            cursor,
            (_, existing) => cursor > existing ? cursor : existing);
        return ValueTask.CompletedTask;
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

        public async ValueTask<StreamCursor> AppendAsync(SignalEnvelope envelope, CancellationToken ct)
        {
            SequencedSignalEnvelope record;
            ChannelWriter<SequencedSignalEnvelope>[] writers;
            lock (_gate)
            {
                record = new SequencedSignalEnvelope(new StreamCursor(++_sequence), envelope);
                if (!envelope.IsEphemeral)
                {
                    _retained.Enqueue(record);
                    while (_retained.Count > maxRetained) { _ = _retained.Dequeue(); }
                }

                writers = _subscribers.Count == 0 ? [] : [.. _subscribers];
            }

            await DeliverToSubscribersAsync(writers, record, ct);
            return record.Cursor;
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

        private async ValueTask DeliverToSubscribersAsync(
            ChannelWriter<SequencedSignalEnvelope>[] writers,
            SequencedSignalEnvelope record,
            CancellationToken ct)
        {
            for (var i = 0; i < writers.Length; i++)
            {
                var writer = writers[i];
                if (writer.TryWrite(record) || fullMode != BoundedChannelFullMode.Wait) { continue; }
                try { await writer.WriteAsync(record, ct); }
                catch (ChannelClosedException) { continue; }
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
