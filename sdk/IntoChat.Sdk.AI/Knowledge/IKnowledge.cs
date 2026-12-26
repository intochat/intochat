using ReadOnlyAttribute = Orleans.Concurrency.ReadOnlyAttribute;
using Orleans.Concurrency;
using IntoChat.Sdk.AI.Agents;
using IntoChat.Sdk.AI.Audio;
using IntoChat.Sdk.AI.Models;
using System.ComponentModel;
using IntoChat.Sdk.AI.Resonance;
using IntoChat.Contracts;
using IntoChat.Sdk.Connectors.Connections;
using IntoChat.Sdk.Tools;
using OrleansReadOnly = Orleans.Concurrency.ReadOnlyAttribute;

namespace IntoChat.Sdk.AI.Knowledge;

[Signal("knowledge.pack.mounted")]
public sealed record KnowledgePackMounted(
    string PackId,
    string Version,
    string Domain,
    int MountedKnotCount,
    int MountedScriptCount) : Signal;

[GenerateSerializer, Immutable, Alias("knowledge.merge-outcome")]
public sealed record PortableKnowledgeMergeOutcome(
    [property: Id(0)] string PackId,
    [property: Id(1)] int MergedKnotCount,
    [property: Id(2)] int MergedSynapseCount,
    [property: Id(3)] int MergedRuleCount,
    [property: Id(4)] int PreservedPersonalDeltaCount,
    [property: Id(5)] int PreservedInhibitionCount);

[NeuronAlias(TypeName), DefaultNeuronType(TypeName), DefaultNeuronKey(DefaultKey)]
[Description("Observer-invariant Knowledge Graph facade for exporting, importing, and merging PortableKnowledgeGraph v2 packs.")]
public interface IKnowledge : INeuron
{
    public const string TypeName = "knowledge.graph";
    public const string DefaultKey = "main";

    [OrleansReadOnly, Description("Export a PortableKnowledgeGraph v2 pack for the given pack ID and optional domain prefix.")]
    Task<PortableKnowledgeGraph> ExportPackAsync(
        string packId,
        string? domainPrefix = null,
        CancellationToken ct = default);

    [Description("Import a PortableKnowledgeGraph v2 pack into this brain's knowledge substrate and optionally mount its verified scripts.")]
    Task<int> ImportPackAsync(
        PortableKnowledgeGraph pack,
        bool mountVerifiedScripts = true,
        CancellationToken ct = default);

    [Description("Merge an upstream PortableKnowledgeGraph v2 pack while preserving local PersonalDelta knots and local inhibitory synapses.")]
    Task<PortableKnowledgeMergeOutcome> MergePackAsync(
        PortableKnowledgeGraph pack,
        CancellationToken ct = default);

    [Description("Observe a local PersonalDelta knot into this brain's KnowledgeGraph.")]
    Task<string> ObserveAsync(
        KnotObservation observation,
        CancellationToken ct = default);
}
