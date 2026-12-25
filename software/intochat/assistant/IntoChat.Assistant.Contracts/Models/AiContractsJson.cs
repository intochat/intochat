using System.Text.Json.Serialization;
using IntoChat.Assistant.Work;

namespace IntoChat.Modules.AI.Models;

[JsonSerializable(typeof(ModelCard))]
[JsonSerializable(typeof(ModelCard[]))]
[JsonSerializable(typeof(RoleMap))]
[JsonSerializable(typeof(ModelId))]
[JsonSerializable(typeof(VramFitReport))]
[JsonSerializable(typeof(LocalModelReadinessSnapshot))]
[JsonSerializable(typeof(OrchestrationChangedSignal))]
[JsonSerializable(typeof(OrchestrationSpawnRequest))]
[JsonSerializable(typeof(OrchestrationSteerRequest))]
[JsonSerializable(typeof(OrchestrationStepDto))]
[JsonSerializable(typeof(OrchestrationStepDto[]))]
[JsonSerializable(typeof(OrchestrationRunDto))]
[JsonSerializable(typeof(OrchestrationRunDto[]))]
[JsonSerializable(typeof(EgmLensScoreDto))]
[JsonSerializable(typeof(EgmLensScoreDto[]))]
[JsonSerializable(typeof(EgmReviewReportDto))]
public sealed partial class AiContractsJson : JsonSerializerContext;
