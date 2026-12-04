using DigitalBrain;

namespace IntoChat.OS.Modules.AI.Calls;

/// <summary>
/// Signal published on the brain bus when a participant speaks during a voice/video call.
/// Consumed by the <c>ino-call-orchestrator.cs</c> behavior script to decide whether Ino responds.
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
/// Signal published when Ino produces a spoken reply for a call room.
/// </summary>
[Signal("call.reply.spoken")]
public sealed record CallReplySpoken(
    string RoomId,
    string ConversationKey,
    string ReplyText,
    string? TurnId = null) : Signal;
