using System.Text.Json.Serialization;
using IntoChat.OS.Modules.AI.Calls.Application;
using IntoChat.OS.Modules.AI.Calls.Domain;
using IntoChat.OS.Modules.AI.Calls.Infrastructure;
using IntoChat.OS.Modules.AI.Calls.Presentation;
using IntoChat.OS.Modules.AI.Voice;

namespace IntoChat.OS.Modules.AI.Calls.Infrastructure;

internal sealed record LiveKitDispatchWireRequest(
    [property: JsonPropertyName("agent_name")] string AgentName,
    [property: JsonPropertyName("room")] string Room,
    [property: JsonPropertyName("metadata")] string Metadata);

internal sealed record LiveKitDispatchMetadataWire(
    [property: JsonPropertyName("brainId")] string BrainId,
    [property: JsonPropertyName("conversationId")] string ConversationId,
    [property: JsonPropertyName("roomId")] string RoomId,
    [property: JsonPropertyName("includeIno")] bool IncludeIno,
    [property: JsonPropertyName("videoEnabled")] bool VideoEnabled,
    [property: JsonPropertyName("modelId")] string? ModelId,
    [property: JsonPropertyName("realtimeModel")] string? RealtimeModel,
    [property: JsonPropertyName("voice")] string? Voice);

internal sealed record LiveKitAdminVideoGrantWire(
    [property: JsonPropertyName("roomAdmin")] bool RoomAdmin,
    [property: JsonPropertyName("roomCreate")] bool RoomCreate,
    [property: JsonPropertyName("roomList")] bool? RoomList,
    [property: JsonPropertyName("room")] string Room);

internal sealed record LiveKitAdminJwtWire(
    [property: JsonPropertyName("iss")] string Iss,
    [property: JsonPropertyName("nbf")] long Nbf,
    [property: JsonPropertyName("exp")] long Exp,
    [property: JsonPropertyName("video")] LiveKitAdminVideoGrantWire Video);

internal sealed record LiveKitParticipantVideoGrantWire(
    [property: JsonPropertyName("roomJoin")] bool RoomJoin,
    [property: JsonPropertyName("room")] string Room,
    [property: JsonPropertyName("canPublish")] bool CanPublish,
    [property: JsonPropertyName("canSubscribe")] bool CanSubscribe,
    [property: JsonPropertyName("canPublishData")] bool CanPublishData,
    [property: JsonPropertyName("canUpdateOwnMetadata")] bool? CanUpdateOwnMetadata = null,
    [property: JsonPropertyName("kind")] string? Kind = null);

internal sealed record LiveKitParticipantJwtWire(
    [property: JsonPropertyName("iss")] string Iss,
    [property: JsonPropertyName("sub")] string Sub,
    [property: JsonPropertyName("name")] string Name,
    [property: JsonPropertyName("nbf")] long Nbf,
    [property: JsonPropertyName("exp")] long Exp,
    [property: JsonPropertyName("attributes")] Dictionary<string, string>? Attributes,
    [property: JsonPropertyName("video")] LiveKitParticipantVideoGrantWire Video);

internal sealed record CallDataStateWire(
    [property: JsonPropertyName("type")] string Type,
    [property: JsonPropertyName("state")] string State,
    [property: JsonPropertyName("turnEpoch")] int? TurnEpoch = null);

internal sealed record CallDataToolWire(
    [property: JsonPropertyName("type")] string Type,
    [property: JsonPropertyName("callId")] string CallId,
    [property: JsonPropertyName("name")] string Name,
    [property: JsonPropertyName("status")] string Status,
    [property: JsonPropertyName("label")] string Label);

internal sealed record CallDataErrorWire(
    [property: JsonPropertyName("type")] string Type,
    [property: JsonPropertyName("message")] string Message);

internal sealed record CallDataCapabilitiesWire(
    [property: JsonPropertyName("type")] string Type,
    [property: JsonPropertyName("answer")] bool Answer,
    [property: JsonPropertyName("captions")] bool Captions,
    [property: JsonPropertyName("answerReason")] string? AnswerReason);

internal sealed record CallErrorResponse([property: JsonPropertyName("error")] string Error);

namespace IntoChat.OS.Modules.AI.Media
{
    [JsonSourceGenerationOptions(
        JsonSerializerDefaults.Web,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull)]
    [JsonSerializable(typeof(LiveKitDispatchWireRequest))]
    [JsonSerializable(typeof(LiveKitDispatchMetadataWire))]
    [JsonSerializable(typeof(LiveKitAdminJwtWire))]
    [JsonSerializable(typeof(LiveKitParticipantJwtWire))]
    [JsonSerializable(typeof(CallDataStateWire))]
    [JsonSerializable(typeof(CallDataToolWire))]
    [JsonSerializable(typeof(CallDataErrorWire))]
    [JsonSerializable(typeof(CallDataCapabilitiesWire))]
    [JsonSerializable(typeof(CallErrorResponse))]
    [JsonSerializable(typeof(JoinCallRequest))]
    [JsonSerializable(typeof(SyncCallsRequest))]
    [JsonSerializable(typeof(SummonInoRequest))]
    [JsonSerializable(typeof(LeaveCallRequest))]
    [JsonSerializable(typeof(StartCallRequest))]
    [JsonSerializable(typeof(CreateInviteRequest))]
    [JsonSerializable(typeof(JoinByInviteRequest))]
    [JsonSerializable(typeof(RoomJoinToken))]
    [JsonSerializable(typeof(CallInviteTicket))]
    [JsonSerializable(typeof(CallRoomStatus))]
    [JsonSerializable(typeof(CallLaunchPlan))]
    [JsonSerializable(typeof(VoiceReadiness))]
    [JsonSerializable(typeof(AgentDispatchResult))]
    [JsonSerializable(typeof(CallArchiveItem[]))]
    [JsonSerializable(typeof(CallRecordDto))]
    [JsonSerializable(typeof(CallArchiveSyncResult))]
    [JsonSerializable(typeof(CallTranscriptLine[]))]
    [JsonSerializable(typeof(InoCursorPacket))]
    [JsonSerializable(typeof(InoActionDecisionPacket))]
    [JsonSerializable(typeof(MeshWebRtcSignalEnvelope))]
    [JsonSerializable(typeof(MeshWebRtcSignalEnvelope[]))]
    [JsonSerializable(typeof(TalkEvent))]
    [JsonSerializable(typeof(SpeechRequest))]
    [JsonSerializable(typeof(TranscriptionResponse))]
    [JsonSerializable(typeof(TalkTicketRequest))]
    [JsonSerializable(typeof(TalkTicketResponse))]
    internal sealed partial class PluginsMediaJsonContext : JsonSerializerContext;
}
