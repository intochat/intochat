using DigitalBrain.Plasticity;
using DigitalBrain.Specifications;

namespace DigitalBrain.Synapses;

public sealed class WeightedSynapse : ISynapse
{
    private readonly Lock _weightLock = new();
    private SynapseWeight _weight;

    public WeightedSynapse(
        SynapseId id,
        INeuronSpecification source,
        INeuronSpecification target,
        float baseWeight,
        ISignalSpecification? signalFilter = null,
        bool isPlastic = true,
        float initialLearnedDelta = 0f)
    {
        if (string.IsNullOrEmpty(id.Value)) { throw new ArgumentException("WeightedSynapse requires a valid SynapseId.", nameof(id)); }
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(target);
        if (float.IsNaN(baseWeight) || MathF.Abs(baseWeight) < 1e-6f)
        {
            throw new ArgumentOutOfRangeException(nameof(baseWeight), "WeightedSynapse baseWeight must be non-zero in [-1, 1].");
        }

        Id = id;
        Source = source;
        Target = target;
        SignalFilter = signalFilter ?? SignalSpecifications.Any();
        IsPlastic = isPlastic;
        _weight = new SynapseWeight(baseWeight, initialLearnedDelta);
    }

    public SynapseId Id { get; }
    public INeuronSpecification Source { get; }
    public INeuronSpecification Target { get; }
    public ISignalSpecification SignalFilter { get; }
    public bool IsPlastic { get; }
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
                ? SynapseConduction.Conduct(preSynapticActivation * effective)
                : SynapseConduction.Silent);
    }

    public SynapseWeight ApplyPlasticity(OutcomeValence outcome, float eligibility, float learningRate)
    {
        lock (_weightLock)
        {
            if (!IsPlastic) { return _weight; }
            _weight = _weight.WithAddedDelta(learningRate * outcome.Value * eligibility);
            return _weight;
        }
    }

    public SynapseSnapshot ToSnapshot()
    {
        if (!SignalFilter.IsSerializable)
        {
            throw new InvalidOperationException($"Synapse '{Id}' uses a runtime delegate SignalFilter and cannot be serialized.");
        }

        var w = Weight;
        return new WeightedSynapseSnapshot(Id, Source, Target, SignalFilter, w.BaseWeight, w.LearnedDelta, IsPlastic);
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

    public SynapseWeight ApplyPlasticity(OutcomeValence outcome, float eligibility, float learningRate)
        => Weight;

    public SynapseSnapshot ToSnapshot()
    {
        if (!SignalFilter.IsSerializable)
        {
            throw new InvalidOperationException($"VetoSynapse '{Id}' uses a runtime delegate SignalFilter and cannot be serialized.");
        }

        return new VetoSynapseSnapshot(Id, Source, Target, SignalFilter, VetoReason);
    }
}
