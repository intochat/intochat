using System.Text.Json.Serialization;
using DigitalBrain.Specifications;

namespace DigitalBrain.Synapses;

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
    ISignalSpecification SignalFilter,
    string VetoReason)
    : SynapseSnapshot(Id, Source, Target, SignalFilter)
{
    public override ISynapse Materialize()
        => new VetoSynapse(Id, Source, Target, SignalFilter, VetoReason);
}
