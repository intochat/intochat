using DigitalBrain;

namespace IntoChat.OS.Modules.AI.Calls;

/// <summary>
/// Retired. Kept as a serialized type for replay of journals written before the durable
/// <see cref="ICallTranscript"/> replaced it; nothing publishes it any more.
/// </summary>
[Signal("call.transcript.spoken")]
public sealed record CallTranscriptSpoken(
    string RoomId,
    string ConversationKey,
    string SpeakerName,
    string Transcript,
    int HumanCount,
    bool PushToAsk = false,
    bool HandledByRealtime = false,
    string? TurnId = null) : Signal;

/// <summary>
/// Retired. Kept as a serialized type for replay of journals written before the in-process
/// realtime session owned replies; nothing publishes it any more.
/// </summary>
[Signal("call.reply.spoken")]
public sealed record CallReplySpoken(
    string RoomId,
    string ConversationKey,
    string ReplyText,
    string? TurnId = null) : Signal;

/// <summary>
/// Domain event published when a call room transitions between idle and active human participation.
/// </summary>
[Signal("call.room.state-changed")]
public sealed record CallRoomStateChanged(
    string RoomId,
    string ConversationId,
    bool Active,
    bool VideoEnabled,
    string? InitiatorName = null) : Signal;
