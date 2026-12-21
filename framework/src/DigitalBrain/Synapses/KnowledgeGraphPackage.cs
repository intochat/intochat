using System.Text.Json.Serialization;
using DigitalBrain.Information;
using DigitalBrain.Specifications;

namespace DigitalBrain.Synapses;

[JsonPolymorphic(TypeDiscriminatorPropertyName = "$synapseKind")]
[JsonDerivedType(typeof(ExcitatorySynapseDescriptor), "excitatory")]
[JsonDerivedType(typeof(InhibitorySynapseDescriptor), "inhibitory")]
[JsonDerivedType(typeof(VetoGuardSynapseDescriptor), "vetoGuard")]
public abstract record SynapseDescriptor(
    string Id,
    INeuronSpecification Source,
    INeuronSpecification Target,
    ISignalSpecification SignalFilter,
    ContentSlice? SupportingEvidence)
{
    public abstract ISynapse Materialize(string knowledgePackId, AuthorityRing mountRing);
}

public sealed record ExcitatorySynapseDescriptor(
    string Id,
    INeuronSpecification Source,
    INeuronSpecification Target,
    ISignalSpecification SignalFilter,
    float BaseWeight,
    float LearnedDelta = 0f,
    bool IsPlastic = true,
    ContentSlice? SupportingEvidence = null)
    : SynapseDescriptor(Id, Source, Target, SignalFilter, SupportingEvidence)
{
    public override ISynapse Materialize(string knowledgePackId, AuthorityRing mountRing)
        => new ExcitatorySynapse(
            Id, Source, Target, BaseWeight, SignalFilter, mountRing,
            IsPlastic, LearnedDelta, knowledgePackId, SupportingEvidence);
}

public sealed record InhibitorySynapseDescriptor(
    string Id,
    INeuronSpecification Source,
    INeuronSpecification Target,
    ISignalSpecification SignalFilter,
    float NegativeBaseWeight,
    float LearnedDelta = 0f,
    bool IsPlastic = true,
    ContentSlice? SupportingEvidence = null)
    : SynapseDescriptor(Id, Source, Target, SignalFilter, SupportingEvidence)
{
    public override ISynapse Materialize(string knowledgePackId, AuthorityRing mountRing)
        => new InhibitorySynapse(
            Id, Source, Target, NegativeBaseWeight, SignalFilter, mountRing,
            IsPlastic, LearnedDelta, knowledgePackId, SupportingEvidence);
}

public sealed record VetoGuardSynapseDescriptor(
    string Id,
    INeuronSpecification Source,
    INeuronSpecification Target,
    ISignalSpecification ViolationCondition,
    string VetoReason)
    : SynapseDescriptor(Id, Source, Target, ViolationCondition, null)
{
    public override ISynapse Materialize(string knowledgePackId, AuthorityRing mountRing)
        => new VetoGuardSynapse(Id, Source, Target, ViolationCondition, VetoReason, mountRing, knowledgePackId);
}

public sealed record KnowledgeGraphPackage(
    string KnowledgePackId,
    string SemanticVersion,
    IReadOnlyList<SynapseDescriptor> Synapses,
    IReadOnlyList<ContentAddress> ReferencedContentAddresses);

public sealed record KnowledgeGraphDeltaPatch(
    string KnowledgePackId,
    IReadOnlyDictionary<string, float> UpdatedLearnedDeltas,
    IReadOnlyList<SynapseDescriptor> AddedSynapses);

public sealed record KnowledgeExportQuery(
    string? KnowledgePackId = null,
    bool OnlyModifiedLearnedDeltas = false,
    float MinimumAbsoluteWeight = 0.05f);
