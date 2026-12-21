using System.Collections.Concurrent;
using System.Globalization;
using DigitalBrain.Streams;

namespace DigitalBrain.Runtime.Orleans.Persistence;

public sealed class InMemoryBrainPersistenceStore(TimeProvider? timeProvider = null) : IBrainPersistenceStore
{
    private readonly TimeProvider _timeProvider = timeProvider ?? TimeProvider.System;
    private readonly Lock _stateLock = new();
    private readonly Dictionary<NeuronId, NeuronStateRecord> _neuronStates = [];
    private readonly ConcurrentDictionary<SignalStreamTopic, TopicWal> _signalWals = new();
    private readonly ConcurrentDictionary<BrainId, BrainSynapseTable> _synapses = new();
    private readonly ConcurrentDictionary<(SignalStreamTopic Topic, SubscriptionId SubscriptionId), StreamCursor> _cursors = new();
    private long _etagVersion;

    public ValueTask<NeuronStateRecord?> ReadNeuronStateAsync(NeuronId neuronId, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        lock (_stateLock)
        {
            return ValueTask.FromResult(_neuronStates.TryGetValue(neuronId, out var record) ? record : (NeuronStateRecord?)null);
        }
    }

    public ValueTask<string> UpsertNeuronStateAsync(
        NeuronId neuronId,
        ReadOnlyMemory<byte> payload,
        string? expectedETag,
        CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        lock (_stateLock)
        {
            if (_neuronStates.TryGetValue(neuronId, out var existing))
            {
                if (expectedETag is not null && !string.Equals(existing.ETag, expectedETag, StringComparison.Ordinal))
                {
                    throw new InvalidOperationException(
                        $"ETag mismatch for neuron '{neuronId}': expected '{expectedETag}', actual '{existing.ETag}'.");
                }
            }
            else if (expectedETag is not null)
            {
                throw new InvalidOperationException($"ETag mismatch for neuron '{neuronId}': no existing state.");
            }

            var nextETag = Interlocked.Increment(ref _etagVersion).ToString(CultureInfo.InvariantCulture);
            _neuronStates[neuronId] = new NeuronStateRecord(payload.ToArray(), nextETag, _timeProvider.GetUtcNow());
            return ValueTask.FromResult(nextETag);
        }
    }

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

    public ValueTask<int> DeletePackSynapsesAsync(BrainId brainId, PackId packId, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        return ValueTask.FromResult(_synapses.TryGetValue(brainId, out var table) ? table.DeletePack(packId) : 0);
    }

    public ValueTask<IReadOnlyList<PersistedSynapseRecord>> LoadSynapsesAsync(BrainId brainId, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        return ValueTask.FromResult<IReadOnlyList<PersistedSynapseRecord>>(
            _synapses.TryGetValue(brainId, out var table) ? table.LoadAll() : []);
    }

    public ValueTask CommitStreamCursorAsync(
        SignalStreamTopic topic,
        SubscriptionId subscriptionId,
        StreamCursor cursor,
        CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        _cursors[(topic, subscriptionId)] = cursor;
        return ValueTask.CompletedTask;
    }

    public ValueTask<StreamCursor?> GetStreamCursorAsync(
        SignalStreamTopic topic,
        SubscriptionId subscriptionId,
        CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        return ValueTask.FromResult(_cursors.TryGetValue((topic, subscriptionId), out var cursor) ? cursor : (StreamCursor?)null);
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
                var result = new List<SignalWalEntry>();
                foreach (var entry in _entries)
                {
                    if (entry.Sequence <= afterSequence) { continue; }
                    result.Add(entry);
                    if (result.Count >= maxCount) { break; }
                }

                return result;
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

        public int DeletePack(PackId packId)
        {
            lock (_gate)
            {
                var toRemove = new List<SynapseId>();
                foreach (var (id, row) in _rows)
                {
                    if (row.PackId == packId) { toRemove.Add(id); }
                }

                foreach (var id in toRemove) { _ = _rows.Remove(id); }
                return toRemove.Count;
            }
        }

        public IReadOnlyList<PersistedSynapseRecord> LoadAll()
        {
            lock (_gate) { return [.. _rows.Values]; }
        }
    }
}
