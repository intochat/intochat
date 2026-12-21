using System.Text.Json.Serialization;
using DigitalBrain.Plasticity;
using DigitalBrain.Propagation;
using DigitalBrain.Specifications;

namespace DigitalBrain.Synapses;

public sealed record WeightedSynapse : IWeightedSynapse
{
    [JsonConstructor]
    public WeightedSynapse(
        SynapseId id,
        INeuronSpecification source,
        INeuronSpecification target,
        ISignalSpecification signalFilter,
        SynapseWeight weight)
    {
        SynapseGuard.EnsureValidEndpoint(id, source, target, signalFilter, nameof(WeightedSynapse));
        SynapseGuard.EnsureNonZeroBaseWeight(weight);
        Id = id;
        Source = source;
        Target = target;
        SignalFilter = signalFilter;
        Weight = weight;
    }

    public WeightedSynapse(
        SynapseId id,
        INeuronSpecification source,
        INeuronSpecification target,
        float baseWeight,
        ISignalSpecification? signalFilter = null,
        float initialLearnedDelta = 0f)
        : this(id, source, target, signalFilter ?? SignalSpecifications.Any(), new SynapseWeight(baseWeight, initialLearnedDelta))
    {
    }

    public SynapseId Id { get; }
    public INeuronSpecification Source { get; }
    public INeuronSpecification Target { get; }
    public ISignalSpecification SignalFilter { get; }
    public SynapseWeight Weight { get; }

    public void Propagate(in SynapsePropagationContext context, ISynapseTargetAccumulator target)
    {
        ArgumentNullException.ThrowIfNull(target);
        if (!SignalFilter.IsSatisfiedBy(context.Stimulus)) { return; }
        target.AddCurrent(context.SourceActivation * Weight.EffectiveWeight);
    }
}

public sealed record PlasticWeightedSynapse : IPlasticSynapse
{
    [JsonConstructor]
    public PlasticWeightedSynapse(
        SynapseId id,
        INeuronSpecification source,
        INeuronSpecification target,
        ISignalSpecification signalFilter,
        SynapseWeight weight)
    {
        SynapseGuard.EnsureValidEndpoint(id, source, target, signalFilter, nameof(PlasticWeightedSynapse));
        SynapseGuard.EnsureNonZeroBaseWeight(weight);
        Id = id;
        Source = source;
        Target = target;
        SignalFilter = signalFilter;
        Weight = weight;
    }

    public PlasticWeightedSynapse(
        SynapseId id,
        INeuronSpecification source,
        INeuronSpecification target,
        float baseWeight,
        ISignalSpecification? signalFilter = null,
        float initialLearnedDelta = 0f)
        : this(id, source, target, signalFilter ?? SignalSpecifications.Any(), new SynapseWeight(baseWeight, initialLearnedDelta))
    {
    }

    public SynapseId Id { get; }
    public INeuronSpecification Source { get; }
    public INeuronSpecification Target { get; }
    public ISignalSpecification SignalFilter { get; }
    public SynapseWeight Weight { get; }

    public void Propagate(in SynapsePropagationContext context, ISynapseTargetAccumulator target)
    {
        ArgumentNullException.ThrowIfNull(target);
        if (!SignalFilter.IsSatisfiedBy(context.Stimulus)) { return; }
        var current = context.SourceActivation * Weight.EffectiveWeight;
        if (MathF.Abs(current) <= 1e-6f) { return; }
        target.AddCurrent(current);
        target.RecordPlasticTraversal(Id);
    }

    public IPlasticSynapse Reinforce(OutcomeValence outcome, float eligibility, float learningRate)
    {
        var nextWeight = Weight.WithAddedDelta(learningRate * outcome.Value * eligibility);
        return MathF.Abs(nextWeight.LearnedDelta - Weight.LearnedDelta) <= 1e-7f
            ? this
            : new PlasticWeightedSynapse(Id, Source, Target, SignalFilter, nextWeight);
    }
}

