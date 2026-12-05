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
    CallRoomInvite[] Invites)
{
    public int HumanCount => Participants.Count(static p => p.IsHuman);
}

public sealed record CallRoomJoinResult(
    CallRoomSnapshot Snapshot,
    bool WasEmpty);
