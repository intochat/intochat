using System.Text.Json.Serialization;
using DigitalBrain.Specifications;

namespace DigitalBrain.Synapses;

[JsonPolymorphic(TypeDiscriminatorPropertyName = "$synapse")]
[JsonDerivedType(typeof(WeightedSynapseSnapshot), "weighted")]
[JsonDerivedType(typeof(VetoSynapseSnapshot), "veto")]
public abstract record SynapseSnapshot(
    SynapseId Id,
    INeuronSpecification Source,
    INeuronSpecification Target,
    ISignalSpecification SignalFilter)
{
    public abstract ISynapse Materialize();
}

public sealed record WeightedSynapseSnapshot(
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
        => new WeightedSynapse(Id, Source, Target, BaseWeight, SignalFilter, IsPlastic, LearnedDelta);
}

public sealed record VetoSynapseSnapshot(
    SynapseId Id,
    INeuronSpecification Source,
    INeuronSpecification Target,
    ISignalSpecification SignalFilter,
    string VetoReason)
    : SynapseSnapshot(Id, Source, Target, SignalFilter)
{
    public override ISynapse Materialize()
        => new VetoSynapse(Id, Source, Target, SignalFilter, VetoReason);
}
