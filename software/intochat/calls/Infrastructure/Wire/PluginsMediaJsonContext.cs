using IntoChat.Software.Calls.Infrastructure.Voice;
using System.Text.Json;
using System.Text.Json.Serialization;
using IntoChat.Software.Calls.Application;
using IntoChat.Software.Calls.Domain;
using IntoChat.Software.Calls.Infrastructure;
using IntoChat.Software.Calls.Infrastructure.Media;
using IntoChat.Software.Calls.Infrastructure.Wire;
using IntoChat.Software.Calls.Presentation;
using IntoChat.Sdk.AI.Voice;

namespace IntoChat.Software.Calls.Infrastructure.Wire;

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
[JsonSerializable(typeof(IntoChat.Software.Calls.Contracts.CallArchiveItem[]))]
[JsonSerializable(typeof(IntoChat.Software.Calls.Contracts.CallRecordDto))]
[JsonSerializable(typeof(CallArchiveSyncResult))]
[JsonSerializable(typeof(CallTranscriptLine[]))]
[JsonSerializable(typeof(IntoChat.Software.Calls.Contracts.CallTranscriptLine[]), TypeInfoPropertyName = "ArchiveCallTranscriptLineArray")]
[JsonSerializable(typeof(IntoChat.Software.Calls.Contracts.CallTranscriptLine), TypeInfoPropertyName = "ArchiveCallTranscriptLine")]
[JsonSerializable(typeof(InoCursorPacket))]
[JsonSerializable(typeof(InoActionDecisionPacket))]
[JsonSerializable(typeof(MeshWebRtcSignalEnvelope))]
[JsonSerializable(typeof(MeshWebRtcSignalEnvelope[]))]
[JsonSerializable(typeof(IntoChat.Sdk.Cloud.Compute.RtcTokenRequest))]
[JsonSerializable(typeof(IntoChat.Sdk.Cloud.Compute.RtcTokenResponse))]
[JsonSerializable(typeof(TalkEvent))]
internal sealed partial class PluginsMediaJsonContext : JsonSerializerContext;
