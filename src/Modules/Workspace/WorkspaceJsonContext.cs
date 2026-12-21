using System.Text.Json;
using System.Text.Json.Serialization;
using DigitalBrain.Capabilities.Secrets;
using IntoChat.OS.Modules.Apps.DevBox;
using IntoChat.OS.Modules.Apps.Session;
using IntoChat.OS.Modules.Apps.Swarm;
using IntoChat.OS.Modules.Workspace.DevBox;

namespace IntoChat.OS.Modules.Apps;

[JsonSourceGenerationOptions(
    JsonSerializerDefaults.Web,
    DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    MaxDepth = 128)]
[JsonSerializable(typeof(string))]
[JsonSerializable(typeof(string[]))]
[JsonSerializable(typeof(IReadOnlyList<string>))]
[JsonSerializable(typeof(Dictionary<string, string>))]
[JsonSerializable(typeof(AppBundle))]
[JsonSerializable(typeof(AppManifest))]
[JsonSerializable(typeof(AppInstallRequest))]
[JsonSerializable(typeof(AppPackage))]
[JsonSerializable(typeof(SandboxDispatchResult))]
[JsonSerializable(typeof(OverwriteAnswer))]
[JsonSerializable(typeof(DigestFileWire))]
[JsonSerializable(typeof(DigestEnvelopeWire))]
[JsonSerializable(typeof(SkillInstallPayload))]
[JsonSerializable(typeof(PublicHandleProfileView))]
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
[JsonSerializable(typeof(OtlpErrorWire))]
[JsonSerializable(typeof(OtlpTracesRequestWire))]
[JsonSerializable(typeof(OtlpLogsRequestWire))]
[JsonSerializable(typeof(DevBoxAgentRequest))]
[JsonSerializable(typeof(DevBoxAgentResponse))]
[JsonSerializable(typeof(CodebaseSessionInfo))]
[JsonSerializable(typeof(AppSnapshot))]
[JsonSerializable(typeof(AppState))]
[JsonSerializable(typeof(AppPublication))]
[JsonSerializable(typeof(AppOrigin))]
[JsonSerializable(typeof(AppInstallReceipt))]
[JsonSerializable(typeof(SwarmScreenState))]
[JsonSerializable(typeof(SwarmSelectTab))]
[JsonSerializable(typeof(SwarmScrubSeq))]
[JsonSerializable(typeof(SwarmRefresh))]
internal sealed partial class WorkspaceJsonContext : JsonSerializerContext;

[JsonSourceGenerationOptions(JsonSerializerDefaults.Web)]
[JsonSerializable(typeof(Dictionary<string, string>))]
[JsonSerializable(typeof(DigitalBrain.Runtime.Http.Storage.UploadTicket))]
[JsonSerializable(typeof(DigitalBrain.Runtime.Http.Storage.StorageContentEndpoints.StorageTicketBody))]
internal sealed partial class StorageHttpJsonContext : JsonSerializerContext;

internal sealed record SkillInstallPayload(string Source, string Feature);
