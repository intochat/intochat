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

[Signal("conversation.text-delta"), EphemeralSignal]
public sealed record TextDelta(ConversationId Id, EntryId Entry, string Delta) : Signal
{
    public int At { get; init; }
}

[Signal("conversation.user-message-received")]
public sealed record UserMessageReceived(
    ConversationId Id,
    EntryId Entry,
    string Text,
    string? RunId = null,
    string? TargetAgentId = null,
    bool IsVoice = false) : Signal;
