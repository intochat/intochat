using System.Text.Json;
using System.Text.Json.Serialization;
using IntoChat.OS.Modules.AI.Agents.Tools;
using IntoChat.OS.Modules.AI.Attachments;
using IntoChat.OS.Modules.AI.Conversations;
using IntoChat.OS.Modules.AI.Entities;
using IntoChat.OS.Modules.AI.Memory;
using IntoChat.OS.Modules.AI.Models;
using IntoChat.OS.Modules.AI;
using IntoChat.OS.Modules.AI.Resonance;
using IntoChat.OS.Modules.Apps;
using IntoChat.OS.Modules.Apps.Tasks;
using IntoChat.OS.Modules.Behaviors;
using IntoChat.OS.Modules.Flutter.Conversations;

namespace IntoChat.OS.Modules.AI;

internal sealed record ArtCraftOpenStudioArgs([property: JsonPropertyName("app")] string App);

internal sealed record ArtCraftListStudioToolsArgs(
    [property: JsonPropertyName("app")] string App,
    [property: JsonPropertyName("filter"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Filter = null);

internal sealed record ArtCraftRunStudioToolArgs(
    [property: JsonPropertyName("app")] string App,
    [property: JsonPropertyName("toolName")] string ToolName,
    [property: JsonPropertyName("argsJson")] string ArgsJson);

internal sealed record PassengerOpenIdeArgs(
    [property: JsonPropertyName("workspacePath"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? WorkspacePath = null);

[JsonSourceGenerationOptions]
[JsonSerializable(typeof(string))]
[JsonSerializable(typeof(string[]))]
[JsonSerializable(typeof(ArtCraftOpenStudioArgs))]
[JsonSerializable(typeof(ArtCraftListStudioToolsArgs))]
[JsonSerializable(typeof(ArtCraftRunStudioToolArgs))]
[JsonSerializable(typeof(PassengerOpenIdeArgs))]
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
[JsonSerializable(typeof(AttachmentEndpoints.ChunkedInitRequest))]
[JsonSerializable(typeof(AttachmentEndpoints.ChunkedInitResponse))]
[JsonSerializable(typeof(AttachmentEndpoints.ChunkedProgressResponse))]
[JsonSerializable(typeof(ModelCard[]))]
[JsonSerializable(typeof(VramFitReport))]
[JsonSerializable(typeof(LocalModelReadinessSnapshot))]
[JsonSerializable(typeof(JarvisReadinessScorecard))]
[JsonSerializable(typeof(SleepConsolidationReport))]
[JsonSerializable(typeof(PromotedSkillMeshBundle))]
[JsonSerializable(typeof(PortableKnowledgeGraph))]
[JsonSerializable(typeof(GiReadinessSnapshot))]
[JsonSerializable(typeof(DocumentationSearchHit[]))]
[JsonSerializable(typeof(KnotObservation[]))]
[JsonSerializable(typeof(Orchestration))]
[JsonSerializable(typeof(Orchestration[]))]
[JsonSerializable(typeof(OrchestrationTask))]
[JsonSerializable(typeof(OrchestrationTaskSpec))]
[JsonSerializable(typeof(OrchestrationTaskPatch))]
[JsonSerializable(typeof(OrchestrationSteer))]
[JsonSerializable(typeof(Dictionary<string, string>), TypeInfoPropertyName = "DictionaryStringString")]
[JsonSerializable(typeof(string[]))]
internal sealed partial class AiModuleWebJsonContext : JsonSerializerContext;

[JsonSourceGenerationOptions(JsonSerializerDefaults.Web)]
[JsonSerializable(typeof(Conversations.ConversationState))]
[JsonSerializable(typeof(Flutter.Conversations.ConversationState), TypeInfoPropertyName = "ContractConversationState")]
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

[JsonSourceGenerationOptions(JsonSerializerDefaults.Web)]
[JsonSerializable(typeof(HttpSystemOne.RequestDto))]
[JsonSerializable(typeof(HttpSystemOne.QuestionDto))]
[JsonSerializable(typeof(HttpSystemOne.Response))]
[JsonSerializable(typeof(HttpSystemOne.AnswerDto))]
[JsonSerializable(typeof(HttpSystemOne.UsageDto))]
[JsonSerializable(typeof(Dictionary<string, string>), TypeInfoPropertyName = "DictionaryStringString")]
[JsonSerializable(typeof(string[]))]
internal sealed partial class SystemOneJsonContext : JsonSerializerContext;

[JsonSourceGenerationOptions(JsonSerializerDefaults.Web)]
[JsonSerializable(typeof(Dictionary<string, JsonElement>))]
internal sealed partial class SystemOneJson : JsonSerializerContext;

[JsonSourceGenerationOptions(JsonSerializerDefaults.Web)]
[JsonSerializable(typeof(string))]
[JsonSerializable(typeof(string[]))]
[JsonSerializable(typeof(JsonElement))]
[JsonSerializable(typeof(ScreenComposeFallbackResult))]
[JsonSerializable(typeof(ScreenReadFallbackResult))]
[JsonSerializable(typeof(ScreenActFallbackResult))]
[JsonSerializable(typeof(ToolSearchMatchResult))]
[JsonSerializable(typeof(ToolSearchMatchResult[]))]
[JsonSerializable(typeof(ArtCraftActivateStudioResult))]
[JsonSerializable(typeof(PassengerActivateIdeResult))]
internal sealed partial class AgentToolSetJsonContext : JsonSerializerContext;

[JsonSourceGenerationOptions(JsonSerializerDefaults.Web)]
[JsonSerializable(typeof(ZettelKnotRecord))]
[JsonSerializable(typeof(PersistedEpisodeJournalWire))]
[JsonSerializable(typeof(PersistedOverrideTriggerWire))]
[JsonSerializable(typeof(ConsciousnessDagCommit))]
[JsonSerializable(typeof(Dictionary<string, string>), TypeInfoPropertyName = "DictionaryStringString")]
[JsonSerializable(typeof(string))]
internal sealed partial class ResonanceCheckpointJsonContext : JsonSerializerContext;
