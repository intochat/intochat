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

    IReadOnlyList<INeuron> Neurons { get; }

    IReadOnlyCollection<ISynapse> Synapses { get; }

    TContract Get<TContract>() where TContract : class;

    TContract Get<TContract>(NeuronKey key) where TContract : class;

    TContract Get<TContract>(NeuronId id) where TContract : class;

    ValueTask MountAsync(INeuron neuron, CancellationToken ct = default);

    ValueTask UnmountAsync(NeuronId id, CancellationToken ct = default);

    ValueTask ConnectAsync(ISynapse synapse, CancellationToken ct = default);

    ValueTask DisconnectAsync(SynapseId synapseId, CancellationToken ct = default);

    ValueTask PublishAsync<TSignal>(TSignal signal, CancellationToken ct = default) where TSignal : Signal;

    IAsyncEnumerable<SignalEnvelope> StimulateAsync(
        Signal stimulus,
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
