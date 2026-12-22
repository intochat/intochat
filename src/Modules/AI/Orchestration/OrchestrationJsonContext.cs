using System.Text.Json.Serialization;

namespace IntoChat.OS.Modules.AI;

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase)]
[JsonSerializable(typeof(OrchestratorState))]
[JsonSerializable(typeof(Orchestration))]
[JsonSerializable(typeof(Orchestration[]))]
[JsonSerializable(typeof(OrchestrationTask))]
[JsonSerializable(typeof(OrchestrationTaskSpec))]
[JsonSerializable(typeof(OrchestrationTaskPatch))]
[JsonSerializable(typeof(OrchestrationSteer))]
[JsonSerializable(typeof(OrchestrationChanged))]
[JsonSerializable(typeof(OrchestrationSteered))]
[JsonSerializable(typeof(OrchestrationCodeChanged))]
internal sealed partial class OrchestrationJsonContext : JsonSerializerContext;