public sealed record VetoSynapse : ISynapse
{
    [JsonConstructor]
    public VetoSynapse(
        SynapseId id,
        INeuronSpecification source,
        INeuronSpecification target,
        ISignalSpecification signalFilter,
        string vetoReason)
    {
        SynapseGuard.EnsureValidEndpoint(id, source, target, signalFilter, nameof(VetoSynapse));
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

    public void Propagate(in SynapsePropagationContext context, ISynapseTargetAccumulator target)
    {
        ArgumentNullException.ThrowIfNull(target);
        if (!SignalFilter.IsSatisfiedBy(context.Stimulus)) { return; }
        target.Veto();
        target.EmitDiagnostic(new SynapseVetoed(
            Id, context.Target.Id, context.Stimulus.TraceId, context.Stimulus.Id, context.Stimulus.Publisher, VetoReason));
    }
}

public sealed record RelaySynapse : ISynapse
{
    [JsonConstructor]
    public RelaySynapse(
        SynapseId id,
        INeuronSpecification source,
        INeuronSpecification target,
        ISignalSpecification signalFilter,
        float activationScore = 1.0f)
    {
        SynapseGuard.EnsureValidEndpoint(id, source, target, signalFilter, nameof(RelaySynapse));
        if (!float.IsFinite(activationScore) || activationScore <= 0f || activationScore > 1.0f)
        {
            throw new ArgumentOutOfRangeException(nameof(activationScore), "RelaySynapse activationScore must lie in (0, 1].");
        }

        Id = id;
        Source = source;
        Target = target;
        SignalFilter = signalFilter;
        ActivationScore = activationScore;
    }

    public RelaySynapse(
        SynapseId id,
        INeuronSpecification source,
        INeuronSpecification target,
        ISignalSpecification? signalFilter = null)
        : this(id, source, target, signalFilter ?? SignalSpecifications.Any(), 1.0f)
    {
    }

    public SynapseId Id { get; }
    public INeuronSpecification Source { get; }
    public INeuronSpecification Target { get; }
    public ISignalSpecification SignalFilter { get; }
    public float ActivationScore { get; }

    public void Propagate(in SynapsePropagationContext context, ISynapseTargetAccumulator target)
    {
        ArgumentNullException.ThrowIfNull(target);
        if (!SignalFilter.IsSatisfiedBy(context.Stimulus)) { return; }
        target.ForceActivate(ActivationScore);
    }
}

public sealed record ModulatorySynapse : ISynapse
{
    [JsonConstructor]
    public ModulatorySynapse(
        SynapseId id,
        INeuronSpecification source,
        INeuronSpecification target,
        ISignalSpecification signalFilter,
        float gainMultiplier = 1.0f,
        float thresholdShift = 0.0f)
    {
        SynapseGuard.EnsureValidEndpoint(id, source, target, signalFilter, nameof(ModulatorySynapse));
        if (!float.IsFinite(gainMultiplier) || gainMultiplier < 0f)
        {
            throw new ArgumentOutOfRangeException(nameof(gainMultiplier), "ModulatorySynapse gainMultiplier must be finite and >= 0.");
        }

        if (!float.IsFinite(thresholdShift) || thresholdShift < -1f || thresholdShift > 1f)
        {
            throw new ArgumentOutOfRangeException(nameof(thresholdShift), "ModulatorySynapse thresholdShift must lie in [-1, 1].");
        }

        Id = id;
        Source = source;
        Target = target;
        SignalFilter = signalFilter;
        GainMultiplier = gainMultiplier;
        ThresholdShift = thresholdShift;
    }

    public SynapseId Id { get; }
    public INeuronSpecification Source { get; }
    public INeuronSpecification Target { get; }
    public ISignalSpecification SignalFilter { get; }
    public float GainMultiplier { get; }
    public float ThresholdShift { get; }

    public void Propagate(in SynapsePropagationContext context, ISynapseTargetAccumulator target)
    {
        ArgumentNullException.ThrowIfNull(target);
        if (!SignalFilter.IsSatisfiedBy(context.Stimulus)) { return; }
        target.ScaleGain(GainMultiplier);
        target.ShiftThreshold(ThresholdShift);
    }
}

internal static class SynapseGuard
{
    public static void EnsureValidEndpoint(
        SynapseId id, INeuronSpecification source, INeuronSpecification target, ISignalSpecification signalFilter, string typeName)
    {
        if (string.IsNullOrEmpty(id.Value)) { throw new ArgumentException($"{typeName} requires a valid SynapseId.", nameof(id)); }
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(target);
        ArgumentNullException.ThrowIfNull(signalFilter);
    }

    public static void EnsureNonZeroBaseWeight(SynapseWeight weight)
    {
        if (MathF.Abs(weight.BaseWeight) < 1e-6f) { throw new ArgumentOutOfRangeException(nameof(weight), "Weighted synapse BaseWeight must be non-zero in [-1, 1]."); }
    }
}
