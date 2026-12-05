using DigitalBrain;

namespace IntoChat.OS.Modules.Flutter.Conversations;

[Signal("conversation.changed")]
public sealed record ConversationChanged(ConversationId Id, long Revision) : Signal
{
    /// <summary>
    /// Optional redacted summary of the human activity that triggered this change,
    /// consumed by read-model projections such as <see cref="IThreadDirectory"/>.
    /// </summary>
    public string? ActivityText { get; init; }

    /// <summary>The latest line everyone in the thread may read, as the sidebar shows it under the title; null when there is none.</summary>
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
