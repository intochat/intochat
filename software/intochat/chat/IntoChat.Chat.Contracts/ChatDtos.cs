using System.Text.Json.Serialization;
using IntoChat.Capabilities.Identity;
using Orleans;

namespace IntoChat.Chat.Contracts;

[JsonConverter(typeof(JsonStringEnumConverter<RichEmbedKind>))]
public enum RichEmbedKind
{
    CodePatch = 0,
    SkillBundle = 1,
    CiRun = 2,
    CasFile = 3,
    PinnedScreen = 4,
    Poll = 5,
}

[GenerateSerializer, Alias("chat.contracts.rich-embed")]
public sealed record RichEmbedDto(
    [property: Id(0), JsonConverter(typeof(JsonStringEnumConverter<RichEmbedKind>))] RichEmbedKind Kind,
    [property: Id(1)] string Title,
    [property: Id(2), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Subtitle = null,
    [property: Id(3), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? TargetId = null,
    [property: Id(4), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? CasSha256 = null,
    [property: Id(5), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? PayloadJson = null,
    [property: Id(6), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? LanguageOrMime = null,
    [property: Id(7)] long? SizeBytes = null);

[GenerateSerializer, Alias("chat.contracts.conversation-invite")]
public sealed record ConversationInvite(
    [property: Id(0)] BrainId Brain,
    [property: Id(1)] ConversationId Conversation,
    [property: Id(2)] string Title,
    [property: Id(3)] AccountId By);

[GenerateSerializer, Alias("chat.contracts.thread-entry")]
public sealed record ThreadEntry(
    [property: Id(0)] string Id,
    [property: Id(1)] string Title,
    [property: Id(2)] DateTimeOffset UpdatedAt,
    [property: Id(3)] bool Archived,
    [property: Id(4)] string? ModelChoice = null,
    [property: Id(5), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] NeuronId? Thread = null,
    [property: Id(6)] ThreadTrustPosture TrustPosture = ThreadTrustPosture.OwnerTrusted,
    [property: Id(7)] ThreadKind Kind = ThreadKind.DirectAssistant,
    [property: Id(8)] long LastRevision = 0,
    [property: Id(9)] long LastReadRevision = 0,
    [property: Id(10)] int UnreadCount = 0,
    [property: Id(11)] bool IsFavourite = false,
    [property: Id(12)] bool IsPinned = false,
    [property: Id(13), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Folder = null,
    [property: Id(14)] bool IsHost = true,
    [property: Id(15), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Preview = null,
    [property: Id(16), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] bool? IncludeIno = null,
    [property: Id(17), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? ActiveCallRoomId = null,
    [property: Id(18), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? ActiveCallHostBrainId = null,
    [property: Id(19)] bool ActiveCallVideo = false);

[GenerateSerializer, Alias("chat.contracts.thread-page")]
public sealed record ThreadPage(
    [property: Id(0)] ThreadEntry[] Entries,
    [property: Id(1)] int Total);

[GenerateSerializer, Alias("chat.contracts.thread-shelf")]
public sealed record ThreadShelf(
    [property: Id(0)] ThreadEntry[] Favourites,
    [property: Id(1)] ThreadEntry[] Pinned,
    [property: Id(2)] string[] Folders,
    [property: Id(3)] ThreadEntry[] Entries,
    [property: Id(4)] int TotalUnread);

[GenerateSerializer, Alias("chat.contracts.thread-summary")]
public sealed record ChatThreadSummaryDto(
    [property: Id(0)] string Id,
    [property: Id(1)] string Title,
    [property: Id(2), JsonConverter(typeof(JsonStringEnumConverter<ThreadKind>))] ThreadKind Kind,
    [property: Id(3), JsonConverter(typeof(JsonStringEnumConverter<ThreadTrustPosture>))] ThreadTrustPosture TrustPosture,
    [property: Id(4)] DateTimeOffset UpdatedAt,
    [property: Id(5)] string? Preview,
    [property: Id(6)] int UnreadCount,
    [property: Id(7)] bool IsPinned,
    [property: Id(8)] bool IsFavourite,
    [property: Id(9)] bool Archived,
    [property: Id(10)] string? Folder,
    [property: Id(11)] bool IsHost,
    [property: Id(12)] string? ModelChoice,
    [property: Id(13)] string? HostBrainId,
    [property: Id(14)] bool CanCall,
    [property: Id(15)] string? ActiveCallRoomId,
    [property: Id(16)] bool IsMain,
    [property: Id(17)] bool IncludeIno = false,
    [property: Id(18), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? AvatarUrl = null,
    [property: Id(19), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? ActiveCallHostBrainId = null,
    [property: Id(20)] int MemberCount = 0,
    [property: Id(21), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Thread = null);

[GenerateSerializer, Alias("chat.contracts.model-option")]
public sealed record ChatModelOptionDto(
    [property: Id(0)] string Id,
    [property: Id(1)] string DisplayName,
    [property: Id(2)] string Provider,
    [property: Id(3)] bool Ready,
    [property: Id(4)] bool IsLocal,
    [property: Id(5)] bool IsDefault,
    [property: Id(6)] bool SupportsVision,
    [property: Id(7)] bool SupportsTools,
    [property: Id(8)] bool SupportsReasoning,
    [property: Id(9)] string? Reason = null);

[GenerateSerializer, Alias("chat.contracts.model-catalog")]
public sealed record ChatModelCatalogDto(
    [property: Id(0)] string? DefaultModelId,
    [property: Id(1)] ChatModelOptionDto[] Options);

[GenerateSerializer, Alias("chat.contracts.contact")]
public sealed record ChatContactDto(
    [property: Id(0)] string ContactId,
    [property: Id(1)] string Handle,
    [property: Id(2)] string DisplayName,
    [property: Id(3)] bool IsAgent,
    [property: Id(4)] string? Account,
    [property: Id(5)] string? BrainId,
    [property: Id(6)] string? DirectThreadId,
    [property: Id(7)] bool CanCall,
    [property: Id(8), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? AvatarUrl = null);

[GenerateSerializer, Alias("chat.contracts.shelf")]
public sealed record ChatShelfDto(
    [property: Id(0)] string ActiveThreadId,
    [property: Id(1)] ChatThreadSummaryDto[] Favourites,
    [property: Id(2)] ChatThreadSummaryDto[] Pinned,
    [property: Id(3)] string[] Folders,
    [property: Id(4)] ChatThreadSummaryDto[] Today,
    [property: Id(5)] ChatThreadSummaryDto[] FriendsAndRooms,
    [property: Id(6)] ChatThreadSummaryDto[] Archived,
    [property: Id(7)] int TotalUnread,
    [property: Id(8)] int PendingFriendRequestCount,
    [property: Id(9)] ChatModelCatalogDto Models,
    [property: Id(10)] ChatContactDto[]? Contacts = null);

[GenerateSerializer, Alias("chat.contracts.call-transcript-line")]
public sealed record CallTranscriptLineDto(
    [property: Id(0)] string Speaker,
    [property: Id(1)] string Text,
    [property: Id(2)] DateTimeOffset? At = null,
    [property: Id(3)] string? SpeakerId = null);

[GenerateSerializer, Alias("chat.contracts.call-summary")]
public sealed record CallSummaryDto(
    [property: Id(0)] string RoomId,
    [property: Id(1)] string Mode,
    [property: Id(2)] int DurationSeconds,
    [property: Id(3)] string[] Participants,
    [property: Id(4)] string[] ToolsUsed,
    [property: Id(5)] CallTranscriptLineDto[] Transcript,
    [property: Id(6)] DateTimeOffset StartedAt,
    [property: Id(7)] DateTimeOffset EndedAt);

[GenerateSerializer, Alias("chat.contracts.reaction")]
public sealed record ChatReactionDto(
    [property: Id(0)] string Emoji,
    [property: Id(1)] string[] Accounts);

[GenerateSerializer, Alias("chat.contracts.message")]
public sealed record ChatMessageDto(
    [property: Id(0)] string EntryId,
    [property: Id(1)] string Role,
    [property: Id(2)] string AuthorId,
    [property: Id(3)] string AuthorName,
    [property: Id(4)] string Text,
    [property: Id(5)] DateTimeOffset At,
    [property: Id(6)] string? ModelId,
    [property: Id(7)] string? ReplyToEntryId,
    [property: Id(8)] AttachmentRef[] Attachments,
    [property: Id(9)] ChatReactionDto[] Reactions,
    [property: Id(10)] DateTimeOffset? EditedAt,
    [property: Id(11)] bool Deleted,
    [property: Id(12), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] CallSummaryDto? CallSummary = null,
    [property: Id(13), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? ClientMessageId = null,
    [property: Id(14), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string[]? ToolNames = null,
    [property: Id(15), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? ErrorText = null,
    [property: Id(16)] bool IsSelf = false,
    [property: Id(17), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? AuthorAvatarUrl = null)
{
    [Id(18), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? ThreadRootEntryId { get; init; }

    [Id(19), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public RichEmbedDto[]? Embeds { get; init; }

    [Id(20)]
    public int ThreadReplyCount { get; init; }
}

[GenerateSerializer, Alias("chat.contracts.presence-member")]
public sealed record ChatPresenceMemberDto(
    [property: Id(0)] string Account,
    [property: Id(1)] string DisplayName,
    [property: Id(2)] bool IsOnline,
    [property: Id(3)] bool IsTyping,
    [property: Id(4)] bool IsAgent,
    [property: Id(5)] DateTimeOffset? LastSeenAt,
    [property: Id(6)] bool IsSelf = false);

[GenerateSerializer, Alias("chat.contracts.thread-page-dto")]
public sealed record ChatThreadPageDto(
    [property: Id(0)] ChatThreadSummaryDto Thread,
    [property: Id(1)] long Revision,
    [property: Id(2)] ChatMessageDto[] Messages,
    [property: Id(3)] bool HasActiveRun,
    [property: Id(4)] string? ActiveRunId,
    [property: Id(5)] bool Blocked,
    [property: Id(6)] string? BlockedReason,
    [property: Id(7)] SeatedAgentSummary[] SeatedAgents,
    [property: Id(8)] ChatPresenceMemberDto[] Presence,
    [property: Id(9)] string? ActiveModelId);

[GenerateSerializer, Alias("chat.contracts.send-result")]
public sealed record ChatSendResultDto(
    [property: Id(0)] string ThreadId,
    [property: Id(1)] string? RunId,
    [property: Id(2)] long Revision,
    [property: Id(3)] string? ModelId);
