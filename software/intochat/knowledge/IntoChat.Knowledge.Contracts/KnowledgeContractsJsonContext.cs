using System.Text.Json.Serialization;
using IntoChat.Graph;
using IntoChat.Modules.AI.Decisions;
using IntoChat.Modules.AI.Resonance;

namespace IntoChat.Knowledge.Contracts;

[JsonSourceGenerationOptions(
    PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull)]
[JsonSerializable(typeof(KnotModality))]
[JsonSerializable(typeof(KnowledgePackManifest))]
[JsonSerializable(typeof(KnowledgePackManifest[]))]
[JsonSerializable(typeof(KnowledgePackMounted))]
[JsonSerializable(typeof(DecisionStimulus))]
[JsonSerializable(typeof(DecisionMade))]
[JsonSerializable(typeof(DecisionAbstained))]
[JsonSerializable(typeof(DecisionOutcome))]
[JsonSerializable(typeof(DecisionGateResult))]
[JsonSerializable(typeof(DecisionOutcomeResult))]
[JsonSerializable(typeof(CompiledDecisionHeadDto))]
[JsonSerializable(typeof(CompiledDecisionHeadDto[]))]
[JsonSerializable(typeof(DecisionBatchMatch))]
[JsonSerializable(typeof(DecisionBatchResult))]
[JsonSerializable(typeof(ResonancePlannedTool))]
[JsonSerializable(typeof(ResonanceFieldGateOutcome))]
[JsonSerializable(typeof(KnotObservation))]
[JsonSerializable(typeof(KnotInhibition))]
[JsonSerializable(typeof(GiReadinessSnapshot))]
[JsonSerializable(typeof(GiSourceIngestionOutcome))]
[JsonSerializable(typeof(ExpertiseTurnPack))]
[JsonSerializable(typeof(ResonanceEpisodeToolCall))]
[JsonSerializable(typeof(GiProjectXRayOutcome))]
[JsonSerializable(typeof(GiExportedZettel))]
[JsonSerializable(typeof(GiExportedRuleBinding))]
[JsonSerializable(typeof(GiExportedRule))]
[JsonSerializable(typeof(GiExportedExpertisePack))]
[JsonSerializable(typeof(ResonanceSkillSynthesisOutcome))]
[JsonSerializable(typeof(SharedNeuronBinding))]
[JsonSerializable(typeof(WeightedKnowledgeSynapse))]
[JsonSerializable(typeof(CombinatorialRecipe))]
[JsonSerializable(typeof(PortableKnowledgeScript))]
[JsonSerializable(typeof(PortableKnowledgeGraph))]
[JsonSerializable(typeof(GiScorecardMetrics))]
[JsonSerializable(typeof(GiEpochRecord))]
[JsonSerializable(typeof(GiScorecardSnapshot))]
public sealed partial class KnowledgeContractsJsonContext : JsonSerializerContext;
