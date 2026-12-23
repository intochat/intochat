using System.Text.Json.Serialization;
using DigitalBrain;
using IntoChat.Capabilities.Identity;
using IntoChat.Components;
using IntoChat.Modules.AI.Agents;
using IntoChat.Modules.AI.Models;
using IntoChat.UI;
using IntoChat.Units;

namespace IntoChat.Chat;

[Signal("chat.shelf.read")]
public sealed record ReadChatShelf(bool IncludeArchived = false) : Signal;

[Signal("chat.shelf.snapshot")]
public sealed record ChatShelfSnapshot(ChatShelfDto Shelf) : Signal;

[Signal("chat.thread.read")]
public sealed record ReadChatThread(string ThreadId, long SinceRevision = 0) : Signal;

[Signal("chat.thread.snapshot")]
public sealed record ChatThreadSnapshot(ChatThreadPageDto Page) : Signal;

[Signal("chat.conversation.read")]
public sealed record ReadChatConversation(string ThreadId, long? SinceRevision = null) : Signal;

[Signal("chat.conversation.snapshot")]
public sealed record ChatConversationSnapshot(ConversationView View) : Signal;

[Signal("chat.presence.read")]
public sealed record ReadChatPresence(string ThreadId) : Signal;

[Signal("chat.presence.snapshot")]
public sealed record ChatPresenceSnapshot(string ThreadId, ChatPresenceMemberDto[] Members) : Signal;

[Signal("chat.directory.list")]
public sealed record ListChatDirectory(bool Archived = false, int Skip = 0, int Take = Threads.MaxPage, ThreadKind? Kind = null) : Signal;

[Signal("chat.directory.page")]
public sealed record ChatDirectoryPage(ThreadEntry[] Entries, int Total, string? Current = null) : Signal;

[Signal("chat.directory.entry.read")]
public sealed record ReadChatDirectoryEntry(string ThreadId) : Signal;

[Signal("chat.directory.entry.snapshot")]
public sealed record ChatDirectoryEntrySnapshot(ThreadEntry? Entry) : Signal;

[Signal("chat.directory.last-revision.read")]
public sealed record ReadChatLastRevision(NeuronId Thread) : Signal;

[Signal("chat.directory.last-revision.snapshot")]
public sealed record ChatLastRevisionSnapshot(long Revision) : Signal;

[Signal("chat.thread.seated-agent.read")]
public sealed record ReadChatSeatedAgent(string ThreadId, string AgentId) : Signal;

[Signal("chat.thread.seated-agent.snapshot")]
public sealed record ChatSeatedAgentSnapshot(AgentDefinition? Definition) : Signal;

[Signal("chat.message.send")]
public sealed record SendChatMessage(
    string ThreadId,
    string Text,
    ModelId? Model = null,
    AttachmentRef[]? Attachments = null,
    string? ClientMessageId = null,
    string? ReplyToEntryId = null,
    bool AutoSeatAssistant = true,
    bool StartTurn = true) : Signal;

[Signal("chat.message.sent")]
public sealed record ChatMessageSent(
    string ThreadId,
    string? RunId,
    long Revision,
    string? ModelId,
    EntryId? EntryId = null) : Signal;

[Signal("chat.turn.stop")]
public sealed record StopChatTurn(string ThreadId) : Signal;

[Signal("chat.reply.regenerate")]
public sealed record RegenerateChatReply(string ThreadId, string ReplyEntryId) : Signal;

[Signal("chat.reply.post")]
public sealed record PostChatAssistantReply(
    string ThreadId,
    string AgentHandle,
    string Text,
    UiCardPayload[]? Cards = null) : Signal;

[Signal("chat.note.post")]
public sealed record PostChatNote(
    string ThreadId,
    string Text,
    string Id,
    Visibility Visibility = Visibility.Everyone,
    string? RunId = null) : Signal;

[Signal("chat.call.summary")]
public sealed record PostChatCallSummary(string ThreadId, CallSummaryDto Summary, string PostId) : Signal;

[Signal("chat.voice.recorded")]
public sealed record RecordChatVoiceExchange(
    string ThreadId,
    string Heard,
    string Reply,
    ModelId Model,
    string ExchangeId) : Signal;

[Signal("chat.call.activity")]
public sealed record NotifyChatCallActivity(
    string ThreadId,
    string RoomId,
    bool Active,
    bool VideoEnabled = false,
    string? HostBrain = null,
    string? CallerName = null) : Signal;

[Signal("chat.entry.edit")]
public sealed record EditChatMessage(string ThreadId, string EntryId, string Text) : Signal;

[Signal("chat.entry.delete")]
public sealed record DeleteChatMessage(string ThreadId, string EntryId) : Signal;

