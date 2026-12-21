using DigitalBrain.Information;
using DigitalBrain.Plasticity;
using DigitalBrain.Specifications;
using DigitalBrain.Streams;

namespace DigitalBrain;

public sealed record BrainEvent<TSignal>(
    StreamCursor Cursor,
    NeuronId? Publisher,
    CausalTraceId TraceId,
    DateTimeOffset OccurredAt,
    TSignal Signal) where TSignal : Signal;

public interface IBrain : IAsyncDisposable
{
    BrainId Id { get; }

    IInformationStore Information { get; }

    IReadOnlyList<NeuronDescriptor> GetNeurons();

    IReadOnlyList<ISynapse> GetSynapses();

    ValueTask MountAsync(INeuron neuron, CancellationToken ct = default);

    ValueTask UnmountAsync(NeuronId id, CancellationToken ct = default);

    ValueTask ConnectAsync(ISynapse synapse, CancellationToken ct = default);

    ValueTask SetSynapseAsync(ISynapse synapse, CancellationToken ct = default);

    ValueTask DisconnectAsync(SynapseId synapseId, CancellationToken ct = default);

    ValueTask MountPackAsync(
        PackId packId,
        IEnumerable<ISynapse> synapses,
        AuthorityRing maxRing = AuthorityRing.Imported,
        CancellationToken ct = default);

    ValueTask UnmountPackAsync(PackId packId, CancellationToken ct = default);

    IReadOnlyDictionary<SynapseId, float> GetLearnedDeltas(PackId? packId = null);

    ValueTask PublishAsync<TSignal>(TSignal signal, CancellationToken ct = default) where TSignal : Signal;

    ValueTask<TReply> AskAsync<TReply>(
        Signal request,
        StimulusOptions? options = null,
        CancellationToken ct = default) where TReply : Signal;

    IAsyncEnumerable<SignalEnvelope> StimulateAsync(
        Signal stimulus,
        StimulusOptions? options = null,
        CancellationToken ct = default)
        => StimulateAsync([stimulus], options, ct);

    IAsyncEnumerable<SignalEnvelope> StimulateAsync(
        IReadOnlyList<Signal> stimuli,
        StimulusOptions? options = null,
        CancellationToken ct = default);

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

    ValueTask FeedbackAsync(
        CausalTraceId traceId,
        OutcomeValence outcome,
        CancellationToken ct = default);
}
