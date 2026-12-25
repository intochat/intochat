using IntoChat.Access;
using IntoChat.Capabilities.Identity;
using IntoChat.Modules.AI.Models;
using IntoChat.UI;
using IntoChat.Units;
using Orleans;

namespace IntoChat.Chat.Contracts;

[GenerateSerializer, Signal("chat.shelf.read")]
public sealed record ReadChatShelf([property: Id(0)] bool IncludeArchived = false) : Signal;

[GenerateSerializer, Signal("chat.shelf.snapshot")]
public sealed record ChatShelfSnapshot([property: Id(0)] ChatShelfDto Shelf) : Signal;

[GenerateSerializer, Signal("chat.thread.read")]
public sealed record ReadChatThread([property: Id(0)] string ThreadId, [property: Id(1)] long SinceRevision = 0) : Signal;

[GenerateSerializer, Signal("chat.thread.snapshot")]
public sealed record ChatThreadSnapshot([property: Id(0)] ChatThreadPageDto Page) : Signal;

[GenerateSerializer, Signal("chat.presence.read")]
public sealed record ReadChatPresence([property: Id(0)] string ThreadId) : Signal;

[GenerateSerializer, Signal("chat.presence.snapshot")]
public sealed record ChatPresenceSnapshot([property: Id(0)] string ThreadId, [property: Id(1)] ChatPresenceMemberDto[] Members) : Signal;

[GenerateSerializer, Signal("chat.directory.list")]
public sealed record ListChatDirectory(
    [property: Id(0)] bool Archived = false,
    [property: Id(1)] int Skip = 0,
    [property: Id(2)] int Take = Threads.MaxPage,
    [property: Id(3)] ThreadKind? Kind = null) : Signal;

[GenerateSerializer, Signal("chat.directory.page")]
public sealed record ChatDirectoryPage(
    [property: Id(0)] ThreadEntry[] Entries,
    [property: Id(1)] int Total,
    [property: Id(2)] string? Current = null) : Signal;

[GenerateSerializer, Signal("chat.directory.entry.read")]
public sealed record ReadChatDirectoryEntry([property: Id(0)] string ThreadId) : Signal;

[GenerateSerializer, Signal("chat.directory.entry.snapshot")]
public sealed record ChatDirectoryEntrySnapshot([property: Id(0)] ThreadEntry? Entry) : Signal;

[GenerateSerializer, Signal("chat.directory.last-revision.read")]
public sealed record ReadChatLastRevision([property: Id(0)] NeuronId Thread) : Signal;

[GenerateSerializer, Signal("chat.directory.last-revision.snapshot")]
public sealed record ChatLastRevisionSnapshot([property: Id(0)] long Revision) : Signal;

[GenerateSerializer, Signal("chat.thread.create-session")]
public sealed record CreateChatSession([property: Id(0)] string? Title = null, [property: Id(1)] ModelId? Model = null) : Signal;

[GenerateSerializer, Signal("chat.thread.create-dm")]
public sealed record CreateChatDm([property: Id(0)] AccountId FriendAccount) : Signal;

[GenerateSerializer, Signal("chat.thread.create-room")]
public sealed record CreateChatRoom(
    [property: Id(0)] string Title,
    [property: Id(1)] AccountId[] FriendAccounts,
    [property: Id(2)] bool IncludeAssistant = true,
    [property: Id(3)] string? ThreadKey = null) : Signal;

[GenerateSerializer, Signal("chat.directory.create")]
public sealed record CreateChatDirectoryThread(
    [property: Id(0)] string Id,
    [property: Id(1)] string Title,
    [property: Id(2)] ThreadTrustPosture Posture = ThreadTrustPosture.OwnerTrusted,
    [property: Id(3)] ThreadKind Kind = ThreadKind.DirectAssistant,
    [property: Id(4)] bool? IncludeIno = null) : Signal;

[GenerateSerializer, Signal("chat.directory.created")]
public sealed record ChatDirectoryThreadCreated([property: Id(0)] ThreadEntry Entry, [property: Id(1)] NeuronId Thread) : Signal;

[GenerateSerializer, Signal("chat.thread.summary")]
public sealed record ChatThreadResult([property: Id(0)] ChatThreadSummaryDto Thread) : Signal;

[GenerateSerializer, Signal("chat.thread.configure")]
public sealed record ConfigureChatThread(
    [property: Id(0)] string ThreadId,
    [property: Id(1)] ThreadTrustPosture Posture,
    [property: Id(2)] ThreadKind Kind,
    [property: Id(3)] string? Title = null,
    [property: Id(4)] string? LeadAgentId = null) : Signal;

[GenerateSerializer, Signal("chat.thread.invite")]
public sealed record InviteChatMembers(
    [property: Id(0)] string ThreadId,
    [property: Id(1)] AccountId[] Accounts,
    [property: Id(2)] BrainId? ExplicitFriendBrain = null,
    [property: Id(3)] Role Role = Role.Editor) : Signal;

[GenerateSerializer, Signal("chat.thread.remove-member")]
public sealed record RemoveChatMember([property: Id(0)] string ThreadId, [property: Id(1)] AccountId Account) : Signal;

[GenerateSerializer, Signal("chat.thread.manage")]
public sealed record ManageChatThread(
    [property: Id(0)] string ThreadId,
    [property: Id(1)] ChatThreadAction Action,
    [property: Id(2)] string? Value = null,
    [property: Id(3)] bool Flag = false,
    [property: Id(4)] long Revision = 0) : Signal;

[GenerateSerializer, Signal("chat.thread.pin-screen")]
public sealed record PinChatScreen(
    [property: Id(0)] string ThreadId,
    [property: Id(1)] string ScreenType,
    [property: Id(2)] string ScreenKey = "default") : Signal;

[GenerateSerializer, Signal("chat.thread.act-screen")]
public sealed record ActOnChatPinnedScreen(
    [property: Id(0)] string ThreadId,
    [property: Id(1)] string ScreenType,
    [property: Id(2)] string ScreenKey,
    [property: Id(3)] Command Command) : Signal;

[GenerateSerializer, Signal("chat.thread.screen-view")]
public sealed record ChatPinnedScreenResult([property: Id(0)] PublishedView View) : Signal;

[GenerateSerializer, Signal("chat.presence.typing")]
public sealed record SetChatTyping([property: Id(0)] string ThreadId, [property: Id(1)] bool IsTyping) : Signal;

[GenerateSerializer, Signal("chat.presence.heartbeat")]
public sealed record HeartbeatChatPresence([property: Id(0)] string ThreadId) : Signal;
