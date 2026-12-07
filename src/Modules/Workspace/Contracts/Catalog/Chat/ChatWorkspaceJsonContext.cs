using System.Text.Json;
using System.Text.Json.Serialization;
using IntoChat.OS.Modules.AI.Models;
using IntoChat.OS.Modules.Flutter.Conversations;
using IntoChat.OS.Modules.Identity.Contracts;

namespace IntoChat.OS.Modules.Apps;

[JsonSourceGenerationOptions(JsonSerializerDefaults.Web)]
[JsonSerializable(typeof(ChatThreadSummaryDto))]
[JsonSerializable(typeof(ChatThreadSummaryDto[]))]
[JsonSerializable(typeof(ChatModelOptionDto))]
[JsonSerializable(typeof(ChatModelOptionDto[]))]
[JsonSerializable(typeof(ChatModelCatalogDto))]
[JsonSerializable(typeof(ChatContactDto))]
[JsonSerializable(typeof(ChatContactDto[]))]
[JsonSerializable(typeof(ChatShelfDto))]
[JsonSerializable(typeof(CallTranscriptLineDto))]
[JsonSerializable(typeof(CallTranscriptLineDto[]))]
[JsonSerializable(typeof(CallSummaryDto))]
[JsonSerializable(typeof(ChatReactionDto))]
[JsonSerializable(typeof(ChatReactionDto[]))]
[JsonSerializable(typeof(ChatMessageDto))]
[JsonSerializable(typeof(ChatMessageDto[]))]
[JsonSerializable(typeof(ChatPresenceMemberDto))]
[JsonSerializable(typeof(ChatPresenceMemberDto[]))]
[JsonSerializable(typeof(ChatThreadPageDto))]
[JsonSerializable(typeof(ChatSendResultDto))]
[JsonSerializable(typeof(ChatShelfChanged))]
[JsonSerializable(typeof(AttachmentRef))]
[JsonSerializable(typeof(AttachmentRef[]))]
[JsonSerializable(typeof(AccountId))]
[JsonSerializable(typeof(AccountId[]))]
[JsonSerializable(typeof(ModelId))]
[JsonSerializable(typeof(SeatedAgentSummary))]
[JsonSerializable(typeof(SeatedAgentSummary[]))]
public sealed partial class ChatWorkspaceJsonContext : JsonSerializerContext;
