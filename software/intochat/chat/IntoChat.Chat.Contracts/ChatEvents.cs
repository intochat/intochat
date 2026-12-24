using System.Text.Json.Serialization;

namespace IntoChat.Chat.Contracts;

[Signal("chat.shelf.changed")]
public sealed record ChatShelfChanged(string Action, string? ThreadId = null) : Signal;

[Signal("ui.chat-index-changed")]
public sealed record ThreadDirectoryChanged(
    string Name,
    long Revision,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] NeuronId? Thread = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Action = null) : Signal;

[Signal("social.rooms.room-changed")]
public sealed record ThreadRevisionChanged(NeuronId Thread, long Revision) : Signal;

[Signal("conversation.changed")]
public sealed record ConversationChanged(ConversationId Id, long Revision) : Signal
{
    public string? ActivityText { get; init; }

    public string? LatestLine { get; init; }
}

[Signal("conversation.user-message-posted")]
public sealed record UserMessagePosted(
    ConversationId Id,
    EntryId EntryId,
    string Text,
    string AuthorAccount,
    ThreadTrustPosture TrustPosture,
    long Revision,
    AttachmentRef[]? Attachments = null,
    string? ClientMessageId = null,
    string? TargetAgentHandle = null,
    string? ModelId = null) : Signal;

[Signal("conversation.assistant-reply-posted")]
public sealed record AssistantReplyPosted(
    ConversationId Id,
    EntryId EntryId,
    string ReplyId,
    string AgentHandle,
    string Text,
    long Revision,
    UiCardPayload[]? Cards = null) : Signal;

[Signal("chat.reply.completed")]
public sealed record ChatReplyCompleted(
    string ThreadId,
    string ReplyId,
    string AgentHandle,
    string FullText) : Signal;

[Signal("conversation.text-delta"), EphemeralSignal]
public sealed record TextDelta(ConversationId Id, EntryId Entry, string Delta) : Signal
{
    public int At { get; init; }
}

[Signal("conversation.typing"), EphemeralSignal]
public sealed record ConversationTyping(ConversationId Id, string Account, bool IsTyping) : Signal;

[Signal("conversation.reply-requested")]
public sealed record ReplyRequested(
    ConversationId Id,
    EntryId Entry,
    string Text,
    string RunId,
    string AgentId) : Signal;

[Signal("conversation.direct-reply-requested")]
public sealed record DirectAssistantReplyRequested(
    ConversationId Id,
    EntryId EntryId,
    string Text,
    string? SystemContext = null,
    string? ModelId = null,
    string? ConversationKey = null) : Signal;

[Signal("conversation.experience-routed")]
public sealed record ExperienceRequestRouted(
    ConversationId Id,
    EntryId EntryId,
    string ExperienceId,
    string Text) : Signal;
