using System.Text.Json.Serialization;
using IntoChat.Jobs;

namespace IntoChat.Modules.AI;

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase)]
[JsonSerializable(typeof(Job))]
[JsonSerializable(typeof(Job[]))]
[JsonSerializable(typeof(JobUpdated))]
[JsonSerializable(typeof(JobInputProvided))]
[JsonSerializable(typeof(OrchestrationCodeChanged))]
internal sealed partial class JobJsonContext : JsonSerializerContext;
