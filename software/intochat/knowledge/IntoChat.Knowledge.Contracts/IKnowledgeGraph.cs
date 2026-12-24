using System.ComponentModel;
using IntoChat.Contracts;
using IntoChat.Modules.AI.Resonance;

namespace IntoChat.Knowledge.Contracts;

[Signal("knowledge.pack.mounted")]
public sealed record KnowledgePackMounted(
    string PackId,
    string Version,
    string Domain,
    int MountedKnotCount,
    int MountedScriptCount) : Signal;

[NeuronAlias("knowledge.graph"), DefaultNeuronType("knowledge.graph"), DefaultNeuronKey(DefaultKey)]
[Description("Observer-invariant Knowledge Graph facade for exporting and mounting PortableKnowledgeGraph v2 packs.")]
public interface IKnowledgeGraph
{
    const string DefaultKey = "main";

    [Orleans.Concurrency.ReadOnly, Description("Export a PortableKnowledgeGraph v2 pack for the given pack ID and optional domain prefix.")]
    Task<PortableKnowledgeGraph> ExportPackAsync(
        string packId,
        string? domainPrefix = null,
        CancellationToken ct = default);

    [Description("Import a PortableKnowledgeGraph v2 pack into this brain's knowledge substrate and optionally mount its verified scripts.")]
    Task<int> ImportPackAsync(
        PortableKnowledgeGraph pack,
        bool mountVerifiedScripts = true,
        CancellationToken ct = default);
}
