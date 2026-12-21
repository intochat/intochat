using DigitalBrain.Streams;

namespace DigitalBrain.Runtime.Orleans.Persistence;

public readonly record struct NeuronStateRecord(byte[] Payload, string ETag, DateTimeOffset UpdatedAt);

public readonly record struct SignalWalEntry(long Sequence, byte[] EnvelopeUtf8, DateTimeOffset OccurredAt);

public sealed record PersistedSynapseRecord(
    SynapseId SynapseId,
    PackId? PackId,
    byte[] SynapseUtf8,
    float LearnedDelta,
    DateTimeOffset UpdatedAt);

public interface IBrainPersistenceStore
{
    ValueTask<NeuronStateRecord?> ReadNeuronStateAsync(NeuronId neuronId, CancellationToken ct = default);

    ValueTask<string> UpsertNeuronStateAsync(
        NeuronId neuronId,
        ReadOnlyMemory<byte> payload,
        string? expectedETag,
        CancellationToken ct = default);

    ValueTask<long> AppendSignalWalAsync(
        SignalStreamTopic topic,
        ReadOnlyMemory<byte> envelopeUtf8,
        DateTimeOffset occurredAt,
        CancellationToken ct = default);

    ValueTask<IReadOnlyList<SignalWalEntry>> ReadSignalWalAsync(
        SignalStreamTopic topic,
        long afterSequence,
        int maxCount = 512,
        CancellationToken ct = default);

    ValueTask UpsertSynapseAsync(BrainId brainId, PersistedSynapseRecord record, CancellationToken ct = default);

    ValueTask<bool> DeleteSynapseAsync(BrainId brainId, SynapseId synapseId, CancellationToken ct = default);

    ValueTask<int> DeletePackSynapsesAsync(BrainId brainId, PackId packId, CancellationToken ct = default);

    ValueTask<IReadOnlyList<PersistedSynapseRecord>> LoadSynapsesAsync(BrainId brainId, CancellationToken ct = default);

    ValueTask CommitStreamCursorAsync(
        SignalStreamTopic topic,
        SubscriptionId subscriptionId,
        StreamCursor cursor,
        CancellationToken ct = default);

    ValueTask<StreamCursor?> GetStreamCursorAsync(
        SignalStreamTopic topic,
        SubscriptionId subscriptionId,
        CancellationToken ct = default);
}
