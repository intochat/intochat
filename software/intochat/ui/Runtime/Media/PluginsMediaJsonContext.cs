using System.Text.Json.Serialization;
using IntoChat.Modules.AI.Calls.Application;
using IntoChat.Modules.AI.Calls.Domain;
using IntoChat.Modules.AI.Calls.Infrastructure;
using IntoChat.Modules.AI.Calls.Presentation;
using IntoChat.Modules.AI.Voice;

namespace IntoChat.Modules.AI.Media;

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
[JsonSerializable(typeof(IntoChat.Modules.AI.Calls.CallArchiveItem[]))]
[JsonSerializable(typeof(IntoChat.Modules.AI.Calls.CallRecordDto))]
[JsonSerializable(typeof(CallArchiveSyncResult))]
[JsonSerializable(typeof(CallTranscriptLine[]))]
[JsonSerializable(typeof(IntoChat.Modules.AI.Calls.CallTranscriptLine[]), TypeInfoPropertyName = "ArchiveCallTranscriptLineArray")]
[JsonSerializable(typeof(IntoChat.Modules.AI.Calls.CallTranscriptLine), TypeInfoPropertyName = "ArchiveCallTranscriptLine")]
[JsonSerializable(typeof(InoCursorPacket))]
[JsonSerializable(typeof(InoActionDecisionPacket))]
[JsonSerializable(typeof(MeshWebRtcSignalEnvelope))]
[JsonSerializable(typeof(MeshWebRtcSignalEnvelope[]))]
[JsonSerializable(typeof(IntoChat.Sdk.Wire.Compute.RtcTokenRequest))]
[JsonSerializable(typeof(IntoChat.Sdk.Wire.Compute.RtcTokenResponse))]
[JsonSerializable(typeof(TalkEvent))]
[JsonSerializable(typeof(SpeechRequest))]
[JsonSerializable(typeof(TranscriptionResponse))]
[JsonSerializable(typeof(TalkTicketRequest))]
[JsonSerializable(typeof(TalkTicketResponse))]
internal sealed partial class PluginsMediaJsonContext : JsonSerializerContext;
