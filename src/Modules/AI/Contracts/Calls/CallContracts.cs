using DigitalBrain;

namespace IntoChat.OS.Modules.AI.Calls;

public enum CallMediaKind { Audio = 0, Video = 1 }

public sealed record CallRoomParticipant(string Id, string DisplayName, bool IsHuman);

public sealed record CallRoomInvite(string Code, DateTimeOffset ExpiresAtUtc);

public sealed record CallRoomSnapshot(
    string RoomId,
    string ConversationId,
    bool IncludeIno,
    CallMediaKind Media,
    bool AgentDispatched,
    string? AgentDispatchError,
    CallRoomParticipant[] Participants,
    CallRoomInvite[] Invites,
    string? HostBrain = null,
    CallRoomParticipant[]? Attendees = null)
{
    public int HumanCount => Participants.Count(static p => p.IsHuman);
}

public sealed record CallRoomJoinResult(CallRoomSnapshot Snapshot, bool WasEmpty);

public sealed record CallTranscriptLine(
    string TurnId,
    string SpeakerId,
    string Speaker,
    string Text,
    DateTimeOffset At,
    bool IsFinal = true);

public sealed record CallRoomStateChanged(
    string RoomId,
    string ConversationId,
    bool Active,
    bool VideoEnabled,
    string? InitiatorName = null) : Signal;
