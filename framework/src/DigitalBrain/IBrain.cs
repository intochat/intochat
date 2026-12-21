using DigitalBrain.Information;
using DigitalBrain.Propagation;
using DigitalBrain.Specifications;
using DigitalBrain.Synapses;

namespace DigitalBrain;

public sealed record BrainEvent<TSignal>(
    long Sequence,
    NeuronId Publisher,
    string CorrelationTraceId,
    HybridLogicalTimestamp Timestamp,
    TSignal Signal) where TSignal : Signal;

public interface IBrain : IAsyncDisposable
{
    BrainId Id { get; }

    IContentAddressedStore ContentStore { get; }

    IReadOnlyList<WaveStepDiagnostics> LastWaveDiagnostics { get; }

    TContract Get<TContract>() where TContract : class;

    TContract Get<TContract>(string key) where TContract : class;

    TContract Get<TContract>(NeuronId id) where TContract : class;

    IAsyncEnumerable<BrainEvent<TSignal>> On<TSignal>(
        INeuronSpecification? sourceFilter = null,
        string? durableSubscriptionId = null,
        long? resumeAfterSequence = null,
        CancellationToken ct = default) where TSignal : Signal;

    IAsyncEnumerable<BrainEvent<TSignal>> On<TSignal>(
        NeuronId sourceNeuron,
        string? durableSubscriptionId = null,
        long? resumeAfterSequence = null,
        CancellationToken ct = default) where TSignal : Signal
        => On<TSignal>(NeuronSpecifications.ForNeuron(sourceNeuron), durableSubscriptionId, resumeAfterSequence, ct);

    ValueTask PublishAsync<TSignal>(TSignal signal, CancellationToken ct = default) where TSignal : Signal;

    IAsyncEnumerable<SignalEnvelope> StimulateAsync(
        Signal stimulus,
        StimulusContext? context = null,
        CancellationToken ct = default);

    ValueTask RecordVerificationOutcomeAsync(
        string correlationTraceId,
        OutcomeValence outcome,
        CancellationToken ct = default);

    ValueTask MountNeuronAsync(INeuron neuron, CancellationToken ct = default);

    ValueTask UnmountNeuronAsync(NeuronId id, CancellationToken ct = default);

    ValueTask MountSynapseAsync(ISynapse synapse, CancellationToken ct = default);

    ValueTask MountKnowledgeGraphAsync(
        KnowledgeGraphPackage package,
        AuthorityRing ring = AuthorityRing.Imported,
        CancellationToken ct = default);

    ValueTask UnmountKnowledgeGraphAsync(string knowledgePackId, CancellationToken ct = default);

    ValueTask<KnowledgeGraphPackage> ExportKnowledgeGraphAsync(
        KnowledgeExportQuery? query = null,
        CancellationToken ct = default);

    ValueTask<KnowledgeGraphDeltaPatch> ExportLearnedDeltaPatchAsync(
        string knowledgePackId,
        CancellationToken ct = default);
}
