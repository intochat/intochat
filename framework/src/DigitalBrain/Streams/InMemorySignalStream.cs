using System.Collections.Concurrent;
using System.Runtime.CompilerServices;
using System.Threading.Channels;

namespace DigitalBrain.Streams;

public sealed class InMemorySignalStream : ISignalStream
{
    private readonly int _maxRetainedPerTopic;
    private readonly int _subscriberBufferCapacity;
    private readonly BoundedChannelFullMode _fullMode;
    private readonly ConcurrentDictionary<SignalStreamTopic, BoundedTopicPartitionLog> _partitions = new();
    private readonly ConcurrentDictionary<(SignalStreamTopic Topic, string SubscriptionId), long> _committedCursors = new();

    public InMemorySignalStream(InMemorySignalStreamOptions? options = null)
    {
        var opts = (options ?? InMemorySignalStreamOptions.Default).Validate();
        _maxRetainedPerTopic = opts.MaxRetainedPerTopic;
        _subscriberBufferCapacity = opts.SubscriberBufferCapacity;
        _fullMode = opts.BackpressureMode switch
        {
            StreamBackpressureMode.DropOldest => BoundedChannelFullMode.DropOldest,
            StreamBackpressureMode.DropNewest => BoundedChannelFullMode.DropNewest,
            _ => BoundedChannelFullMode.Wait,
        };
    }

    public ValueTask<long> AppendAsync(SignalStreamTopic topic, SignalEnvelope envelope, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(envelope);
        ct.ThrowIfCancellationRequested();
        var log = _partitions.GetOrAdd(topic, _ => new BoundedTopicPartitionLog(_maxRetainedPerTopic, _subscriberBufferCapacity, _fullMode));
        return log.AppendAsync(envelope, ct);
    }

    public async IAsyncEnumerable<SequencedSignalEnvelope> ReadAsync(
        SignalStreamTopic topic,
        string? durableSubscriptionId = null,
        long? resumeAfterCursor = null,
        [EnumeratorCancellation] CancellationToken ct = default)
    {
        var log = _partitions.GetOrAdd(topic, _ => new BoundedTopicPartitionLog(_maxRetainedPerTopic, _subscriberBufferCapacity, _fullMode));
        var startAfter = ResolveStartCursor(topic, durableSubscriptionId, resumeAfterCursor);

        await foreach (var item in log.SubscribeFromAsync(startAfter, ct))
        {
            yield return item;
            if (!string.IsNullOrWhiteSpace(durableSubscriptionId))
            {
                await CommitCursorAsync(topic, durableSubscriptionId, item.Cursor, ct);
            }
        }
    }

    public ValueTask CommitCursorAsync(
        SignalStreamTopic topic,
        string subscriptionId,
        long cursor,
        CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(subscriptionId);
        ArgumentOutOfRangeException.ThrowIfNegative(cursor);
        ct.ThrowIfCancellationRequested();
        _ = _committedCursors.AddOrUpdate(
            (topic, subscriptionId),
            cursor,
            (_, existing) => cursor > existing ? cursor : existing);
        return ValueTask.CompletedTask;
    }

    public ValueTask<long?> GetCommittedCursorAsync(
        SignalStreamTopic topic,
        string subscriptionId,
        CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(subscriptionId);
        ct.ThrowIfCancellationRequested();
        return ValueTask.FromResult<long?>(
            _committedCursors.TryGetValue((topic, subscriptionId), out var cursor) ? cursor : null);
    }

    public ValueTask DisposeAsync()
    {
        foreach (var partition in _partitions.Values) { partition.CompleteAllSubscribers(); }
        _partitions.Clear();
        return ValueTask.CompletedTask;
    }

    private long ResolveStartCursor(SignalStreamTopic topic, string? durableId, long? explicitCursor)
    {
        if (explicitCursor is { } cursor)
        {
            ArgumentOutOfRangeException.ThrowIfNegative(cursor, nameof(explicitCursor));
            return cursor;
        }

        if (!string.IsNullOrWhiteSpace(durableId) && _committedCursors.TryGetValue((topic, durableId), out var saved))
        {
            return saved;
        }

        return 0L;
    }

    private sealed class BoundedTopicPartitionLog(int maxRetained, int subscriberCapacity, BoundedChannelFullMode fullMode)
    {
        private readonly Lock _gate = new();
        private readonly Queue<SequencedSignalEnvelope> _retained = new();
        private readonly List<ChannelWriter<SequencedSignalEnvelope>> _subscribers = [];
        private long _sequence;

        public async ValueTask<long> AppendAsync(SignalEnvelope envelope, CancellationToken ct)
        {
            SequencedSignalEnvelope record;
            ChannelWriter<SequencedSignalEnvelope>[] writers;
            lock (_gate)
            {
                record = new SequencedSignalEnvelope(++_sequence, envelope);
                _retained.Enqueue(record);
                while (_retained.Count > maxRetained) { _ = _retained.Dequeue(); }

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
            long afterCursor,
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
            List<ChannelWriter<SequencedSignalEnvelope>>? pending = null;
            for (var i = 0; i < writers.Length; i++)
            {
                var writer = writers[i];
                if (writer.TryWrite(record) || fullMode != BoundedChannelFullMode.Wait) { continue; }
                pending ??= [];
                pending.Add(writer);
            }

            if (pending is null) { return; }
            if (pending.Count == 1)
            {
                await WriteSubscriberAsync(pending[0], record, ct);
                return;
            }

            var tasks = new Task[pending.Count];
            for (var i = 0; i < pending.Count; i++) { tasks[i] = WriteSubscriberAsync(pending[i], record, ct); }
            await Task.WhenAll(tasks);
        }

        private static async Task WriteSubscriberAsync(
            ChannelWriter<SequencedSignalEnvelope> writer,
            SequencedSignalEnvelope record,
            CancellationToken ct)
        {
            try { await writer.WriteAsync(record, ct); }
            catch (ChannelClosedException) { return; }
        }

        private (Channel<SequencedSignalEnvelope> Channel, SequencedSignalEnvelope[] Replay) OpenSubscriptionChannel(long afterCursor)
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
