using DigitalBrain;

namespace IntoChat.OS.Modules.AI.Calls;

/// <summary>
/// Signal published on the brain bus when a participant speaks during a voice/video call.
/// Consumed by the call-orchestrator behavior script to decide whether the assistant responds.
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
/// Signal published when the assistant produces a spoken reply for a call room.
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
