using System.Text.Json.Serialization;
using IntoChat.Modules.AI.Decisions;
using IntoChat.Modules.AI.Entities;
using IntoChat.Modules.AI.Memory;
using IntoChat.Modules.AI.Perception;
using IntoChat.Modules.AI.Resonance;

namespace IntoChat.Modules.AI.Models;

[JsonSerializable(typeof(ModelCard))]
[JsonSerializable(typeof(ModelCard[]))]
[JsonSerializable(typeof(RoleMap))]
[JsonSerializable(typeof(ModelId))]
[JsonSerializable(typeof(VramFitReport))]
[JsonSerializable(typeof(LocalModelReadinessSnapshot))]
[JsonSerializable(typeof(CurriculumSplit))]
[JsonSerializable(typeof(CurriculumEpisode))]
[JsonSerializable(typeof(CurriculumEpisode[]))]
[JsonSerializable(typeof(EpisodeVerdict))]
[JsonSerializable(typeof(BrainIntelligenceScorecard))]
[JsonSerializable(typeof(BrainIntelligenceScorecard[]))]
[JsonSerializable(typeof(DecisionGateResult))]
[JsonSerializable(typeof(CompiledDecisionHeadDto))]
[JsonSerializable(typeof(CompiledDecisionHeadDto[]))]
[JsonSerializable(typeof(EntityPerceptionVector))]
[JsonSerializable(typeof(DocumentationSearchHit))]
[JsonSerializable(typeof(DocumentationSearchHit[]))]
[JsonSerializable(typeof(DocumentationPageSnapshot))]
[JsonSerializable(typeof(EpistemicClaim))]
[JsonSerializable(typeof(EpistemicClaim[]))]
[JsonSerializable(typeof(EpistemicQuestion))]
[JsonSerializable(typeof(EpistemicQuestion[]))]
[JsonSerializable(typeof(EpistemicEdge))]
[JsonSerializable(typeof(EpistemicEdge[]))]
[JsonSerializable(typeof(EpistemicChangeRecord))]
[JsonSerializable(typeof(EpistemicContextSnapshot))]
public sealed partial class AiContractsJson : JsonSerializerContext;
