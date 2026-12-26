using IntoChat.Sdk.AI.Agents;
using IntoChat.Sdk.AI.Audio;
using IntoChat.Sdk.AI.Knowledge;
using System.Text.Json.Serialization;
using IntoChat.Sdk.Tools.Work;

namespace IntoChat.Sdk.AI.Models;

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
public sealed partial class AiContractsJson : JsonSerializerContext;
