using System.Text.Json.Serialization;
using DigitalBrain.Information;
using DigitalBrain.Specifications;

namespace DigitalBrain.Synapses;

[JsonPolymorphic(TypeDiscriminatorPropertyName = "$synapseKind")]
[JsonDerivedType(typeof(ExcitatorySynapseDescriptor), "excitatory")]
[JsonDerivedType(typeof(InhibitorySynapseDescriptor), "inhibitory")]
[JsonDerivedType(typeof(VetoGuardSynapseDescriptor), "vetoGuard")]
public abstract record SynapseDescriptor(
    SynapseId Id,
    INeuronSpecification Source,
    INeuronSpecification Target,
    ISignalSpecification SignalFilter,
    ContentSlice? SupportingEvidence)
{
    public abstract ISynapse Materialize(KnowledgePackId packId, AuthorityRing mountRing);
}

public sealed record ExcitatorySynapseDescriptor(
    SynapseId Id,
    INeuronSpecification Source,
    INeuronSpecification Target,
    ISignalSpecification SignalFilter,
    float BaseWeight,
    float LearnedDelta = 0f,
    bool IsPlastic = true,
    ContentSlice? SupportingEvidence = null)
    : SynapseDescriptor(Id, Source, Target, SignalFilter, SupportingEvidence)
{
    public override ISynapse Materialize(KnowledgePackId packId, AuthorityRing mountRing)
        => new ExcitatorySynapse(
            Id, Source, Target, BaseWeight, SignalFilter, mountRing,
            IsPlastic, LearnedDelta, packId, SupportingEvidence);
}

public sealed record InhibitorySynapseDescriptor(
    SynapseId Id,
    INeuronSpecification Source,
    INeuronSpecification Target,
    ISignalSpecification SignalFilter,
    float NegativeBaseWeight,
    float LearnedDelta = 0f,
    bool IsPlastic = true,
    ContentSlice? SupportingEvidence = null)
    : SynapseDescriptor(Id, Source, Target, SignalFilter, SupportingEvidence)
{
    public override ISynapse Materialize(KnowledgePackId packId, AuthorityRing mountRing)
        => new InhibitorySynapse(
            Id, Source, Target, NegativeBaseWeight, SignalFilter, mountRing,
            IsPlastic, LearnedDelta, packId, SupportingEvidence);
}

public sealed record VetoGuardSynapseDescriptor(
    SynapseId Id,
    INeuronSpecification Source,
    INeuronSpecification Target,
    ISignalSpecification ViolationCondition,
    string VetoReason)
    : SynapseDescriptor(Id, Source, Target, ViolationCondition, null)
{
    public override ISynapse Materialize(KnowledgePackId packId, AuthorityRing mountRing)
        => new VetoGuardSynapse(Id, Source, Target, ViolationCondition, VetoReason, mountRing, packId);
}

public sealed record KnowledgePack
{
    [JsonConstructor]
    public KnowledgePack(
        KnowledgePackId packId,
        string semanticVersion,
        IReadOnlyList<SynapseDescriptor> synapses,
        IReadOnlyList<ContentAddress> referencedContentAddresses)
    {
        if (string.IsNullOrEmpty(packId.Value)) { throw new ArgumentException("KnowledgePack requires a valid KnowledgePackId.", nameof(packId)); }
        ArgumentException.ThrowIfNullOrWhiteSpace(semanticVersion);
        ArgumentNullException.ThrowIfNull(synapses);
        ArgumentNullException.ThrowIfNull(referencedContentAddresses);

        EnsureUniqueSynapseIds(synapses);
        EnsureDeclaredEvidenceAddresses(synapses, referencedContentAddresses);

        PackId = packId;
        SemanticVersion = semanticVersion;
        Synapses = synapses;
        ReferencedContentAddresses = referencedContentAddresses;
    }

    public KnowledgePackId PackId { get; }

    public string SemanticVersion { get; }

    public IReadOnlyList<SynapseDescriptor> Synapses { get; }

    public IReadOnlyList<ContentAddress> ReferencedContentAddresses { get; }

    private static void EnsureUniqueSynapseIds(IReadOnlyList<SynapseDescriptor> synapses)
    {
        var seen = new HashSet<SynapseId>();
        foreach (var synapse in synapses)
        {
            if (!seen.Add(synapse.Id))
            {
                throw new ArgumentException($"KnowledgePack contains duplicate SynapseId '{synapse.Id}'.", nameof(synapses));
            }
        }
    }

    private static void EnsureDeclaredEvidenceAddresses(
        IReadOnlyList<SynapseDescriptor> synapses,
        IReadOnlyList<ContentAddress> declaredAddresses)
    {
        var allowed = new HashSet<ContentAddress>(declaredAddresses);
        foreach (var synapse in synapses)
        {
            if (synapse.SupportingEvidence is { } slice && !allowed.Contains(slice.Address))
            {
                throw new ArgumentException(
                    $"Synapse '{synapse.Id}' references ContentAddress '{slice.Address}' that is missing from ReferencedContentAddresses.",
                    nameof(synapses));
            }
        }
    }
}

public sealed record KnowledgePackDelta(
    KnowledgePackId PackId,
    IReadOnlyDictionary<SynapseId, float> UpdatedLearnedDeltas,
    IReadOnlyList<SynapseDescriptor> AddedSynapses);

public sealed record KnowledgeExportQuery(
    KnowledgePackId? PackId = null,
    bool OnlyModifiedLearnedDeltas = false,
    float MinimumAbsoluteWeight = 0.05f);
