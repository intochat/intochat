using DigitalBrain.Information;
using DigitalBrain.Vectors;

namespace DigitalBrain;

public interface INeuronTurnContext
{
    BrainId BrainId { get; }

    NeuronId Self { get; }

    IContentAddressedStore ContentStore { get; }

    TimeProvider Time { get; }

    ValueTask EmitAsync(
        Signal signal,
        ContentSlice? attachedContent = null,
        SemanticVector? meaningVector = null,
        OutcomeValence valence = default,
        CancellationToken ct = default);

    TContract Get<TContract>() where TContract : class;

    TContract Get<TContract>(string key) where TContract : class;

    TContract Get<TContract>(NeuronId id) where TContract : class;
}

public interface INeuron
{
    NeuronId Id { get; }

    IReadOnlyList<CapabilityId> Capabilities { get; }

    SemanticVector? MeaningAnchor => null;

    float ActivationThreshold => 0.25f;

    ValueTask OnActivatedAsync(INeuronTurnContext context, CancellationToken ct = default)
        => ValueTask.CompletedTask;

    ValueTask OnDeactivatedAsync(CancellationToken ct = default)
        => ValueTask.CompletedTask;

    IAsyncEnumerable<Signal> ReactAsync(
        SignalEnvelope stimulus,
        INeuronTurnContext context,
        CancellationToken ct = default);
}

public abstract class NeuronBase(
    NeuronId id,
    IReadOnlyList<CapabilityId>? capabilities = null,
    float activationThreshold = 0.25f,
    SemanticVector? meaningAnchor = null) : INeuron
{
    public NeuronId Id { get; } = id;

    public IReadOnlyList<CapabilityId> Capabilities { get; } = capabilities ?? [];

    public float ActivationThreshold { get; } = activationThreshold;

    public SemanticVector? MeaningAnchor { get; } = meaningAnchor;

    public virtual ValueTask OnActivatedAsync(INeuronTurnContext context, CancellationToken ct = default)
        => ValueTask.CompletedTask;

    public virtual ValueTask OnDeactivatedAsync(CancellationToken ct = default)
        => ValueTask.CompletedTask;

    public abstract IAsyncEnumerable<Signal> ReactAsync(
        SignalEnvelope stimulus,
        INeuronTurnContext context,
        CancellationToken ct = default);
}
