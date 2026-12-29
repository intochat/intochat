using System.ComponentModel;
using IntoChat.Contracts;
using IntoChat.Sdk.AI.Knowledge;
using IntoChat.Sdk.Connectors.Connections;
using IntoChat.Sdk.Tools;
using Orleans.Concurrency;
using ReadOnlyAttribute = Orleans.Concurrency.ReadOnlyAttribute;

namespace IntoChat.Sdk.AI.Resonance;

[NeuronAlias("ai.resonance"), DefaultNeuronType("ai.resonance"), DefaultNeuronKey(DefaultKey)]
[Description("Per-brain Knot-GI Resonance Field hosting Graph B wave propagation, Tier-0 zero-token skills, universal Knot observations/inhibitions, source ingestion, and counterfactual Sleep consolidation.")]
public interface IResonanceField
{
    const string DefaultKey = "main";

    [ReadOnly, Description("Evaluate the Graph B System-1 Gate and resonant Knot topology for an utterance.")]
    Task<ResonanceFieldGateOutcome> EvaluateTurn(string utterance, string modality = "chat", string anchor = "conversations/main", CancellationToken ct = default);

    [Description("Ingest any directory or repository into Graph B as content-addressed Knots, structural ties, and STE-100 Zettel-Knots (tracked via IOrchestrator).")]
    Task<GiSourceIngestionOutcome> IngestSource(string rootPath, string? focusTopic = null, int maxFiles = 256, bool useTeacherModel = true, CancellationToken ct = default);

    [Description("Run Counterfactual 32-Foil Sleep Consolidation on this brain's Resonance Field and seal checkpoints.")]
    Task<GiReadinessSnapshot> Consolidate(int minClusterEpisodes = 2, CancellationToken ct = default);

    [ReadOnly, Description("Read live Graph B readiness metrics, promoted rule IDs, and active Knot counts for this brain.")]
    Task<GiReadinessSnapshot> Snapshot(CancellationToken ct = default);

    [Description("Synchronize all mounted C# reactive skills (ISkill + Gherkin .feature specs) on this brain into Graph B as resonant skill Knots.")]
    Task<int> SyncMountedSkills(CancellationToken ct = default);

    [Description("Synthesize, verify on TestOS via Gherkin .feature BDD scenarios, hot-mount (or stage), and wire a new live C# reactive skill into Graph B from a natural-language specification.")]
    Task<ResonanceSkillSynthesisOutcome> SynthesizeAndMountReactiveSkill(string skillId, string goalSpecification, CancellationToken ct = default);

    [Description("Record a universal atomic Knot observation (Zettel-Knot + tied Knots + optional CAS SHA-256 and embedding) into Graph B.")]
    Task<string> Observe(KnotObservation observation, CancellationToken ct = default);

    [Description("Attach non-destructive -1.0f inhibitory edges from a trigger Knot to retired, deleted, or failed Knots.")]
    Task<int> Inhibit(KnotInhibition inhibition, CancellationToken ct = default);

    [ReadOnly, Description("Single-hop pre-turn Expertise evaluation: runs Graph B wave propagation, checks Tier-0 System-1 reflexes, pre-hydrates woken [Ref Previews], and returns PreferredTools.")]
    Task<ExpertiseTurnPack> PrepareTurn(
        string utterance,
        string conversationKey = "conversations/main",
        string modality = "chat",
        string[]? extraCasSeeds = null,
        CancellationToken ct = default);

    [Description("Record a settled System-2 turn trace (utterance, reply, and tool calls) into Graph B through the single-writer ResonanceFieldNeuron grain.")]
    Task RecordEpisode(
        string runId,
        string utterance,
        string replyText,
        ResonanceEpisodeToolCall[] toolCalls,
        string modality = "chat",
        string conversationKey = "conversations/main",
        CancellationToken ct = default);

    [Description("Fast <5s zero-token architectural skeleton X-Ray of any software project (manifests, docs, contracts, recent git commits) plus non-blocking IOrchestrator background Teacher Zettel distillation.")]
    Task<GiProjectXRayOutcome> StartProjectXRay(
        string rootPath,
        string? projectGoal = null,
        int maxFiles = 512,
        bool queueTeacherDistillation = true,
        CancellationToken ct = default);

    [ReadOnly, Description("Export generalized STE-100 Zettel-Knots and counterfactual-verified RuleExpressions from this brain (stripped of private transcripts and local paths) for packaging into a portable ExperienceBundle.")]
    Task<GiExportedExpertisePack> ExportExperienceExpertise(
        string? domainPrefix = null,
        float minQualityScore = 1.0f,
        CancellationToken ct = default);

    [Description("Import an exported GiExportedExpertisePack (Zettel-Knots and counterfactual-verified RuleExpressions) into this brain's Resonance Field.")]
    Task<int> ImportExperienceExpertise(
        GiExportedExpertisePack pack,
        string? experienceAnchor = null,
        CancellationToken ct = default);

    [ReadOnly, Description("Export a unified PortableKnowledgeGraph v2 (What: Zettels & SharedNeuronBindings; Weights: +w excitatory & -1.0f inhibitory synapses + CombinatorialRecipes; How: mounted C# ISkill scripts) from this brain's Resonance Field.")]
    Task<PortableKnowledgeGraph> ExportKnowledgeGraph(
        string packId,
        string? domainPrefix = null,
        float minQualityScore = 0.9f,
        CancellationToken ct = default);

    [Description("Import a unified PortableKnowledgeGraph v2 (What + Weights + How) directly into this brain's Resonance Field (Graph B) and optionally mount its C# ISkill scripts.")]
    Task<int> ImportKnowledgeGraph(
        PortableKnowledgeGraph graph,
        bool mountScripts = true,
        CancellationToken ct = default);

    [Description("Record a System-1 reflex outcome (+w excitatory reinforcement on positive valence, or -1.0f inhibitory synapse on negative valence).")]
    Task<bool> LearnReflexOutcome(
        string utterance,
        string routeId,
        string groundedReply,
        float valence,
        string anchor = "conversations/main",
        CancellationToken ct = default);
}
