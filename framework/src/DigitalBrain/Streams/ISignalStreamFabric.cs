using System.Collections.Concurrent;
using System.Runtime.CompilerServices;
using System.Threading.Channels;
using DigitalBrain.Synapses;

namespace DigitalBrain.Streams;

public readonly record struct SignalStreamTopic(BrainId Brain, SignalTypeId SignalType)
{
    public override string ToString() => $"{Brain.Value}:{SignalType.Value}";
}

public sealed record SequencedSignalEnvelope(StreamCursor Cursor, SignalEnvelope Envelope);

public interface ISignalStreamFabric
{
    ValueTask<StreamCursor> AppendToTopicAsync(SignalStreamTopic topic, SignalEnvelope envelope, CancellationToken ct = default);

    IAsyncEnumerable<SequencedSignalEnvelope> SubscribeFromCursorAsync(
        SignalStreamTopic topic,
        SubscriptionId subscriptionId,
        StreamCursor? resumeAfterCursor = null,
        CancellationToken ct = default);

    ValueTask CommitCursorAsync(SubscriptionId subscriptionId, StreamCursor cursor, CancellationToken ct = default);

    ValueTask<StreamCursor?> GetCommittedCursorAsync(SubscriptionId subscriptionId, CancellationToken ct = default);
}

public interface IBrainPersistenceStore
{
    ValueTask AppendSignalWalAsync(BrainId brain, StreamCursor cursor, SignalEnvelope envelope, CancellationToken ct = default);

    ValueTask SaveKnowledgeTopologyAsync(BrainId brain, KnowledgePack snapshot, CancellationToken ct = default);

    ValueTask<KnowledgePack?> LoadKnowledgeTopologyAsync(BrainId brain, CancellationToken ct = default);

    ValueTask SaveNeuronStateAsync<TState>(
        NeuronId neuron,
        TState state,
        ConcurrencyToken concurrencyToken,
        CancellationToken ct = default);

    ValueTask<(TState? State, ConcurrencyToken? Token)> LoadNeuronStateAsync<TState>(
        NeuronId neuron,
        CancellationToken ct = default);
}

public sealed class InMemoryCursorSignalStreamFabric : ISignalStreamFabric
{
    private readonly ConcurrentDictionary<SignalStreamTopic, TopicPartitionLog> _partitions = new();
    private readonly ConcurrentDictionary<SubscriptionId, StreamCursor> _committedCursors = new();

    public ValueTask<StreamCursor> AppendToTopicAsync(
        SignalStreamTopic topic,
        SignalEnvelope envelope,
        CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        var log = _partitions.GetOrAdd(topic, static _ => new TopicPartitionLog());
        return ValueTask.FromResult(log.Append(envelope));
    }

    public async IAsyncEnumerable<SequencedSignalEnvelope> SubscribeFromCursorAsync(
        SignalStreamTopic topic,
        SubscriptionId subscriptionId,
        StreamCursor? resumeAfterCursor = null,
        [EnumeratorCancellation] CancellationToken ct = default)
    {
        if (string.IsNullOrEmpty(subscriptionId.Value))
        {
            throw new ArgumentException("SubscribeFromCursorAsync requires a valid SubscriptionId.", nameof(subscriptionId));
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

    public ValueTask CommitCursorAsync(SubscriptionId subscriptionId, StreamCursor cursor, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        _committedCursors[subscriptionId] = cursor;
        return ValueTask.CompletedTask;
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
                var cursor = new StreamCursor(++_sequence);
                record = new SequencedSignalEnvelope(cursor, envelope);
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
