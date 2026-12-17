using System.Text.Json.Serialization;
using DigitalBrain;
using DigitalBrain.Contracts;
using IntoChat.OS.Modules.AI.Models;
using IntoChat.OS.Modules.AI.Resonance;
using IntoChat.OS.Modules.Apps.Spaces;
using IntoChat.OS.Modules.Flutter.Conversations;
using IntoChat.OS.Modules.Identity.Contracts;

namespace IntoChat.OS.Modules.Apps;

public static class ChatWorkspaceDefaults
{
    public const string TypeName = "chat.workspace";
    public const string DefaultKey = "default";
    public const string AppName = "ino";

    public static NeuronId Id(BrainId brain) => new(brain, TypeName, DefaultKey);
    public static NeuronId Id(string brain) => new(new BrainId(brain), TypeName, DefaultKey);
}

[GenerateSerializer, Alias("chat.thread-summary")]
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
    // Where the call the thread is in lives; a call is hosted by whoever started it, not by the thread.
    [property: Id(19), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? ActiveCallHostBrainId = null,
    // People in the thread (humans and the assistant), read from the conversation; 0 until read.
    [property: Id(20)] int MemberCount = 0,
    // The thread's canonical identity ("host|conversations/id"), the one value every path can parse.
    [property: Id(21), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Thread = null);

[GenerateSerializer, Alias("chat.model-option")]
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

[GenerateSerializer, Alias("chat.model-catalog")]
public sealed record ChatModelCatalogDto(
    [property: Id(0)] string? DefaultModelId,
    [property: Id(1)] ChatModelOptionDto[] Options);

[GenerateSerializer, Alias("chat.contact")]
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

[GenerateSerializer, Alias("chat.shelf")]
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

[GenerateSerializer, Alias("chat.call-transcript-line")]
public sealed record CallTranscriptLineDto(
    [property: Id(0)] string Speaker,
    [property: Id(1)] string Text,
    [property: Id(2)] DateTimeOffset? At = null,
    [property: Id(3)] string? SpeakerId = null);

[GenerateSerializer, Alias("chat.call-summary")]
public sealed record CallSummaryDto(
    [property: Id(0)] string RoomId,
    [property: Id(1)] string Mode,
    [property: Id(2)] int DurationSeconds,
    [property: Id(3)] string[] Participants,
    [property: Id(4)] string[] ToolsUsed,
    [property: Id(5)] CallTranscriptLineDto[] Transcript,
    [property: Id(6)] DateTimeOffset StartedAt,
    [property: Id(7)] DateTimeOffset EndedAt);

[GenerateSerializer, Alias("chat.reaction")]
public sealed record ChatReactionDto(
    [property: Id(0)] string Emoji,
    [property: Id(1)] string[] Accounts);

[GenerateSerializer, Alias("chat.message")]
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
    public GiTurnReceipt? GiReceipt { get; init; }

    [Id(19), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? ThreadRootEntryId { get; init; }

    [Id(20), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public RichEmbedDto[]? Embeds { get; init; }

    [Id(21)]
    public int ThreadReplyCount { get; init; }
}

[GenerateSerializer, Alias("chat.presence-member")]
public sealed record ChatPresenceMemberDto(
    [property: Id(0)] string Account,
    [property: Id(1)] string DisplayName,
    [property: Id(2)] bool IsOnline,
    [property: Id(3)] bool IsTyping,
    [property: Id(4)] bool IsAgent,
    [property: Id(5)] DateTimeOffset? LastSeenAt,
    [property: Id(6)] bool IsSelf = false);

[GenerateSerializer, Alias("chat.thread-page")]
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

[GenerateSerializer, Alias("chat.send-result")]
public sealed record ChatSendResultDto(
    [property: Id(0)] string ThreadId,
    [property: Id(1)] string? RunId,
    [property: Id(2)] long Revision,
    [property: Id(3)] string? ModelId);

[Signal("chat.shelf.changed")]
public sealed record ChatShelfChanged(string Action, string? ThreadId = null) : Signal;

[NeuronAlias(ChatWorkspaceDefaults.TypeName), DefaultNeuronType(ChatWorkspaceDefaults.TypeName), DefaultNeuronKey(ChatWorkspaceDefaults.DefaultKey)]
public interface IChatWorkspace
{
    [ReadOnlyCall, Interleaves]
    Task<ChatShelfDto> GetShelf(bool includeArchived = false, CancellationToken ct = default);

    [ReadOnlyCall, Interleaves]
    Task<ChatThreadPageDto> GetThread(string threadId, long sinceRevision = 0, CancellationToken ct = default);

    [ReadOnlyCall, Interleaves]
    Task<ChatPresenceMemberDto[]> GetPresence(string threadId, CancellationToken ct = default);

    Task<ChatSendResultDto> SendMessage(
        string threadId,
        string text,
        ModelId? model = null,
        AttachmentRef[]? attachments = null,
        string? clientMessageId = null,
        string? replyToEntryId = null,
        CancellationToken ct = default);

    Task EditMessage(string threadId, string entryId, string text, CancellationToken ct = default);

    Task DeleteMessage(string threadId, string entryId, CancellationToken ct = default);

    Task ReactMessage(string threadId, string entryId, string emoji, bool remove = false, CancellationToken ct = default);

    Task StopRun(string threadId, CancellationToken ct = default);

    Task<string> RegenerateReply(string threadId, string replyEntryId, CancellationToken ct = default);

    Task<ChatThreadSummaryDto> CreateInoSession(string? title = null, ModelId? model = null, CancellationToken ct = default);

    Task<ChatThreadSummaryDto> CreateDm(AccountId friendAccount, CancellationToken ct = default);

    Task<ChatThreadSummaryDto> CreateRoom(string title, AccountId[] friendAccounts, bool includeAssistant = true, CancellationToken ct = default);

    Task<ChatThreadSummaryDto> AddMembers(string threadId, AccountId[] accounts, CancellationToken ct = default);

    Task<ChatThreadSummaryDto> RemoveMember(string threadId, AccountId account, CancellationToken ct = default);

    Task<ChatThreadSummaryDto> OpenThread(string threadId, CancellationToken ct = default);

    Task RenameThread(string threadId, string title, CancellationToken ct = default);

    Task ArchiveThread(string threadId, CancellationToken ct = default);

    Task RestoreThread(string threadId, CancellationToken ct = default);

    Task<int> ClearTodaySessions(CancellationToken ct = default);

    Task SetFavourite(string threadId, bool favourite, CancellationToken ct = default);

    Task SetPinned(string threadId, bool pinned, CancellationToken ct = default);

    Task SetFolder(string threadId, string? folder, CancellationToken ct = default);

    Task MarkRead(string threadId, long revision, CancellationToken ct = default);

    Task LeaveThread(string threadId, CancellationToken ct = default);

    Task SelectModel(string threadId, ModelId model, bool makeDefault = false, CancellationToken ct = default);

    [Interleaves]
    Task SetTyping(string threadId, bool isTyping, CancellationToken ct = default);

    [Interleaves]
    Task HeartbeatPresence(string threadId, CancellationToken ct = default);
}
