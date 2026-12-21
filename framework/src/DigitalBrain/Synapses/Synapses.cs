using System.Text.Json.Serialization;
using DigitalBrain.Specifications;

namespace DigitalBrain.Synapses;

public sealed class ExcitatorySynapse : ISynapse
{
    public ExcitatorySynapse(
        SynapseId id,
        INeuronSpecification source,
        INeuronSpecification target,
        float baseWeight,
        ISignalSpecification? signalFilter = null,
        bool isPlastic = true,
        float initialLearnedDelta = 0f)
    {
        if (string.IsNullOrEmpty(id.Value)) { throw new ArgumentException("ExcitatorySynapse requires a valid SynapseId.", nameof(id)); }
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(target);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(baseWeight);

        Id = id;
        Source = source;
        Target = target;
        SignalFilter = signalFilter ?? SignalSpecifications.Any();
        IsPlastic = isPlastic;
        Weight = new SynapseWeight(Math.Clamp(baseWeight, 0.001f, 1f), initialLearnedDelta);
    }

    public SynapseId Id { get; }
    public INeuronSpecification Source { get; }
    public INeuronSpecification Target { get; }
    public ISignalSpecification SignalFilter { get; }
    public SynapseWeight Weight { get; private set; }
    public bool IsPlastic { get; }
    public bool IsExcitatory => true;

    public ValueTask<SynapseConduction> ConductAsync(
        SignalEnvelope stimulus,
        float preSynapticActivation,
        CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        return ValueTask.FromResult(
            SignalFilter.IsSatisfiedBy(stimulus)
                ? SynapseConduction.Conduct(preSynapticActivation * MathF.Max(0f, Weight.EffectiveWeight))
                : SynapseConduction.Silent);
    }

    public SynapseWeight ApplyPlasticity(OutcomeValence outcome, float eligibilityStrength, LearningRate learningRate)
    {
        if (!IsPlastic) { return Weight; }
        var step = learningRate.Value * outcome.Value * eligibilityStrength;
        Weight = Weight.WithAddedDelta(step, minEffective: 0f, maxEffective: 1f);
        return Weight;
    }

    public SynapseSnapshot ToSnapshot()
        => new ExcitatorySynapseSnapshot(Id, Source, Target, SignalFilter, Weight.BaseWeight, Weight.LearnedDelta, IsPlastic);
}

public sealed class InhibitorySynapse : ISynapse
{
    public InhibitorySynapse(
        SynapseId id,
        INeuronSpecification source,
        INeuronSpecification target,
        float negativeBaseWeight,
        ISignalSpecification? signalFilter = null,
        bool isPlastic = true,
        float initialLearnedDelta = 0f)
    {
        if (string.IsNullOrEmpty(id.Value)) { throw new ArgumentException("InhibitorySynapse requires a valid SynapseId.", nameof(id)); }
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(target);

        var clampedNegative = negativeBaseWeight > 0f
            ? -Math.Clamp(negativeBaseWeight, 0.001f, 1f)
            : -MathF.Abs(Math.Clamp(negativeBaseWeight, -1f, -0.001f));

        Id = id;
        Source = source;
        Target = target;
        SignalFilter = signalFilter ?? SignalSpecifications.Any();
        IsPlastic = isPlastic;
        Weight = new SynapseWeight(clampedNegative, initialLearnedDelta);
    }

    public SynapseId Id { get; }
    public INeuronSpecification Source { get; }
    public INeuronSpecification Target { get; }
    public ISignalSpecification SignalFilter { get; }
    public SynapseWeight Weight { get; private set; }
    public bool IsPlastic { get; }
    public bool IsExcitatory => false;

    public ValueTask<SynapseConduction> ConductAsync(
        SignalEnvelope stimulus,
        float preSynapticActivation,
        CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        return ValueTask.FromResult(
            SignalFilter.IsSatisfiedBy(stimulus)
                ? SynapseConduction.Conduct(preSynapticActivation * MathF.Min(0f, Weight.EffectiveWeight))
                : SynapseConduction.Silent);
    }

