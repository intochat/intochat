using DigitalBrain.Streams;

namespace DigitalBrain.Runtime.Orleans.Persistence;

public sealed record PersistedSynapseRecord(string SynapseId, byte[] SynapseUtf8);

public interface IBrainPersistenceStore
{
    ValueTask UpsertNeuronAsync(BrainId brainId, NeuronDescriptor neuron, CancellationToken ct = default);

    ValueTask<bool> DeleteNeuronAsync(BrainId brainId, NeuronId neuronId, CancellationToken ct = default);

    ValueTask<IReadOnlyList<NeuronDescriptor>> LoadNeuronsAsync(BrainId brainId, CancellationToken ct = default);

    ValueTask UpsertSynapseAsync(BrainId brainId, PersistedSynapseRecord record, CancellationToken ct = default);

    ValueTask<bool> DeleteSynapseAsync(BrainId brainId, string synapseId, CancellationToken ct = default);

    ValueTask<IReadOnlyList<PersistedSynapseRecord>> LoadSynapsesAsync(BrainId brainId, CancellationToken ct = default);

    ValueTask CommitStreamCursorAsync(
        SignalStreamTopic topic,
        string subscriptionId,
        long cursor,
        CancellationToken ct = default);

    ValueTask<long?> GetStreamCursorAsync(
        SignalStreamTopic topic,
        string subscriptionId,
        CancellationToken ct = default);
}
