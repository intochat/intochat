using IntoChat.Sdk.AI;
using IntoChat.Sdk.AI.Compute;
using IntoChat.Sdk.AI.Models;
using IntoChat.Sdk.Identity;
using IntoChat.Sdk.Identity.Access;
using IntoChat.Sdk.AI.Agents;
using IntoChat.Sdk.AI.Knowledge;

namespace IntoChat.Software.Chat.Contracts;

[GenerateSerializer, Alias("chat.room-participant")]
public sealed record RoomParticipant(
    [property: Id(0)] AccountId Account,
    [property: Id(1)] BrainId Brain,
    [property: Id(2)] string? DisplayName = null);

[GenerateSerializer, Alias("chat.reaction")]
public sealed record ChatReactionDto(
    [property: Id(0)] string Emoji,
    [property: Id(1)] string[] Accounts);

[GenerateSerializer, Alias("chat.card-state")]
public sealed record ChatCardStateDto(
    [property: Id(0)] string CardId,
    [property: Id(1)] string Kind,
    [property: Id(2)] string Title,
    [property: Id(3)] Dictionary<string, string> Fields,
    [property: Id(4)] string Status = "Pending",
    [property: Id(5)] DateTimeOffset? AnsweredAt = null);

[GenerateSerializer, Alias("chat.hyperlink-pill")]
public sealed record ChatHyperlinkDto(
    [property: Id(0)] string Key,
    [property: Id(1)] string Label,
    [property: Id(2)] string? BrandAsset = null,
    [property: Id(3)] string? AppIcon = null,
    [property: Id(4)] string? TargetUri = null);

[GenerateSerializer, Alias("chat.tool-call")]
public sealed record ChatToolCallDto(
    [property: Id(0)] string CallId,
    [property: Id(1)] string ToolName,
    [property: Id(2)] string ArgumentsJson,
    [property: Id(3)] string Status,
    [property: Id(4)] string? OutputPreview = null);

[GenerateSerializer, Alias("chat.content-block")]
public sealed record ChatContentBlockDto(
    [property: Id(0)] string Kind,
    [property: Id(1)] string? Uri = null,
    [property: Id(2)] string? MediaType = null,
    [property: Id(3)] string? Title = null,
    [property: Id(4)] string? AppId = null,
    [property: Id(5)] string? DocumentPath = null,
    [property: Id(6)] string? Transcript = null,
    [property: Id(7)] int? DurationMs = null);

[GenerateSerializer, Alias("chat.message")]
public sealed record ChatMessageDto(
    [property: Id(0)] string EntryId,
    [property: Id(1)] string Role,
    [property: Id(2)] string AuthorId,
    [property: Id(3)] string AuthorName,
    [property: Id(4)] string Text,
    [property: Id(5)] DateTimeOffset At,
    [property: Id(6)] string? ClientMessageId = null,
    [property: Id(7)] ChatReactionDto[]? Reactions = null,
    [property: Id(8)] ChatCardStateDto[]? Cards = null,
    [property: Id(9)] string[]? AttachmentPaths = null,
    [property: Id(10)] string? ModelId = null,
    [property: Id(11)] bool Edited = false,
    [property: Id(12)] bool Deleted = false,
    [property: Id(13)] string? ThinkingText = null,
    [property: Id(14)] ChatToolCallDto[]? ToolCalls = null,
    [property: Id(15)] AgentTaskProgressDto? Progress = null,
    [property: Id(16)] ChatHyperlinkDto[]? Hyperlinks = null)
{
    [Id(17)] public int? ThinkingDurationMs { get; init; }
    [Id(18)] public ChatContentBlockDto[]? Blocks { get; init; }
    [Id(19)] public string? ReasoningProtectedData { get; init; }
    [Id(20)] public string? ErrorCode { get; init; }
    [Id(21)] public string? ErrorDetail { get; init; }
    [Id(22)] public bool IsError { get; init; }
}

[GenerateSerializer, Alias("chat.thread-summary")]
public sealed record ChatThreadSummaryDto(
    [property: Id(0)] string Id,
    [property: Id(1)] string Title,
    [property: Id(2)] ThreadKind Kind,
    [property: Id(3)] ThreadTrustPosture TrustPosture,
    [property: Id(4)] string LeadAgentHandle,
    [property: Id(5)] string[] SpecialistHandles,
    [property: Id(6)] RoomParticipant[] Participants,
    [property: Id(7)] bool IncludeRoomOnlyIno,
    [property: Id(8)] bool Pinned,
    [property: Id(9)] bool Favourite,
    [property: Id(10)] bool Archived,
    [property: Id(11)] string? Folder,
    [property: Id(12)] string? LastPreview,
    [property: Id(13)] DateTimeOffset UpdatedAt,
    [property: Id(14)] ModelId? ExplicitModel = null);

[GenerateSerializer, Alias("chat.history-snapshot")]
public sealed record ChatHistorySnapshotDto(
    [property: Id(0)] ChatThreadSummaryDto[] Threads,
    [property: Id(1)] long Revision);

[GenerateSerializer, Alias("chat.thread-page")]
public sealed record ChatThreadPageDto(
    [property: Id(0)] string ThreadId,
    [property: Id(1)] string Title,
    [property: Id(2)] ThreadKind Kind,
    [property: Id(3)] ThreadTrustPosture TrustPosture,
    [property: Id(4)] ChatMessageDto[] Messages,
    [property: Id(5)] long Revision,
    [property: Id(6)] string? ActiveRunId = null,
    [property: Id(7)] string? ActiveStreamBuffer = null,
    [property: Id(8)] string? ActiveThinkingBuffer = null,
    [property: Id(9)] ChatToolCallDto[]? ActiveToolCalls = null,
    [property: Id(10)] AgentTaskProgressDto? ActiveProgress = null,
    [property: Id(11)] ComputeQuotaNotice? ActiveQuota = null);

[GenerateSerializer, Alias("chat.post-message-command")]
public sealed record PostMessageCommand(
    [property: Id(0)] string Text,
    [property: Id(1)] string? ClientMessageId = null,
    [property: Id(2)] bool TriggerAssistant = true,
    [property: Id(3)] string[]? MentionedHandles = null,
    [property: Id(4)] string[]? AttachmentPaths = null,
    [property: Id(5)] string? CallerAccount = null,
    [property: Id(6)] string? CallerBrainId = null);

[GenerateSerializer, Alias("chat.thread-meta-init")]
public sealed record InitializeConversationCommand(
    [property: Id(0)] string Title,
    [property: Id(1)] ThreadKind Kind,
    [property: Id(2)] ThreadTrustPosture TrustPosture,
    [property: Id(3)] string OwnerBrainId,
    [property: Id(4)] string LeadAgentHandle,
    [property: Id(5)] string[] SpecialistHandles,
    [property: Id(6)] RoomParticipant[] Participants,
    [property: Id(7)] bool IncludeRoomOnlyIno,
    [property: Id(8)] ModelId? ExplicitModel = null);
