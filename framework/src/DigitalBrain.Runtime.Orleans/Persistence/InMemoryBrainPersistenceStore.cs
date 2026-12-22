using System.Collections.Concurrent;
using DigitalBrain.Streams;

namespace DigitalBrain.Runtime.Orleans.Persistence;

public sealed class InMemoryBrainPersistenceStore : IBrainPersistenceStore
{
    private readonly ConcurrentDictionary<BrainId, ConcurrentDictionary<NeuronId, NeuronDescriptor>> _neurons = new();
    private readonly ConcurrentDictionary<BrainId, ConcurrentDictionary<string, PersistedSynapseRecord>> _synapses = new();
    private readonly ConcurrentDictionary<(SignalStreamTopic Topic, string SubscriptionId), long> _cursors = new();

    public ValueTask UpsertNeuronAsync(BrainId brainId, NeuronDescriptor neuron, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        if (neuron.Id.IsEmpty)
        {
            throw new ArgumentException("NeuronDescriptor requires a valid NeuronId.", nameof(neuron));
        }

        var table = _neurons.GetOrAdd(brainId, static _ => new ConcurrentDictionary<NeuronId, NeuronDescriptor>());
        table[neuron.Id] = neuron;
        return ValueTask.CompletedTask;
    }

    public ValueTask<bool> DeleteNeuronAsync(BrainId brainId, NeuronId neuronId, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        return ValueTask.FromResult(_neurons.TryGetValue(brainId, out var table) && table.TryRemove(neuronId, out _));
    }

    public ValueTask<IReadOnlyList<NeuronDescriptor>> LoadNeuronsAsync(BrainId brainId, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        return ValueTask.FromResult<IReadOnlyList<NeuronDescriptor>>(
            _neurons.TryGetValue(brainId, out var table) ? [.. table.Values] : []);
    }

    public ValueTask UpsertSynapseAsync(BrainId brainId, PersistedSynapseRecord record, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        ArgumentNullException.ThrowIfNull(record);
        ArgumentException.ThrowIfNullOrWhiteSpace(record.SynapseId);
        var table = _synapses.GetOrAdd(
            brainId,
            static _ => new ConcurrentDictionary<string, PersistedSynapseRecord>(StringComparer.Ordinal));
        table[record.SynapseId] = record;
        return ValueTask.CompletedTask;
    }

    public ValueTask<bool> DeleteSynapseAsync(BrainId brainId, string synapseId, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        if (string.IsNullOrEmpty(synapseId)) { return ValueTask.FromResult(false); }
        return ValueTask.FromResult(_synapses.TryGetValue(brainId, out var table) && table.TryRemove(synapseId, out _));
    }

    public ValueTask<IReadOnlyList<PersistedSynapseRecord>> LoadSynapsesAsync(BrainId brainId, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        return ValueTask.FromResult<IReadOnlyList<PersistedSynapseRecord>>(
            _synapses.TryGetValue(brainId, out var table) ? [.. table.Values] : []);
    }

    public ValueTask CommitStreamCursorAsync(
        SignalStreamTopic topic,
        string subscriptionId,
        long cursor,
        CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        ArgumentException.ThrowIfNullOrWhiteSpace(subscriptionId);
        ArgumentOutOfRangeException.ThrowIfNegative(cursor);
        _ = _cursors.AddOrUpdate(
            (topic, subscriptionId),
            cursor,
            (_, existing) => cursor > existing ? cursor : existing);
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
}
