using System.Collections.Concurrent;
using System.Runtime.CompilerServices;
using System.Threading.Channels;
using DigitalBrain.Synapses;

namespace DigitalBrain.Streams;

public readonly record struct SignalStreamTopic(BrainId Brain, string SignalTypeName)
{
    public override string ToString() => $"{Brain.Value}:{SignalTypeName}";
}

public sealed record SequencedSignalEnvelope(long Sequence, SignalEnvelope Envelope);

public interface ISignalStreamFabric
{
    ValueTask<long> AppendToTopicAsync(SignalStreamTopic topic, SignalEnvelope envelope, CancellationToken ct = default);

    IAsyncEnumerable<SequencedSignalEnvelope> SubscribeFromCursorAsync(
        SignalStreamTopic topic,
        string durableSubscriptionId,
        long? resumeAfterSequence = null,
        CancellationToken ct = default);

    ValueTask CommitCursorAsync(string durableSubscriptionId, long sequence, CancellationToken ct = default);

    ValueTask<long?> GetCommittedCursorAsync(string durableSubscriptionId, CancellationToken ct = default);
}

public interface IBrainPersistenceStore
{
    ValueTask AppendSignalWalAsync(BrainId brain, long sequence, SignalEnvelope envelope, CancellationToken ct = default);

    ValueTask SaveKnowledgeTopologyAsync(BrainId brain, KnowledgeGraphPackage snapshot, CancellationToken ct = default);

    ValueTask<KnowledgeGraphPackage?> LoadKnowledgeTopologyAsync(BrainId brain, CancellationToken ct = default);

    ValueTask SaveNeuronStateAsync<TState>(NeuronId neuron, TState state, string? etag = null, CancellationToken ct = default);

    ValueTask<(TState? State, string? Etag)> LoadNeuronStateAsync<TState>(NeuronId neuron, CancellationToken ct = default);
}

public sealed class InMemoryCursorSignalStreamFabric : ISignalStreamFabric
{
    private readonly ConcurrentDictionary<SignalStreamTopic, TopicPartitionLog> _partitions = new();
    private readonly ConcurrentDictionary<string, long> _committedCursors = new(StringComparer.Ordinal);

    public ValueTask<long> AppendToTopicAsync(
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
        string durableSubscriptionId,
        long? resumeAfterSequence = null,
        [EnumeratorCancellation] CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(durableSubscriptionId);
        var log = _partitions.GetOrAdd(topic, static _ => new TopicPartitionLog());
        var startAfter = resumeAfterSequence
                         ?? (_committedCursors.TryGetValue(durableSubscriptionId, out var committed) ? committed : 0L);

        await foreach (var item in log.ReadFromAsync(startAfter, ct))
        {
            _committedCursors[durableSubscriptionId] = item.Sequence;
            yield return item;
        }
    }

    public ValueTask CommitCursorAsync(string durableSubscriptionId, long sequence, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        _committedCursors[durableSubscriptionId] = sequence;
        return ValueTask.CompletedTask;
    }

    public ValueTask<long?> GetCommittedCursorAsync(string durableSubscriptionId, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        return ValueTask.FromResult<long?>(
            _committedCursors.TryGetValue(durableSubscriptionId, out var seq) ? seq : null);
    }

    private sealed class TopicPartitionLog
    {
        private readonly Lock _gate = new();
        private readonly List<SequencedSignalEnvelope> _records = [];
        private readonly List<ChannelWriter<SequencedSignalEnvelope>> _liveSubscribers = [];
        private long _sequence;

        public long Append(SignalEnvelope envelope)
        {
            SequencedSignalEnvelope record;
            ChannelWriter<SequencedSignalEnvelope>[] subscribers;
            lock (_gate)
            {
                record = new SequencedSignalEnvelope(++_sequence, envelope);
                _records.Add(record);
                subscribers = [.. _liveSubscribers];
            }

            foreach (var writer in subscribers) { _ = writer.TryWrite(record); }
            return record.Sequence;
        }

        public async IAsyncEnumerable<SequencedSignalEnvelope> ReadFromAsync(
            long afterSequence,
            [EnumeratorCancellation] CancellationToken ct)
        {
            var liveChannel = Channel.CreateUnbounded<SequencedSignalEnvelope>();
            SequencedSignalEnvelope[] replaySlice;
            lock (_gate)
            {
                replaySlice = [.. _records.Where(r => r.Sequence > afterSequence)];
                _liveSubscribers.Add(liveChannel.Writer);
            }

            try
            {
                var watermark = afterSequence;
                foreach (var historical in replaySlice)
                {
                    watermark = historical.Sequence;
                    yield return historical;
                }

                await foreach (var live in liveChannel.Reader.ReadAllAsync(ct))
                {
                    if (live.Sequence <= watermark) { continue; }
                    watermark = live.Sequence;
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
