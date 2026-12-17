using System.Text.Json;
using System.Text.Json.Serialization;
using IntoChat.OS.Modules.Apps;
using IntoChat.OS.Modules.Flutter.Conversations;

namespace IntoChat.OS.Modules.AI.Conversations;

[JsonSourceGenerationOptions(JsonSerializerDefaults.Web)]
[JsonSerializable(typeof(ConversationState))]
[JsonSerializable(typeof(IntoChat.OS.Modules.Flutter.Conversations.ConversationState), TypeInfoPropertyName = "ContractConversationState")]
[JsonSerializable(typeof(ConversationView))]
[JsonSerializable(typeof(ConversationEntry))]
[JsonSerializable(typeof(CallSummaryDto))]
[JsonSerializable(typeof(CallTranscriptLineDto))]
[JsonSerializable(typeof(ReplyHandle))]
[JsonSerializable(typeof(TurnSlice))]
[JsonSerializable(typeof(UiCardPayload))]
[JsonSerializable(typeof(ConversationChanged))]
[JsonSerializable(typeof(ConversationTyping))]
[JsonSerializable(typeof(UserMessagePosted))]
[JsonSerializable(typeof(AssistantReplyPosted))]
[JsonSerializable(typeof(TextDelta))]
[JsonSerializable(typeof(ReplyRequested))]
[JsonSerializable(typeof(DirectAssistantReplyRequested))]
[JsonSerializable(typeof(ExperienceRequestRouted))]
[JsonSerializable(typeof(ConversationLogPage))]
[JsonSerializable(typeof(ConversationLogPageRef))]
[JsonSerializable(typeof(ConversationLogPageRef[]))]
internal sealed partial class ConversationJsonContext : JsonSerializerContext;