    public SynapseWeight ApplyPlasticity(OutcomeValence outcome, float eligibilityStrength, LearningRate learningRate)
    {
        if (!IsPlastic) { return Weight; }
        var step = -learningRate.Value * outcome.Value * eligibilityStrength;
        Weight = Weight.WithAddedDelta(step, minEffective: -1f, maxEffective: -0.001f);
        return Weight;
    }

    public SynapseSnapshot ToSnapshot()
        => new InhibitorySynapseSnapshot(Id, Source, Target, SignalFilter, Weight.BaseWeight, Weight.LearnedDelta, IsPlastic);
}

public sealed class VetoSynapse : ISynapse
{
    public VetoSynapse(
        SynapseId id,
        INeuronSpecification source,
        INeuronSpecification target,
        ISignalSpecification violationCondition,
        string vetoReason)
    {
        if (string.IsNullOrEmpty(id.Value)) { throw new ArgumentException("VetoSynapse requires a valid SynapseId.", nameof(id)); }
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(target);
        ArgumentNullException.ThrowIfNull(violationCondition);
        ArgumentException.ThrowIfNullOrWhiteSpace(vetoReason);

        Id = id;
        Source = source;
        Target = target;
        SignalFilter = violationCondition;
        VetoReason = vetoReason;
        Weight = new SynapseWeight(-1f, 0f);
    }

    public SynapseId Id { get; }
    public INeuronSpecification Source { get; }
    public INeuronSpecification Target { get; }
    public ISignalSpecification SignalFilter { get; }
    public string VetoReason { get; }
    public SynapseWeight Weight { get; }
    public bool IsPlastic => false;
    public bool IsExcitatory => false;

    public ValueTask<SynapseConduction> ConductAsync(
        SignalEnvelope stimulus,
        float preSynapticActivation,
        CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        return ValueTask.FromResult(
            SignalFilter.IsSatisfiedBy(stimulus)
                ? SynapseConduction.Veto(VetoReason)
                : SynapseConduction.Silent);
    }

    public SynapseWeight ApplyPlasticity(OutcomeValence outcome, float eligibilityStrength, LearningRate learningRate)
        => Weight;

    public SynapseSnapshot ToSnapshot()
        => new VetoSynapseSnapshot(Id, Source, Target, SignalFilter, VetoReason);
}

[JsonPolymorphic(TypeDiscriminatorPropertyName = "$synapse")]
[JsonDerivedType(typeof(ExcitatorySynapseSnapshot), "excitatory")]
[JsonDerivedType(typeof(InhibitorySynapseSnapshot), "inhibitory")]
[JsonDerivedType(typeof(VetoSynapseSnapshot), "veto")]
public abstract record SynapseSnapshot(
    SynapseId Id,
    INeuronSpecification Source,
    INeuronSpecification Target,
    ISignalSpecification SignalFilter)
{
    public abstract ISynapse Materialize();
}

public sealed record ExcitatorySynapseSnapshot(
    SynapseId Id,
    INeuronSpecification Source,
    INeuronSpecification Target,
    ISignalSpecification SignalFilter,
    float BaseWeight,
    float LearnedDelta = 0f,
    bool IsPlastic = true)
    : SynapseSnapshot(Id, Source, Target, SignalFilter)
{
    public override ISynapse Materialize()
        => new ExcitatorySynapse(Id, Source, Target, BaseWeight, SignalFilter, IsPlastic, LearnedDelta);
}

public sealed record InhibitorySynapseSnapshot(
    SynapseId Id,
    INeuronSpecification Source,
    INeuronSpecification Target,
    ISignalSpecification SignalFilter,
    float NegativeBaseWeight,
    float LearnedDelta = 0f,
    bool IsPlastic = true)
    : SynapseSnapshot(Id, Source, Target, SignalFilter)
{
    public override ISynapse Materialize()
        => new InhibitorySynapse(Id, Source, Target, NegativeBaseWeight, SignalFilter, IsPlastic, LearnedDelta);
}

public sealed record VetoSynapseSnapshot(
    SynapseId Id,
    INeuronSpecification Source,
    INeuronSpecification Target,
    ISignalSpecification ViolationCondition,
    string VetoReason)
    : SynapseSnapshot(Id, Source, Target, ViolationCondition)
{
    public override ISynapse Materialize()
        => new VetoSynapse(Id, Source, Target, ViolationCondition, VetoReason);
}
