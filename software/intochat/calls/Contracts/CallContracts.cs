namespace IntoChat.Modules.AI.Calls;

public enum CallMediaKind { Audio = 0, Video = 1 }

[Immutable]
public sealed record CallRoomParticipant(string Id, string DisplayName, bool IsHuman);

[Immutable]
public sealed record CallRoomInvite(string Code, DateTimeOffset ExpiresAtUtc);

[Immutable]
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

[Immutable]
public sealed record CallRoomJoinResult(CallRoomSnapshot Snapshot, bool WasEmpty);

[Immutable]
public sealed record CallTranscriptLine(
    string TurnId,
    string SpeakerId,
    string Speaker,
    string Text,
    DateTimeOffset At,
    bool IsFinal = true);

[Immutable]
public sealed record CallRoomStateChanged(
    string RoomId,
    string ConversationId,
    bool Active,
    bool VideoEnabled,
    string? InitiatorName = null) : Signal;
