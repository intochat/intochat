using DigitalBrain.Information;
using DigitalBrain.Specifications;
using DigitalBrain.Synapses;

namespace DigitalBrain;

public sealed record BrainEvent<TSignal>(
    StreamCursor Cursor,
    NeuronId Publisher,
    CausalTraceId TraceId,
    HybridLogicalTimestamp Timestamp,
    TSignal Signal) where TSignal : Signal;

public interface IBrain : IAsyncDisposable
{
    BrainId Id { get; }

    IContentAddressedStore ContentStore { get; }

    TContract Get<TContract>() where TContract : class;

    TContract Get<TContract>(NeuronKey key) where TContract : class;

    TContract Get<TContract>(NeuronId id) where TContract : class;

    IAsyncEnumerable<BrainEvent<TSignal>> On<TSignal>(
        INeuronSpecification? sourceFilter = null,
        SubscriptionId? subscriptionId = null,
        StreamCursor? resumeAfterCursor = null,
        CancellationToken ct = default) where TSignal : Signal;

    IAsyncEnumerable<BrainEvent<TSignal>> On<TSignal>(
        NeuronId sourceNeuron,
        SubscriptionId? subscriptionId = null,
        StreamCursor? resumeAfterCursor = null,
        CancellationToken ct = default) where TSignal : Signal
        => On<TSignal>(NeuronSpecifications.ForNeuron(sourceNeuron), subscriptionId, resumeAfterCursor, ct);

    ValueTask PublishAsync<TSignal>(TSignal signal, CancellationToken ct = default) where TSignal : Signal;

    IAsyncEnumerable<SignalEnvelope> StimulateAsync(
        Signal stimulus,
        StimulusContext? context = null,
        CancellationToken ct = default);

    ValueTask RecordVerificationOutcomeAsync(
        CausalTraceId traceId,
        OutcomeValence outcome,
        CancellationToken ct = default);

    ValueTask MountNeuronAsync(INeuron neuron, CancellationToken ct = default);

    ValueTask UnmountNeuronAsync(NeuronId id, CancellationToken ct = default);

    ValueTask MountSynapseAsync(ISynapse synapse, CancellationToken ct = default);

    ValueTask MountKnowledgePackAsync(
        KnowledgePack pack,
        AuthorityRing ring = AuthorityRing.Imported,
        CancellationToken ct = default);

    ValueTask UnmountKnowledgePackAsync(KnowledgePackId packId, CancellationToken ct = default);

    ValueTask<KnowledgePack> ExportKnowledgePackAsync(
        KnowledgeExportQuery? query = null,
        CancellationToken ct = default);

    ValueTask<KnowledgePackDelta> ExportLearnedDeltaPatchAsync(
        KnowledgePackId packId,
        CancellationToken ct = default);
}
