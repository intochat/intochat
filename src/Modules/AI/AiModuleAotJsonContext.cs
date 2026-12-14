using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using IntoChat.OS.Modules.AI.Attachments;
using IntoChat.OS.Modules.AI.Calls;
using IntoChat.OS.Modules.AI.Calls.Infrastructure;
using IntoChat.OS.Modules.AI.Memory;
using IntoChat.OS.Modules.Apps.Tasks;
using IntoChat.OS.Modules.Behaviors;

namespace IntoChat.OS.Modules.AI;

internal sealed record ArtCraftOpenStudioArgs(
    [property: JsonPropertyName("app")] string App);

internal sealed record ArtCraftListStudioToolsArgs(
    [property: JsonPropertyName("app")] string App,
    [property: JsonPropertyName("filter"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Filter = null);

internal sealed record ArtCraftRunStudioToolArgs(
    [property: JsonPropertyName("app")] string App,
    [property: JsonPropertyName("toolName")] string ToolName,
    [property: JsonPropertyName("argsJson")] string ArgsJson);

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
    [property: JsonPropertyName("roomList"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] bool? RoomList,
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
    [property: JsonPropertyName("canUpdateOwnMetadata"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] bool? CanUpdateOwnMetadata = null,
    [property: JsonPropertyName("kind"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Kind = null);

internal sealed record LiveKitParticipantJwtWire(
    [property: JsonPropertyName("iss")] string Iss,
    [property: JsonPropertyName("sub")] string Sub,
    [property: JsonPropertyName("name")] string Name,
    [property: JsonPropertyName("nbf")] long Nbf,
    [property: JsonPropertyName("exp")] long Exp,
    [property: JsonPropertyName("attributes"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] Dictionary<string, string>? Attributes,
    [property: JsonPropertyName("video")] LiveKitParticipantVideoGrantWire Video);

internal sealed record CallDataStateWire(
    [property: JsonPropertyName("type")] string Type,
    [property: JsonPropertyName("state")] string State);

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

[JsonSourceGenerationOptions]
[JsonSerializable(typeof(string))]
[JsonSerializable(typeof(string[]))]
[JsonSerializable(typeof(ArtCraftOpenStudioArgs))]
[JsonSerializable(typeof(ArtCraftListStudioToolsArgs))]
[JsonSerializable(typeof(ArtCraftRunStudioToolArgs))]
[JsonSerializable(typeof(LiveKitDispatchWireRequest))]
[JsonSerializable(typeof(LiveKitDispatchMetadataWire))]
[JsonSerializable(typeof(LiveKitAdminJwtWire))]
[JsonSerializable(typeof(LiveKitParticipantJwtWire))]
[JsonSerializable(typeof(CallDataStateWire))]
[JsonSerializable(typeof(CallDataToolWire))]
[JsonSerializable(typeof(CallDataErrorWire))]
[JsonSerializable(typeof(CallDataCapabilitiesWire))]
[JsonSerializable(typeof(MemoryBatchItem))]
[JsonSerializable(typeof(MemoryEntity[]))]
[JsonSerializable(typeof(MemoryLink[]))]
[JsonSerializable(typeof(MemoryEntryRecord))]
[JsonSerializable(typeof(PersonalMemoryHit[]))]
[JsonSerializable(typeof(PersonBriefResult))]
[JsonSerializable(typeof(BehaviorProposalOutcome))]
[JsonSerializable(typeof(TaskRecord))]
[JsonSerializable(typeof(FileAttachmentStore.ChunkedUploadSession))]
internal sealed partial class AiModulePascalJsonContext : JsonSerializerContext;

[JsonSourceGenerationOptions(JsonSerializerDefaults.Web)]
[JsonSerializable(typeof(PersistedVectorRecord))]
[JsonSerializable(typeof(VectorMemoryDocument))]
[JsonSerializable(typeof(AttachmentEndpoints.ChunkedInitRequest))]
[JsonSerializable(typeof(AttachmentEndpoints.ChunkedInitResponse))]
[JsonSerializable(typeof(AttachmentEndpoints.ChunkedProgressResponse))]
[JsonSerializable(typeof(Calls.Presentation.JoinCallRequest))]
[JsonSerializable(typeof(Calls.Presentation.LeaveCallRequest))]
[JsonSerializable(typeof(Calls.Presentation.SummonInoRequest))]
[JsonSerializable(typeof(Calls.Presentation.SyncCallsRequest))]
[JsonSerializable(typeof(Calls.Presentation.CreateInviteRequest))]
[JsonSerializable(typeof(Calls.Presentation.JoinByInviteRequest))]
[JsonSerializable(typeof(Calls.Presentation.StartCallRequest))]
[JsonSerializable(typeof(Calls.Application.RoomJoinToken))]
[JsonSerializable(typeof(Calls.Application.CallInviteTicket))]
[JsonSerializable(typeof(Calls.Application.CallRoomStatus))]
[JsonSerializable(typeof(Calls.Domain.CallLaunchPlan))]
[JsonSerializable(typeof(Calls.Domain.VoiceReadiness))]
[JsonSerializable(typeof(Calls.Application.AgentDispatchResult))]
[JsonSerializable(typeof(Calls.Application.CallArchiveSyncResult))]
[JsonSerializable(typeof(Calls.CallArchiveItem[]))]
[JsonSerializable(typeof(Calls.CallRecordDto))]
[JsonSerializable(typeof(Calls.CallRecordDto[]))]
[JsonSerializable(typeof(Calls.CallTranscriptLine[]))]
[JsonSerializable(typeof(Models.ModelCard[]))]
[JsonSerializable(typeof(Resonance.JarvisReadinessScorecard))]
[JsonSerializable(typeof(Resonance.SleepConsolidationReport))]
[JsonSerializable(typeof(Resonance.PromotedSkillMeshBundle))]
[JsonSerializable(typeof(Resonance.GiDojoSessionRequest))]
[JsonSerializable(typeof(Resonance.GiDojoSessionStatus))]
[JsonSerializable(typeof(Resonance.GiReadinessSnapshot))]
[JsonSerializable(typeof(Dictionary<string, string>))]
[JsonSerializable(typeof(string[]))]
internal sealed partial class AiModuleWebJsonContext : JsonSerializerContext;

internal static class AiToolArgumentsJson
{
    public static string SerializeObjectMap(IEnumerable<KeyValuePair<string, object?>>? payload, bool camelCaseKeys = false)
    {
        if (payload is null)
        {
            return "{}";
        }

        using var stream = new MemoryStream();
        using (var writer = new Utf8JsonWriter(stream))
        {
            writer.WriteStartObject();
            foreach (var (key, val) in payload)
            {
                var propName = camelCaseKeys && key.Length > 0 && char.IsUpper(key[0])
                    ? JsonNamingPolicy.CamelCase.ConvertName(key)
                    : key;
                writer.WritePropertyName(propName);
                WriteDynamicValue(writer, val);
            }

            writer.WriteEndObject();
        }

        return Encoding.UTF8.GetString(stream.ToArray());
    }

    public static Dictionary<string, object?>? DeserializeObjectMap(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return null;
        }

        using var doc = JsonDocument.Parse(json);
        if (doc.RootElement.ValueKind != JsonValueKind.Object)
        {
            return null;
        }

        var map = new Dictionary<string, object?>(StringComparer.Ordinal);
        foreach (var prop in doc.RootElement.EnumerateObject())
        {
            map[prop.Name] = ReadDynamicElement(prop.Value);
        }

        return map;
    }

    private static object? ReadDynamicElement(JsonElement elem)
        => elem.ValueKind switch
        {
            JsonValueKind.Null or JsonValueKind.Undefined => null,
            JsonValueKind.True => true,
            JsonValueKind.False => false,
            JsonValueKind.String => elem.GetString(),
            JsonValueKind.Number => elem.TryGetInt64(out var l) ? (l is >= int.MinValue and <= int.MaxValue ? (int)l : l) : elem.GetDouble(),
            _ => elem.Clone(),
        };

    private static void WriteDynamicValue(Utf8JsonWriter writer, object? val)
    {
        switch (val)
        {
            case null:
                writer.WriteNullValue();
                break;
            case string s:
                writer.WriteStringValue(s);
                break;
            case bool b:
                writer.WriteBooleanValue(b);
                break;
            case int i:
                writer.WriteNumberValue(i);
                break;
            case long l:
                writer.WriteNumberValue(l);
                break;
            case short s:
                writer.WriteNumberValue(s);
                break;
            case byte b:
                writer.WriteNumberValue(b);
                break;
            case float f:
                if (float.IsFinite(f)) { writer.WriteNumberValue(f); } else { writer.WriteStringValue(f.ToString(CultureInfo.InvariantCulture)); }
                break;
            case double d:
                if (double.IsFinite(d)) { writer.WriteNumberValue(d); } else { writer.WriteStringValue(d.ToString(CultureInfo.InvariantCulture)); }
                break;
            case decimal m:
                writer.WriteNumberValue(m);
                break;
            case Guid g:
                writer.WriteStringValue(g);
                break;
            case DateTimeOffset dto:
                writer.WriteStringValue(dto);
                break;
            case DateTime dt:
                writer.WriteStringValue(dt);
                break;
            case Enum e:
                writer.WriteStringValue(e.ToString());
                break;
            case JsonElement elem:
                elem.WriteTo(writer);
                break;
            case JsonNode node:
                node.WriteTo(writer);
                break;
            case IReadOnlyDictionary<string, object?> roDict:
                writer.WriteStartObject();
                foreach (var (k, v) in roDict)
                {
                    writer.WritePropertyName(k);
                    WriteDynamicValue(writer, v);
                }

                writer.WriteEndObject();
                break;
            case System.Collections.IDictionary dict:
                writer.WriteStartObject();
                foreach (System.Collections.DictionaryEntry entry in dict)
                {
                    writer.WritePropertyName(Convert.ToString(entry.Key, CultureInfo.InvariantCulture) ?? string.Empty);
                    WriteDynamicValue(writer, entry.Value);
                }

                writer.WriteEndObject();
                break;
            case System.Collections.IEnumerable seq:
                writer.WriteStartArray();
                foreach (var item in seq)
                {
                    WriteDynamicValue(writer, item);
                }

                writer.WriteEndArray();
                break;
            default:
                writer.WriteStringValue(Convert.ToString(val, CultureInfo.InvariantCulture) ?? string.Empty);
                break;
        }
    }
}
