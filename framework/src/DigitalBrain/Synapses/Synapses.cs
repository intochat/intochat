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
        var damping = 1f - MathF.Abs(Weight.EffectiveWeight);
        var nextWeight = Weight.WithAddedDelta(learningRate * outcome.Value * eligibility * damping);
        return MathF.Abs(nextWeight.LearnedDelta - Weight.LearnedDelta) <= 1e-7f
            ? this
            : new PlasticWeightedSynapse(Id, Source, Target, SignalFilter, nextWeight);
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
        if (MathF.Abs(weight.BaseWeight) < 1e-6f)
        {
            throw new ArgumentOutOfRangeException(nameof(weight), "Weighted synapse BaseWeight must be non-zero in [-1, 1].");
        }
    }
}