[Signal("chat.entry.react")]
public sealed record ReactChatMessage(string ThreadId, string EntryId, string Emoji, bool Remove = false) : Signal;

[Signal("chat.thread.create-session")]
public sealed record CreateChatSession(string? Title = null, ModelId? Model = null) : Signal;

[Signal("chat.thread.create-dm")]
public sealed record CreateChatDm(AccountId FriendAccount) : Signal;

[Signal("chat.thread.create-room")]
public sealed record CreateChatRoom(
    string Title,
    AccountId[] FriendAccounts,
    bool IncludeAssistant = true,
    string? ThreadKey = null) : Signal;

[Signal("chat.directory.create")]
public sealed record CreateChatDirectoryThread(
    string Id,
    string Title,
    ThreadTrustPosture Posture = ThreadTrustPosture.OwnerTrusted,
    ThreadKind Kind = ThreadKind.DirectAssistant,
    bool? IncludeIno = null) : Signal;

[Signal("chat.directory.created")]
public sealed record ChatDirectoryThreadCreated(ThreadEntry Entry, NeuronId Thread) : Signal;

[Signal("chat.thread.summary")]
public sealed record ChatThreadResult(ChatThreadSummaryDto Thread) : Signal;

[Signal("chat.thread.configure")]
public sealed record ConfigureChatThread(
    string ThreadId,
    ThreadTrustPosture Posture,
    ThreadKind Kind,
    string? Title = null,
    string? LeadAgentId = null) : Signal;

[Signal("chat.thread.seat-agent")]
public sealed record SeatChatAgent(string ThreadId, string AgentId, AgentDefinition Definition) : Signal;

[Signal("chat.thread.invite")]
public sealed record InviteChatMembers(
    string ThreadId,
    AccountId[] Accounts,
    BrainId? ExplicitFriendBrain = null,
    Role Role = Role.Editor) : Signal;

[Signal("chat.thread.remove-member")]
public sealed record RemoveChatMember(string ThreadId, AccountId Account) : Signal;

[Signal("chat.thread.manage")]
public sealed record ManageChatThread(
    string ThreadId,
    ChatThreadAction Action,
    string? Value = null,
    bool Flag = false,
    long Revision = 0) : Signal;

[Signal("chat.thread.pin-screen")]
public sealed record PinChatScreen(string ThreadId, string ScreenType, string ScreenKey = "default") : Signal;

[Signal("chat.thread.act-screen")]
public sealed record ActOnChatPinnedScreen(
    string ThreadId,
    string ScreenType,
    string ScreenKey,
    Command Command) : Signal;

[Signal("chat.thread.screen-view")]
public sealed record ChatPinnedScreenResult(PublishedView View) : Signal;

[Signal("chat.presence.typing")]
public sealed record SetChatTyping(string ThreadId, bool IsTyping) : Signal;

[Signal("chat.presence.heartbeat")]
public sealed record HeartbeatChatPresence(string ThreadId) : Signal;

[Signal("chat.reply.begin")]
public sealed record BeginChatReply(string ThreadId, string AgentHandle, string? InReplyToId = null) : Signal;

[Signal("chat.reply.started")]
public sealed record ChatReplyStarted(ReplyHandle Handle) : Signal;

[Signal("chat.reply.delta")]
public sealed record StreamChatDelta(string ThreadId, string ReplyId, string TextDelta) : Signal;

[Signal("chat.reply.complete")]
public sealed record CompleteChatReply(
    string ThreadId,
    string ReplyId,
    UiCardPayload[]? Cards = null,
    string? SingleTool = null,
    string? ModelId = null) : Signal;

[Signal("chat.reply.fail")]
public sealed record FailChatReply(string ThreadId, string ReplyId, string Error) : Signal;

[Signal("chat.relay.invite")]
public sealed record RelayChatInvite(NeuronId Thread, string? Title = null, ThreadKind? Kind = null) : Signal;

[Signal("chat.relay.conversation-invite")]
public sealed record RelayChatConversationInvite(ConversationInvite Invite) : Signal;

[Signal("chat.relay.changed")]
public sealed record RelayChatRevisionChanged(NeuronId Thread, long Revision, string? Preview = null) : Signal;

[Signal("chat.relay.removed")]
public sealed record RelayChatRemoved(NeuronId Thread) : Signal;

[Signal("chat.relay.call-activity")]
public sealed record RelayChatCallActivity(
    NeuronId Thread, string RoomId, bool Active, bool VideoEnabled = false,
    string? HostBrain = null, string? CallerName = null) : Signal;

[Signal("chat.ack")]
public sealed record ChatAck(
    string ThreadId, long Revision = 0, int Count = 0,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] ChatThreadSummaryDto? Thread = null) : Signal;
