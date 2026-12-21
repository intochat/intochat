using DigitalBrain.Information;
using DigitalBrain.Specifications;
using DigitalBrain.Synapses;

namespace DigitalBrain;

public readonly record struct SynapseWeight
{
    public SynapseWeight(float baseWeight, float learnedDelta = 0f)
    {
        BaseWeight = Math.Clamp(baseWeight, -1f, 1f);
        LearnedDelta = Math.Clamp(learnedDelta, -1f, 1f);
    }

    public float BaseWeight { get; }

    public float LearnedDelta { get; }

    public float EffectiveWeight => Math.Clamp(BaseWeight + LearnedDelta, -1f, 1f);

    public bool HasLearnedModification => MathF.Abs(LearnedDelta) > 1e-5f;

    public SynapseWeight WithAddedDelta(float additionalDelta, float minEffective, float maxEffective)
    {
        var nextDelta = Math.Clamp(LearnedDelta + additionalDelta, -1f, 1f);
        var clampedEffective = Math.Clamp(BaseWeight + nextDelta, minEffective, maxEffective);
        return new SynapseWeight(BaseWeight, clampedEffective - BaseWeight);
    }
}

public readonly record struct SynapseConductionResult(
    bool DidConduct,
    bool IsHardVeto,
    float PostSynapticCurrent,
    string? VetoReason = null,
    Signal? AdaptedPayload = null,
    ContentSlice? AttachedEvidence = null)
{
    public static SynapseConductionResult Silent => new(false, false, 0f);

    public static SynapseConductionResult Conduct(
        float postSynapticCurrent,
        Signal? adaptedPayload = null,
        ContentSlice? attachedEvidence = null)
        => new(MathF.Abs(postSynapticCurrent) > 1e-6f, false, postSynapticCurrent, null, adaptedPayload, attachedEvidence);

    public static SynapseConductionResult Veto(string reason)
        => new(false, true, -1f, reason);
}

public interface ISignalAdapter
{
    Signal? Adapt(SignalEnvelope stimulus);
}

public sealed class DelegateSignalAdapter(Func<SignalEnvelope, Signal?> transform) : ISignalAdapter
{
    private readonly Func<SignalEnvelope, Signal?> _transform = transform ?? throw new ArgumentNullException(nameof(transform));

    public Signal? Adapt(SignalEnvelope stimulus) => _transform(stimulus);
}

public interface ISynapse
{
    SynapseId Id { get; }

    KnowledgePackId? PackId { get; }

    AuthorityRing Ring { get; }

    INeuronSpecification Source { get; }

    INeuronSpecification Target { get; }

    ISignalSpecification SignalFilter { get; }

    SynapseWeight Weight { get; }

    bool IsPlastic { get; }

    bool IsExcitatory { get; }

    bool IsExportable { get; }

    ContentSlice? SupportingEvidence { get; }

    ValueTask<SynapseConductionResult> ConductAsync(
        SignalEnvelope stimulus,
        float preSynapticActivation,
        CancellationToken ct = default);

    SynapseWeight ApplyPlasticityOutcome(OutcomeValence outcome, float eligibilityStrength, LearningRate learningRate);

    SynapseDescriptor ToDescriptor();
}
