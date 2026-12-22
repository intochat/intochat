using System.Collections.Concurrent;

namespace DigitalBrain.Runtime.Orleans.Persistence;

public sealed class InMemoryBrainPersistenceStore : IBrainPersistenceStore
{
    private readonly ConcurrentDictionary<BrainId, ConcurrentDictionary<NeuronId, PersistedNeuronRecord>> _neurons = new();
    private readonly ConcurrentDictionary<BrainId, ConcurrentDictionary<SynapseId, PersistedSynapseRecord>> _synapses = new();
    private readonly ConcurrentDictionary<(string TopicKey, string SubscriptionId), long> _cursors = new();

    public ValueTask UpsertNeuronAsync(BrainId brainId, PersistedNeuronRecord neuron, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        ArgumentNullException.ThrowIfNull(neuron);
        if (neuron.Id.IsEmpty)
        {
            throw new ArgumentException("PersistedNeuronRecord requires a valid NeuronId.", nameof(neuron));
        }

        var table = _neurons.GetOrAdd(brainId, static _ => new ConcurrentDictionary<NeuronId, PersistedNeuronRecord>());
        table[neuron.Id] = neuron;
        return ValueTask.CompletedTask;
    }

    public ValueTask<bool> DeleteNeuronAsync(BrainId brainId, NeuronId neuronId, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        return ValueTask.FromResult(_neurons.TryGetValue(brainId, out var table) && table.TryRemove(neuronId, out _));
    }

    public ValueTask<IReadOnlyList<PersistedNeuronRecord>> LoadNeuronsAsync(BrainId brainId, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        return ValueTask.FromResult<IReadOnlyList<PersistedNeuronRecord>>(
            _neurons.TryGetValue(brainId, out var table) ? [.. table.Values] : []);
    }

    public ValueTask UpsertSynapseAsync(BrainId brainId, PersistedSynapseRecord record, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        ArgumentNullException.ThrowIfNull(record);
        if (record.Id.IsEmpty)
        {
            throw new ArgumentException("PersistedSynapseRecord requires a valid SynapseId.", nameof(record));
        }

        ArgumentException.ThrowIfNullOrWhiteSpace(record.TypeName);
        var table = _synapses.GetOrAdd(brainId, static _ => new ConcurrentDictionary<SynapseId, PersistedSynapseRecord>());
        table[record.Id] = record;
        return ValueTask.CompletedTask;
    }

    public ValueTask<bool> DeleteSynapseAsync(BrainId brainId, SynapseId synapseId, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        if (synapseId.IsEmpty) { return ValueTask.FromResult(false); }
        return ValueTask.FromResult(_synapses.TryGetValue(brainId, out var table) && table.TryRemove(synapseId, out _));
    }

    public ValueTask<IReadOnlyList<PersistedSynapseRecord>> LoadSynapsesAsync(BrainId brainId, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        return ValueTask.FromResult<IReadOnlyList<PersistedSynapseRecord>>(
            _synapses.TryGetValue(brainId, out var table) ? [.. table.Values] : []);
    }

    public ValueTask CommitStreamCursorAsync(
        string topicKey,
        string subscriptionId,
        long cursor,
        CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        ArgumentException.ThrowIfNullOrWhiteSpace(topicKey);
        ArgumentException.ThrowIfNullOrWhiteSpace(subscriptionId);
        ArgumentOutOfRangeException.ThrowIfNegative(cursor);
        _ = _cursors.AddOrUpdate(
            (topicKey, subscriptionId),
            cursor,
            (_, existing) => cursor > existing ? cursor : existing);
        return ValueTask.CompletedTask;
    }

    public ValueTask<long?> GetStreamCursorAsync(
        string topicKey,
        string subscriptionId,
        CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        ArgumentException.ThrowIfNullOrWhiteSpace(topicKey);
        ArgumentException.ThrowIfNullOrWhiteSpace(subscriptionId);
        return ValueTask.FromResult(_cursors.TryGetValue((topicKey, subscriptionId), out var cursor) ? cursor : (long?)null);
    }
}
