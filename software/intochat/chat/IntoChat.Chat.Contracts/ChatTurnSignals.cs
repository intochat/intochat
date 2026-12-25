using System.Text.Json.Serialization;
using IntoChat.Modules.AI.Models;
using IntoChat.UI;
using IntoChat.Units;
using Orleans;

namespace IntoChat.Chat.Contracts;

[GenerateSerializer, Signal("chat.message.send")]
public sealed record SendChatMessage(
    [property: Id(0)] string ThreadId,
    [property: Id(1)] string Text,
    [property: Id(2)] ModelId? Model = null,
    [property: Id(3)] AttachmentRef[]? Attachments = null,
    [property: Id(4)] string? ClientMessageId = null,
    [property: Id(5)] string? ReplyToEntryId = null,
    [property: Id(6)] bool AutoSeatAssistant = true,
    [property: Id(7)] bool StartTurn = true) : Signal;

[GenerateSerializer, Signal("chat.message.sent")]
public sealed record ChatMessageSent(
    [property: Id(0)] string ThreadId,
    [property: Id(1)] string? RunId,
    [property: Id(2)] long Revision,
    [property: Id(3)] string? ModelId,
    [property: Id(4)] EntryId? EntryId = null) : Signal;

[GenerateSerializer, Signal("chat.agent.turn-requested")]
public sealed record AgentTurnRequested(
    [property: Id(0)] NeuronId Thread,
    [property: Id(1)] string AgentHandle,
    [property: Id(2)] string UserMessage,
    [property: Id(3)] string? MessageId = null,
    [property: Id(4)] string? ModelId = null,
    [property: Id(5)] string? OriginPersonAccount = null) : Signal;

[GenerateSerializer, Signal("chat.agent.turn-cancelled")]
public sealed record AgentTurnCancelled(
    [property: Id(0)] NeuronId Thread,
    [property: Id(1)] string RunId) : Signal;

[GenerateSerializer, Signal("chat.turn.stop")]
public sealed record StopChatTurn([property: Id(0)] string ThreadId) : Signal;

[GenerateSerializer, Signal("chat.reply.regenerate")]
public sealed record RegenerateChatReply([property: Id(0)] string ThreadId, [property: Id(1)] string ReplyEntryId) : Signal;

[GenerateSerializer, Signal("chat.reply.post")]
public sealed record PostChatAssistantReply(
    [property: Id(0)] string ThreadId,
    [property: Id(1)] string AgentHandle,
    [property: Id(2)] string Text,
    [property: Id(3)] UiCardPayload[]? Cards = null) : Signal;

[GenerateSerializer, Signal("chat.note.post")]
public sealed record PostChatNote(
    [property: Id(0)] string ThreadId,
    [property: Id(1)] string Text,
    [property: Id(2)] string Id,
    [property: Id(3)] Visibility Visibility = Visibility.Everyone,
    [property: Id(4)] string? RunId = null) : Signal;

[GenerateSerializer, Signal("chat.call.summary")]
public sealed record PostChatCallSummary(
    [property: Id(0)] string ThreadId,
    [property: Id(1)] CallSummaryDto Summary,
    [property: Id(2)] string PostId) : Signal;

[GenerateSerializer, Signal("chat.voice.recorded")]
public sealed record RecordChatVoiceExchange(
    [property: Id(0)] string ThreadId,
    [property: Id(1)] string Heard,
    [property: Id(2)] string Reply,
    [property: Id(3)] ModelId Model,
    [property: Id(4)] string ExchangeId) : Signal;

[GenerateSerializer, Signal("chat.call.activity")]
public sealed record NotifyChatCallActivity(
    [property: Id(0)] string ThreadId,
    [property: Id(1)] string RoomId,
    [property: Id(2)] bool Active,
    [property: Id(3)] bool VideoEnabled = false,
    [property: Id(4)] string? HostBrain = null,
    [property: Id(5)] string? CallerName = null) : Signal;

[GenerateSerializer, Signal("chat.entry.edit")]
public sealed record EditChatMessage(
    [property: Id(0)] string ThreadId,
    [property: Id(1)] string EntryId,
    [property: Id(2)] string Text) : Signal;

[GenerateSerializer, Signal("chat.entry.delete")]
public sealed record DeleteChatMessage([property: Id(0)] string ThreadId, [property: Id(1)] string EntryId) : Signal;

[GenerateSerializer, Signal("chat.entry.react")]
public sealed record ReactChatMessage(
    [property: Id(0)] string ThreadId,
    [property: Id(1)] string EntryId,
    [property: Id(2)] string Emoji,
    [property: Id(3)] bool Remove = false) : Signal;

[GenerateSerializer, Signal("chat.reply.begin")]
public sealed record BeginChatReply(
    [property: Id(0)] string ThreadId,
    [property: Id(1)] string AgentHandle,
    [property: Id(2)] string? InReplyToId = null) : Signal;

[GenerateSerializer, Signal("chat.reply.started")]
public sealed record ChatReplyStarted([property: Id(0)] ReplyHandle Handle) : Signal;

[GenerateSerializer, Signal("chat.reply.delta")]
public sealed record StreamChatDelta(
    [property: Id(0)] string ThreadId,
    [property: Id(1)] string ReplyId,
    [property: Id(2)] string TextDelta) : Signal;

[GenerateSerializer, Signal("chat.reply.complete")]
public sealed record CompleteChatReply(
    [property: Id(0)] string ThreadId,
    [property: Id(1)] string ReplyId,
    [property: Id(2)] UiCardPayload[]? Cards = null,
    [property: Id(3)] string? SingleTool = null,
    [property: Id(4)] string? ModelId = null) : Signal;

[GenerateSerializer, Signal("chat.reply.fail")]
public sealed record FailChatReply(
    [property: Id(0)] string ThreadId,
    [property: Id(1)] string ReplyId,
    [property: Id(2)] string Error) : Signal;

[GenerateSerializer, Signal("chat.relay.invite")]
public sealed record RelayChatInvite(
    [property: Id(0)] NeuronId Thread,
    [property: Id(1)] string? Title = null,
    [property: Id(2)] ThreadKind? Kind = null) : Signal;

[GenerateSerializer, Signal("chat.relay.changed")]
public sealed record RelayChatRevisionChanged(
    [property: Id(0)] NeuronId Thread,
    [property: Id(1)] long Revision,
    [property: Id(2)] string? Preview = null) : Signal;

[GenerateSerializer, Signal("chat.relay.removed")]
public sealed record RelayChatRemoved([property: Id(0)] NeuronId Thread) : Signal;

[GenerateSerializer, Signal("chat.ack")]
public sealed record ChatAck(
    [property: Id(0)] string ThreadId,
    [property: Id(1)] long Revision = 0,
    [property: Id(2)] int Count = 0,
    [property: Id(3), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] ChatThreadSummaryDto? Thread = null) : Signal;
