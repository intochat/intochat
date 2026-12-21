using System.Collections.Concurrent;
using System.Runtime.CompilerServices;
using System.Threading.Channels;
using DigitalBrain.Dgi;

namespace DigitalBrain.Runtime;

public readonly record struct StreamTopicKey(BrainId Brain, string SignalName, string? SourceKey = null)
{
    public override string ToString()
        => string.IsNullOrWhiteSpace(SourceKey)
            ? $"{Brain.Value}:{SignalName}"
            : $"{Brain.Value}:{SignalName}:{SourceKey}";
}

public sealed record SequencedSignalRecord(long Sequence, SignalEnvelope Envelope);

public interface ISignalStreamFabric
{
    ValueTask<long> AppendAsync(StreamTopicKey topic, SignalEnvelope envelope, CancellationToken ct = default);

    IAsyncEnumerable<SequencedSignalRecord> ReadFromCursorAsync(
        StreamTopicKey topic,
        string subscriptionId,
        long? afterSequence = null,
        CancellationToken ct = default);

    ValueTask AcknowledgeCursorAsync(string subscriptionId, long sequence, CancellationToken ct = default);

    ValueTask<long?> GetCommittedCursorAsync(string subscriptionId, CancellationToken ct = default);
}

public interface IBrainPersistenceProvider
{
    ValueTask AppendSignalWalAsync(BrainId brain, long sequence, SignalEnvelope envelope, CancellationToken ct = default);

    ValueTask SaveSynapseTopologyAsync(BrainId brain, PortableSynapseGraph snapshot, CancellationToken ct = default);

    ValueTask<PortableSynapseGraph?> LoadSynapseTopologyAsync(BrainId brain, CancellationToken ct = default);

    ValueTask SaveNeuronStateAsync<TState>(NeuronId neuron, TState state, string? etag = null, CancellationToken ct = default);

    ValueTask<(TState? State, string? Etag)> LoadNeuronStateAsync<TState>(NeuronId neuron, CancellationToken ct = default);
}

public sealed class InMemorySignalStreamFabric : ISignalStreamFabric
{
    private readonly ConcurrentDictionary<StreamTopicKey, TopicLog> _topics = new();
    private readonly ConcurrentDictionary<string, long> _cursors = new(StringComparer.Ordinal);

    public ValueTask<long> AppendAsync(StreamTopicKey topic, SignalEnvelope envelope, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        var log = _topics.GetOrAdd(topic, static _ => new TopicLog());
        var seq = log.Append(envelope);
        return ValueTask.FromResult(seq);
    }

    public async IAsyncEnumerable<SequencedSignalRecord> ReadFromCursorAsync(
        StreamTopicKey topic,
        string subscriptionId,
        long? afterSequence = null,
        [EnumeratorCancellation] CancellationToken ct = default)
    {
        var log = _topics.GetOrAdd(topic, static _ => new TopicLog());
        var startAfter = afterSequence ?? (_cursors.TryGetValue(subscriptionId, out var saved) ? saved : 0L);
        await foreach (var item in log.SubscribeAsync(startAfter, ct))
        {
            _cursors[subscriptionId] = item.Sequence;
            yield return item;
        }
    }

    public ValueTask AcknowledgeCursorAsync(string subscriptionId, long sequence, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        _cursors[subscriptionId] = sequence;
        return ValueTask.CompletedTask;
    }

    public ValueTask<long?> GetCommittedCursorAsync(string subscriptionId, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        return ValueTask.FromResult<long?>(_cursors.TryGetValue(subscriptionId, out var seq) ? seq : null);
    }

    private sealed class TopicLog
    {
        private readonly Lock _gate = new();
        private readonly List<SequencedSignalRecord> _history = [];
        private readonly List<ChannelWriter<SequencedSignalRecord>> _subscribers = [];
        private long _sequence;

        public long Append(SignalEnvelope envelope)
        {
            SequencedSignalRecord record;
            ChannelWriter<SequencedSignalRecord>[] targets;
            lock (_gate)
            {
                record = new SequencedSignalRecord(++_sequence, envelope);
                _history.Add(record);
                targets = [.. _subscribers];
            }

            foreach (var writer in targets) { _ = writer.TryWrite(record); }
            return record.Sequence;
        }

        public async IAsyncEnumerable<SequencedSignalRecord> SubscribeAsync(
            long afterSequence,
            [EnumeratorCancellation] CancellationToken ct)
        {
            var channel = Channel.CreateUnbounded<SequencedSignalRecord>();
            SequencedSignalRecord[] backlog;
            lock (_gate)
            {
                backlog = _history.Where(r => r.Sequence > afterSequence).ToArray();
                _subscribers.Add(channel.Writer);
            }

            try
            {
                var highWater = afterSequence;
                foreach (var item in backlog)
                {
                    highWater = item.Sequence;
                    yield return item;
                }

                await foreach (var live in channel.Reader.ReadAllAsync(ct))
                {
                    if (live.Sequence <= highWater) { continue; }
                    highWater = live.Sequence;
                    yield return live;
                }
            }
            finally
            {
                lock (_gate) { _ = _subscribers.Remove(channel.Writer); }
                _ = channel.Writer.TryComplete();
            }
        }
    }
}
