using DigitalBrain.Plasticity;
using DigitalBrain.Specifications;

namespace DigitalBrain.Synapses;

public sealed class ExcitatorySynapse : ISynapse
{
    private readonly Lock _weightLock = new();
    private SynapseWeight _weight;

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
        _weight = new SynapseWeight(Math.Clamp(baseWeight, 0.001f, 1f), initialLearnedDelta);
    }

    public SynapseId Id { get; }
    public INeuronSpecification Source { get; }
    public INeuronSpecification Target { get; }
    public ISignalSpecification SignalFilter { get; }
    public bool IsPlastic { get; }
    public bool IsExcitatory => true;
    public bool CanSnapshot => SignalFilter.IsSerializable;

    public SynapseWeight Weight
    {
        get { lock (_weightLock) { return _weight; } }
    }

    public ValueTask<SynapseConduction> ConductAsync(
        SignalEnvelope stimulus,
        float preSynapticActivation,
        CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        var effective = Weight.EffectiveWeight;
        return ValueTask.FromResult(
            SignalFilter.IsSatisfiedBy(stimulus)
                ? SynapseConduction.Conduct(preSynapticActivation * MathF.Max(0f, effective))
                : SynapseConduction.Silent);
    }

    public SynapseWeight ApplyPlasticity(OutcomeValence outcome, float eligibilityStrength, LearningRate learningRate)
    {
        lock (_weightLock)
        {
            if (!IsPlastic) { return _weight; }
            var step = learningRate.Value * outcome.Value * eligibilityStrength;
            _weight = _weight.WithAddedDelta(step, minEffective: 0f, maxEffective: 1f);
            return _weight;
        }
    }

    public SynapseSnapshot ToSnapshot()
    {
        if (!SignalFilter.IsSerializable)
        {
            throw new InvalidOperationException($"Synapse '{Id}' uses a runtime delegate SignalFilter and cannot be serialized to a SynapseSnapshot.");
        }

        var w = Weight;
        return new ExcitatorySynapseSnapshot(Id, Source, Target, SignalFilter, w.BaseWeight, w.LearnedDelta, IsPlastic);
    }
}

public sealed class InhibitorySynapse : ISynapse
{
    private readonly Lock _weightLock = new();
    private SynapseWeight _weight;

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
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(negativeBaseWeight, 0f);

        Id = id;
        Source = source;
        Target = target;
        SignalFilter = signalFilter ?? SignalSpecifications.Any();
        IsPlastic = isPlastic;
        _weight = new SynapseWeight(Math.Clamp(negativeBaseWeight, -1f, -0.001f), initialLearnedDelta);
    }

    public SynapseId Id { get; }
    public INeuronSpecification Source { get; }
    public INeuronSpecification Target { get; }
    public ISignalSpecification SignalFilter { get; }
    public bool IsPlastic { get; }
    public bool IsExcitatory => false;
    public bool CanSnapshot => SignalFilter.IsSerializable;

    public SynapseWeight Weight
    {
        get { lock (_weightLock) { return _weight; } }
    }

    public ValueTask<SynapseConduction> ConductAsync(
        SignalEnvelope stimulus,
        float preSynapticActivation,
        CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        var effective = Weight.EffectiveWeight;
        return ValueTask.FromResult(
            SignalFilter.IsSatisfiedBy(stimulus)
                ? SynapseConduction.Conduct(preSynapticActivation * MathF.Min(0f, effective))
                : SynapseConduction.Silent);
    }

    public SynapseWeight ApplyPlasticity(OutcomeValence outcome, float eligibilityStrength, LearningRate learningRate)
    {
        lock (_weightLock)
        {
            if (!IsPlastic) { return _weight; }
            var step = -learningRate.Value * outcome.Value * eligibilityStrength;
            _weight = _weight.WithAddedDelta(step, minEffective: -1f, maxEffective: 0f);
            return _weight;
        }
    }

    public SynapseSnapshot ToSnapshot()
    {
        if (!SignalFilter.IsSerializable)
        {
            throw new InvalidOperationException($"Synapse '{Id}' uses a runtime delegate SignalFilter and cannot be serialized to a SynapseSnapshot.");
        }

        var w = Weight;
        return new InhibitorySynapseSnapshot(Id, Source, Target, SignalFilter, w.BaseWeight, w.LearnedDelta, IsPlastic);
    }
}

public sealed class VetoSynapse : ISynapse
{
    public VetoSynapse(
        SynapseId id,
        INeuronSpecification source,
        INeuronSpecification target,
        ISignalSpecification signalFilter,
        string vetoReason)
    {
        if (string.IsNullOrEmpty(id.Value)) { throw new ArgumentException("VetoSynapse requires a valid SynapseId.", nameof(id)); }
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(target);
        ArgumentNullException.ThrowIfNull(signalFilter);
        ArgumentException.ThrowIfNullOrWhiteSpace(vetoReason);

        Id = id;
        Source = source;
        Target = target;
        SignalFilter = signalFilter;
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
    public bool CanSnapshot => SignalFilter.IsSerializable;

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
    {
        if (!SignalFilter.IsSerializable)
        {
            throw new InvalidOperationException($"VetoSynapse '{Id}' uses a runtime delegate SignalFilter and cannot be serialized to a SynapseSnapshot.");
        }

        return new VetoSynapseSnapshot(Id, Source, Target, SignalFilter, VetoReason);
    }
}
