using System.Text.Json.Serialization;
using IntoChat.Modules.AI.Decisions;

namespace IntoChat.Modules.AI.Models;

[JsonSerializable(typeof(ModelCard))]
[JsonSerializable(typeof(ModelCard[]))]
[JsonSerializable(typeof(RoleMap))]
[JsonSerializable(typeof(ModelId))]
[JsonSerializable(typeof(VramFitReport))]
[JsonSerializable(typeof(LocalModelReadinessSnapshot))]
[JsonSerializable(typeof(DecisionGateResult))]
[JsonSerializable(typeof(CompiledDecisionHeadDto))]
[JsonSerializable(typeof(CompiledDecisionHeadDto[]))]
public sealed partial class AiContractsJson : JsonSerializerContext;
