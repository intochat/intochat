namespace IntoChat.OS.Modules.AI.Calls;

public enum CallMediaKind
{
    Audio = 0,
    Video = 1,
}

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

public sealed record CallRoomJoinResult(
    CallRoomSnapshot Snapshot,
    bool WasEmpty);

/// <summary>
/// One line of a call transcript. <paramref name="TurnId"/> is the identity that replaces an interim
/// line with its final version, <paramref name="SpeakerId"/> is the stable speaker (a brain id, or
/// <c>assistant</c>), and <paramref name="Speaker"/> is only the display label.
/// </summary>
public sealed record CallTranscriptLine(
    string TurnId,
    string SpeakerId,
    string Speaker,
    string Text,
    DateTimeOffset At,
    bool IsFinal = true);
