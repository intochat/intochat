using DigitalBrain.Capabilities;
using DigitalBrain.Information;

namespace DigitalBrain.Dgi;

public interface IDgiNeuronContext
{
    BrainId BrainId { get; }

    NeuronId Self { get; }

    IInformationStore Information { get; }

    TimeProvider Time { get; }

    ValueTask EmitAsync(
        Signal signal,
        InformationSpan? information = null,
        ReadOnlyMemory<float> semanticGauge384 = default,
        float valence = 0f,
        CancellationToken ct = default);

    T Get<T>() where T : class;

    T Get<T>(string key) where T : class;

    T Get<T>(NeuronId id) where T : class;
}

public interface IDgiNeuron
{
    NeuronId Id { get; }

    IReadOnlyList<CapabilityId> Capabilities { get; }

    ReadOnlyMemory<float> SemanticAnchor384 => default;

    float ActivationThreshold => 0.22f;

    ValueTask OnActivateAsync(IDgiNeuronContext context, CancellationToken ct = default) => ValueTask.CompletedTask;

    ValueTask OnDeactivateAsync(CancellationToken ct = default) => ValueTask.CompletedTask;

    IAsyncEnumerable<Signal> ReactAsync(
        SignalEnvelope stimulus,
        IDgiNeuronContext context,
        CancellationToken ct = default);
}
