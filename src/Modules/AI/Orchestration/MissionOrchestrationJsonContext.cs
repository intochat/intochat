using System.Text.Json;
using System.Text.Json.Serialization;

namespace IntoChat.OS.Modules.AI.Orchestration;

[JsonSourceGenerationOptions(JsonSerializerDefaults.Web)]
[JsonSerializable(typeof(MissionOrchestratorState))]
[JsonSerializable(typeof(MissionPlanSpec))]
[JsonSerializable(typeof(MissionStageSpec))]
[JsonSerializable(typeof(MissionStageSpec[]))]
[JsonSerializable(typeof(MissionStageOutcome))]
[JsonSerializable(typeof(MissionStageSnapshot))]
[JsonSerializable(typeof(MissionStageSnapshot[]))]
[JsonSerializable(typeof(MissionSnapshot))]
[JsonSerializable(typeof(MissionSnapshot[]))]
[JsonSerializable(typeof(WorkspaceLease))]
[JsonSerializable(typeof(WorkspaceLease[]))]
[JsonSerializable(typeof(VerificationReceipt))]
[JsonSerializable(typeof(MissionStageReady))]
[JsonSerializable(typeof(MissionChanged))]
internal sealed partial class MissionOrchestrationJsonContext : JsonSerializerContext;
