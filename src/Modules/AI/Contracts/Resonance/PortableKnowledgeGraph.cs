using DigitalBrain.Graph;

namespace IntoChat.OS.Modules.AI.Resonance;

[GenerateSerializer, Alias("gi.pkg.shared-neuron")]
public sealed record SharedNeuronBinding(
    [property: Id(0)] string NeuronType,
    [property: Id(1)] string ContractType,
    [property: Id(2)] string DefaultKey = "main",
    [property: Id(3)] string[] AllowedOperations = null!)
{
    public SharedNeuronBinding() : this("", "", "main", []) { }
}

[GenerateSerializer, Alias("gi.pkg.weighted-synapse")]
public sealed record WeightedKnowledgeSynapse(
    [property: Id(0)] string FromKnotId,
    [property: Id(1)] string ToKnotId,
    [property: Id(2)] float Weight,
    [property: Id(3)] string Kind = "excitatory",
    [property: Id(4)] int EvidenceCount = 1,
    [property: Id(5)] string? Reason = null)
{
    public WeightedKnowledgeSynapse() : this("", "", 1.0f, "excitatory", 1, null) { }
}

[GenerateSerializer, Alias("gi.pkg.combinatorial-recipe")]
public sealed record CombinatorialRecipe(
    [property: Id(0)] string RecipeId,
    [property: Id(1)] string TriggerContext,
    [property: Id(2)] string[] RequiredContracts,
    [property: Id(3)] string[] OrderedSteps,
    [property: Id(4)] float Confidence,
    [property: Id(5)] string? ScriptId = null)
{
    public CombinatorialRecipe() : this("", "", [], [], 1.0f, null) { }
}

[GenerateSerializer, Alias("gi.pkg.script-entry")]
public sealed record PortableKnowledgeScript(
    [property: Id(0)] string ScriptId,
    [property: Id(1)] string CSharpSource,
    [property: Id(2)] string Sha256,
    [property: Id(3)] string[] SubscribedSignals,
    [property: Id(4)] string[] ScopedContracts)
{
    public PortableKnowledgeScript() : this("", "", "", [], []) { }
}

/// <summary>
/// Canonical Portable Knowledge Graph v2 (`What + Weights + How`) unifying declarative Zettels &amp;
/// shared neuron bindings (What), trainable Hebbian/inhibitory graph weights &amp; combinatorial recipes (Weights),
/// and Roslyn C# `ISkill` scripts + Gherkin `.feature` BDD verifiers (How).
/// </summary>
[GenerateSerializer, Alias("gi.pkg.knowledge-graph-v2")]
public sealed record PortableKnowledgeGraph(
    [property: Id(0)] string PackId,
    [property: Id(1)] string Version,
    [property: Id(2)] string Title,
    [property: Id(3)] string Domain,
    [property: Id(4)] long ExportedAtUnixMs,
    [property: Id(5)] SharedNeuronBinding[] SharedNeurons,
    [property: Id(6)] GiExportedZettel[] Zettels,
    [property: Id(7)] WeightedKnowledgeSynapse[] Synapses,
    [property: Id(8)] CombinatorialRecipe[] Recipes,
    [property: Id(9)] GiExportedRule[] Rules,
    [property: Id(10)] PortableKnowledgeScript[] Scripts,
    [property: Id(11)] string[] FeatureSpecs)
{
    public const string CurrentSchemaVersion = "2.0";

    public PortableKnowledgeGraph()
        : this("", "2.0.0", "", "general", 0, [], [], [], [], [], [], []) { }
}
