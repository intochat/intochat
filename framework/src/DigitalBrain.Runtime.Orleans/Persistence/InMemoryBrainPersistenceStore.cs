using System.Collections.Concurrent;
using DigitalBrain.Streams;

namespace DigitalBrain.Runtime.Orleans.Persistence;

public sealed class InMemoryBrainPersistenceStore : IBrainPersistenceStore
{
    private readonly ConcurrentDictionary<SignalStreamTopic, TopicWal> _signalWals = new();
    private readonly ConcurrentDictionary<BrainId, BrainSynapseTable> _synapses = new();
    private readonly ConcurrentDictionary<(SignalStreamTopic Topic, string SubscriptionId), long> _cursors = new();

    public ValueTask<long> AppendSignalWalAsync(
        SignalStreamTopic topic,
        ReadOnlyMemory<byte> envelopeUtf8,
        DateTimeOffset occurredAt,
        CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        var wal = _signalWals.GetOrAdd(topic, static _ => new TopicWal());
        return ValueTask.FromResult(wal.Append(envelopeUtf8.ToArray(), occurredAt));
    }

    public ValueTask<IReadOnlyList<SignalWalEntry>> ReadSignalWalAsync(
        SignalStreamTopic topic,
        long afterSequence,
        int maxCount = 512,
        CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxCount);
        if (!_signalWals.TryGetValue(topic, out var wal))
        {
            return ValueTask.FromResult<IReadOnlyList<SignalWalEntry>>([]);
        }

        return ValueTask.FromResult<IReadOnlyList<SignalWalEntry>>(wal.ReadAfter(afterSequence, maxCount));
    }

    public ValueTask UpsertSynapseAsync(BrainId brainId, PersistedSynapseRecord record, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        ArgumentNullException.ThrowIfNull(record);
        var table = _synapses.GetOrAdd(brainId, static _ => new BrainSynapseTable());
        table.Upsert(record);
        return ValueTask.CompletedTask;
    }

    public ValueTask<bool> DeleteSynapseAsync(BrainId brainId, SynapseId synapseId, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        return ValueTask.FromResult(_synapses.TryGetValue(brainId, out var table) && table.Delete(synapseId));
    }

    public ValueTask<IReadOnlyList<PersistedSynapseRecord>> LoadSynapsesAsync(BrainId brainId, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        return ValueTask.FromResult<IReadOnlyList<PersistedSynapseRecord>>(
            _synapses.TryGetValue(brainId, out var table) ? table.LoadAll() : []);
    }

    public ValueTask CommitStreamCursorAsync(
        SignalStreamTopic topic,
        string subscriptionId,
        long cursor,
        CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        ArgumentException.ThrowIfNullOrWhiteSpace(subscriptionId);
        _cursors[(topic, subscriptionId)] = cursor;
        return ValueTask.CompletedTask;
    }

    public ValueTask<long?> GetStreamCursorAsync(
        SignalStreamTopic topic,
        string subscriptionId,
        CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        ArgumentException.ThrowIfNullOrWhiteSpace(subscriptionId);
        return ValueTask.FromResult(_cursors.TryGetValue((topic, subscriptionId), out var cursor) ? cursor : (long?)null);
    }

    private sealed class TopicWal
    {
        private readonly Lock _gate = new();
        private readonly List<SignalWalEntry> _entries = [];
        private long _sequence;

        public long Append(byte[] payload, DateTimeOffset occurredAt)
        {
            lock (_gate)
            {
                _sequence++;
                _entries.Add(new SignalWalEntry(_sequence, payload, occurredAt));
                return _sequence;
            }
        }

        public List<SignalWalEntry> ReadAfter(long afterSequence, int maxCount)
        {
            lock (_gate)
            {
                var start = (int)Math.Clamp(afterSequence, 0, _entries.Count);
                var count = Math.Min(maxCount, _entries.Count - start);
                return count <= 0 ? [] : _entries.GetRange(start, count);
            }
        }
    }

    private sealed class BrainSynapseTable
    {
        private readonly Lock _gate = new();
        private readonly Dictionary<SynapseId, PersistedSynapseRecord> _rows = [];

        public void Upsert(PersistedSynapseRecord record)
        {
            lock (_gate) { _rows[record.SynapseId] = record; }
        }

        public bool Delete(SynapseId synapseId)
        {
            lock (_gate) { return _rows.Remove(synapseId); }
        }

        public IReadOnlyList<PersistedSynapseRecord> LoadAll()
        {
            lock (_gate) { return [.. _rows.Values]; }
        }
    }
}
