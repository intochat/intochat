using System.Text.Json.Serialization;
using DigitalBrain.Plasticity;
using DigitalBrain.Specifications;

namespace DigitalBrain.Synapses;

public sealed class WeightedSynapse : ISynapse
{
    private readonly Lock _weightLock = new();
    private SynapseWeight _weight;

    [JsonConstructor]
    public WeightedSynapse(
        SynapseId id,
        INeuronSpecification source,
        INeuronSpecification target,
        ISignalSpecification signalFilter,
        SynapseWeight weight,
        bool isPlastic = true)
    {
        if (string.IsNullOrEmpty(id.Value)) { throw new ArgumentException("WeightedSynapse requires a valid SynapseId.", nameof(id)); }
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(target);
        ArgumentNullException.ThrowIfNull(signalFilter);
        if (MathF.Abs(weight.BaseWeight) < 1e-6f)
        {
            throw new ArgumentOutOfRangeException(nameof(weight), "WeightedSynapse BaseWeight must be non-zero in [-1, 1].");
        }

        Id = id;
        Source = source;
        Target = target;
        SignalFilter = signalFilter;
        IsPlastic = isPlastic;
        _weight = weight;
    }

    public WeightedSynapse(
        SynapseId id,
        INeuronSpecification source,
        INeuronSpecification target,
        float baseWeight,
        ISignalSpecification? signalFilter = null,
        bool isPlastic = true,
        float initialLearnedDelta = 0f)
        : this(id, source, target, signalFilter ?? SignalSpecifications.Any(), new SynapseWeight(baseWeight, initialLearnedDelta), isPlastic)
    {
    }

    public SynapseId Id { get; }

    public INeuronSpecification Source { get; }

    public INeuronSpecification Target { get; }

    public ISignalSpecification SignalFilter { get; }

    public bool IsPlastic { get; }

    public SynapseWeight Weight
    {
        get { lock (_weightLock) { return _weight; } }
    }

    public SynapseConduction Conduct(SignalEnvelope stimulus, float sourceActivation)
    {
        return SignalFilter.IsSatisfiedBy(stimulus)
            ? SynapseConduction.Conduct(sourceActivation * Weight.EffectiveWeight)
            : SynapseConduction.Silent;
    }

    public bool TryApplyPlasticity(OutcomeValence outcome, float eligibility, float learningRate)
    {
        lock (_weightLock)
        {
            if (!IsPlastic) { return false; }
            var next = _weight.WithAddedDelta(learningRate * outcome.Value * eligibility);
            if (MathF.Abs(next.LearnedDelta - _weight.LearnedDelta) <= 1e-7f) { return false; }
            _weight = next;
            return true;
        }
    }

    public ISynapse CloneSnapshot()
        => new WeightedSynapse(Id, Source, Target, SignalFilter, Weight, IsPlastic);
}

public sealed class VetoSynapse : ISynapse
{
    [JsonConstructor]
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
    }

    public SynapseId Id { get; }

    public INeuronSpecification Source { get; }

    public INeuronSpecification Target { get; }

    public ISignalSpecification SignalFilter { get; }

    public string VetoReason { get; }

    [JsonIgnore]
    public SynapseWeight Weight => new(-1f, 0f);

    [JsonIgnore]
    public bool IsPlastic => false;

    public SynapseConduction Conduct(SignalEnvelope stimulus, float sourceActivation)
        => SignalFilter.IsSatisfiedBy(stimulus)
            ? SynapseConduction.Veto(VetoReason)
            : SynapseConduction.Silent;

    public bool TryApplyPlasticity(OutcomeValence outcome, float eligibility, float learningRate)
        => false;

    public ISynapse CloneSnapshot() => this;
}
