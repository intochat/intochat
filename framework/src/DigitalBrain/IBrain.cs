namespace DigitalBrain;

public sealed record BrainEvent<TSignal>(
    long Cursor,
    NeuronId? Publisher,
    string TraceId,
    DateTimeOffset OccurredAt,
    TSignal Signal) where TSignal : Signal;

public interface IBrain : IAsyncDisposable
{
    BrainId Id { get; }

    IReadOnlyList<NeuronDescriptor> GetNeurons();

    IReadOnlyList<ISynapse> GetSynapses();

    ValueTask MountAsync(INeuron neuron, CancellationToken ct = default);

    ValueTask UnmountAsync(NeuronId id, CancellationToken ct = default);

    ValueTask ConnectAsync(ISynapse synapse, CancellationToken ct = default);

    ValueTask SetSynapseAsync(ISynapse synapse, CancellationToken ct = default);

    ValueTask DisconnectAsync(SynapseId synapseId, CancellationToken ct = default);

    async ValueTask PublishAsync<TSignal>(TSignal signal, CancellationToken ct = default) where TSignal : Signal
    {
        await foreach (var _ in StimulateAsync([signal], ct: ct)) { }
    }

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
        NeuronSelector? sourceFilter = null,
        string? subscriptionId = null,
        long? resumeAfterCursor = null,
        CancellationToken ct = default) where TSignal : Signal;

    IAsyncEnumerable<BrainEvent<TSignal>> On<TSignal>(
        NeuronId sourceNeuron,
        string? subscriptionId = null,
        long? resumeAfterCursor = null,
        CancellationToken ct = default) where TSignal : Signal
        => On<TSignal>(NeuronSelector.For(sourceNeuron), subscriptionId, resumeAfterCursor, ct);

    ValueTask FeedbackAsync(
        string traceId,
        float outcome,
        CancellationToken ct = default);
}
