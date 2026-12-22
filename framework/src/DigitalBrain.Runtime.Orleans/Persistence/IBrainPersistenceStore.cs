namespace DigitalBrain.Runtime.Orleans.Persistence;

public sealed record PersistedNeuronRecord(NeuronId Id, float? ThresholdOverride = null);

public sealed record PersistedSynapseRecord(SynapseId Id, string TypeName, byte[] SynapseUtf8);

public interface IBrainPersistenceStore
{
    ValueTask UpsertNeuronAsync(BrainId brainId, PersistedNeuronRecord neuron, CancellationToken ct = default);

    ValueTask<bool> DeleteNeuronAsync(BrainId brainId, NeuronId neuronId, CancellationToken ct = default);

    ValueTask<IReadOnlyList<PersistedNeuronRecord>> LoadNeuronsAsync(BrainId brainId, CancellationToken ct = default);

    ValueTask UpsertSynapseAsync(BrainId brainId, PersistedSynapseRecord record, CancellationToken ct = default);

    ValueTask<bool> DeleteSynapseAsync(BrainId brainId, SynapseId synapseId, CancellationToken ct = default);

    ValueTask<IReadOnlyList<PersistedSynapseRecord>> LoadSynapsesAsync(BrainId brainId, CancellationToken ct = default);

    ValueTask CommitStreamCursorAsync(
        string topicKey,
        string subscriptionId,
        long cursor,
        CancellationToken ct = default);

    ValueTask<long?> GetStreamCursorAsync(
        string topicKey,
        string subscriptionId,
        CancellationToken ct = default);
}
