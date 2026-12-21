using DigitalBrain.Information;

namespace DigitalBrain.Dgi;

public sealed record ReactiveSubscriptionOptions(
    string? SubscriptionId = null,
    long? ResumeAfterSequence = null,
    NeuronSelector? SourceSelector = null);

public sealed record WaveVetoDiagnostic(
    string SynapseId,
    AuthorityRing Ring,
    NeuronId TargetNeuron,
    string Reason);

public sealed record WaveStepSnapshot(
    int Depth,
    IReadOnlyDictionary<NeuronId, float> Activations,
    IReadOnlyList<NeuronId> WokenFrontier,
    IReadOnlyList<WaveVetoDiagnostic> Vetoes);

public interface IDgiBrain : IBrain, IAsyncDisposable
{
    IInformationStore Information { get; }

    IReadOnlyList<WaveStepSnapshot> LastWaveTrace { get; }

    ValueTask MountNeuronAsync(IDgiNeuron neuron, CancellationToken ct = default);

    ValueTask UnmountNeuronAsync(NeuronId id, CancellationToken ct = default);

    ValueTask MountSynapseAsync(IDgiSynapse synapse, CancellationToken ct = default);

    ValueTask MountSynapsesAsync(
        PortableSynapseGraph graph,
        AuthorityRing ring = AuthorityRing.ImportedPack,
        CancellationToken ct = default);

    ValueTask UnmountSynapsesAsync(string packId, CancellationToken ct = default);

    ValueTask<PortableSynapseGraph> ExportSynapsesAsync(
        SynapseExportQuery? query = null,
        CancellationToken ct = default);

    ValueTask<SynapseDeltaPatch> ExportDeltaPatchAsync(string packId, CancellationToken ct = default);

    IAsyncEnumerable<BrainEvent<TSignal>> SubscribeAsync<TSignal>(
        ReactiveSubscriptionOptions? options = null,
        CancellationToken ct = default) where TSignal : Signal;

    IAsyncEnumerable<SignalEnvelope> StimulateAsync(
        Signal stimulus,
        StimulusOptions? options = null,
        CancellationToken ct = default);

    ValueTask RecordOutcomeValenceAsync(
        string traceId,
        float valence,
        CancellationToken ct = default);
}
