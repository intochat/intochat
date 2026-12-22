using System.Text.Json;
using System.Text.Json.Serialization;
using IntoChat.Capabilities.Secrets;
using IntoChat.Modules.Apps.DevBox;

namespace IntoChat.Modules.Workspace.DevBox;

[JsonSourceGenerationOptions(
    JsonSerializerDefaults.Web,
    DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    MaxDepth = 128)]
[JsonSerializable(typeof(string))]
[JsonSerializable(typeof(string[]))]
[JsonSerializable(typeof(IReadOnlyList<string>))]
[JsonSerializable(typeof(Dictionary<string, string>))]
[JsonSerializable(typeof(SealedSecret))]
[JsonSerializable(typeof(OrchestratorIpcError))]
[JsonSerializable(typeof(OrchestratorIpcEnvelopeRequest))]
[JsonSerializable(typeof(OrchestratorIpcEnvelopeResponse))]
[JsonSerializable(typeof(OrchestratorStatusRequest))]
[JsonSerializable(typeof(OrchestratorPoolStatus))]
[JsonSerializable(typeof(OrchestratorAcquireRequest))]
[JsonSerializable(typeof(OrchestratorAcquireResponse))]
[JsonSerializable(typeof(OrchestratorExecRequest))]
[JsonSerializable(typeof(OrchestratorExecResponse))]
[JsonSerializable(typeof(OrchestratorParkRequest))]
[JsonSerializable(typeof(OrchestratorParkResponse))]
[JsonSerializable(typeof(OrchestratorResumeRequest))]
[JsonSerializable(typeof(OrchestratorResumeResponse))]
[JsonSerializable(typeof(OrchestratorReleaseRequest))]
[JsonSerializable(typeof(OrchestratorReleaseResponse))]
[JsonSerializable(typeof(OrchestratorSlotFsRequest))]
[JsonSerializable(typeof(OrchestratorSlotFsResponse))]
[JsonSerializable(typeof(OrchestratorAuthUnlockRequest))]
[JsonSerializable(typeof(OrchestratorAuthUnlockResponse))]
internal sealed partial class DevContainersJsonContext : JsonSerializerContext;
