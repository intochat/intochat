using Orleans;

namespace IntoChat.Software.Calls.Contracts;

public enum CallMediaKind { Audio = 0, Video = 1 }

[GenerateSerializer, Immutable]
public sealed record CallRoomParticipant(
    [property: Id(0)] string Id,
    [property: Id(1)] string DisplayName,
    [property: Id(2)] bool IsHuman);

[GenerateSerializer, Immutable]
public sealed record CallRoomInvite(
    [property: Id(0)] string Code,
    [property: Id(1)] DateTimeOffset ExpiresAtUtc);

[GenerateSerializer, Immutable]
public sealed record CallRoomSnapshot(
    [property: Id(0)] string RoomId,
    [property: Id(1)] string ConversationId,
    [property: Id(2)] bool IncludeIno,
    [property: Id(3)] CallMediaKind Media,
    [property: Id(4)] bool AgentDispatched,
    [property: Id(5)] string? AgentDispatchError,
    [property: Id(6)] CallRoomParticipant[] Participants,
    [property: Id(7)] CallRoomInvite[] Invites,
    [property: Id(8)] string? HostBrain = null,
    [property: Id(9)] CallRoomParticipant[]? Attendees = null)
{
    public int HumanCount => Participants.Count(static p => p.IsHuman);
}

[GenerateSerializer, Immutable]
public sealed record CallRoomJoinResult(
    [property: Id(0)] CallRoomSnapshot Snapshot,
    [property: Id(1)] bool WasEmpty);

[GenerateSerializer, Immutable]
public sealed record CallTranscriptLine(
    [property: Id(0)] string TurnId,
    [property: Id(1)] string SpeakerId,
    [property: Id(2)] string Speaker,
    [property: Id(3)] string Text,
    [property: Id(4)] DateTimeOffset At,
    [property: Id(5)] bool IsFinal = true);

[GenerateSerializer]
public sealed record CallRoomStateChanged(
    [property: Id(0)] string RoomId,
    [property: Id(1)] string ConversationId,
    [property: Id(2)] bool Active,
    [property: Id(3)] bool VideoEnabled,
    [property: Id(4)] string? InitiatorName = null) : Signal;
