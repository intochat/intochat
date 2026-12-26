using IntoChat.Software.Calls.Contracts;
using IntoChat.Software.Calls.Domain;

namespace IntoChat.Software.Calls.Infrastructure;

internal static class CallRoomState
{
    public static CallRoomModel FromState(
        CallRoomPersistedState state,
        string neuronKey,
        string hostBrain,
        string? fallbackConversationId = null)
    {
        var room = new CallRoomModel(
            CallId.From(string.IsNullOrWhiteSpace(state.RoomId) ? neuronKey : state.RoomId),
            !string.IsNullOrWhiteSpace(state.ConversationId) ? state.ConversationId : fallbackConversationId ?? "main",
            state.Media == CallMediaKind.Video ? CallMedia.Video : CallMedia.Audio,
            state.IncludeIno,
            hostBrain);
        room.MarkAgentDispatched(state.AgentDispatched, state.AgentDispatchError);
        RestoreParticipantsAndInvites(room, state);
        return room;
    }

    private static void RestoreParticipantsAndInvites(CallRoomModel room, CallRoomPersistedState state)
    {
        foreach (var attendee in state.Attendees)
        {
            room.RecordAttendee(new Participant(
                ParticipantId.From(attendee.Id),
                attendee.DisplayName,
                attendee.IsHuman ? ParticipantKind.Human : ParticipantKind.Agent));
        }

        foreach (var participant in state.Participants)
        {
            room.Join(new Participant(
                ParticipantId.From(participant.Id),
                participant.DisplayName,
                participant.IsHuman ? ParticipantKind.Human : ParticipantKind.Agent));
        }

        foreach (var invite in state.Invites) { room.IssueInvite(invite.Code, invite.ExpiresAtUtc); }
    }

    public static CallRoomPersistedState Persist(CallRoomModel room)
    {
        ArgumentNullException.ThrowIfNull(room);
        return new CallRoomPersistedState
        {
            Initialized = true,
            RoomId = room.Id.Value,
            ConversationId = room.ConversationId,
            IncludeIno = room.IncludeIno,
            Media = room.Media == CallMedia.Video ? CallMediaKind.Video : CallMediaKind.Audio,
            AgentDispatched = room.AgentDispatched,
            AgentDispatchError = room.AgentDispatchError,
            Participants = [.. room.Participants.Select(static p => new CallRoomParticipant(p.Id.Value, p.DisplayName, p.Kind == ParticipantKind.Human))],
            Attendees = [.. room.Attendees.Select(static p => new CallRoomParticipant(p.Id.Value, p.DisplayName, p.Kind == ParticipantKind.Human))],
            Invites = [.. room.Invites.Select(static i => new CallRoomInvite(i.Code, i.ExpiresAtUtc))],
        };
    }

    public static CallRoomSnapshot Snapshot(CallRoomPersistedState state, string neuronKey, string hostBrain)
    {
        ArgumentNullException.ThrowIfNull(state);
        return new CallRoomSnapshot(
            RoomId: string.IsNullOrWhiteSpace(state.RoomId) ? neuronKey : state.RoomId,
            ConversationId: state.ConversationId,
            IncludeIno: state.IncludeIno,
            Media: state.Media,
            AgentDispatched: state.AgentDispatched,
            AgentDispatchError: state.AgentDispatchError,
            Participants: state.Participants,
            Invites: state.Invites,
            HostBrain: hostBrain,
            Attendees: state.Attendees);
    }

    public static CallRoomSnapshot ForActor(CallRoomSnapshot snapshot, string? callerBrain)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        return string.Equals(snapshot.HostBrain, callerBrain, StringComparison.Ordinal) || callerBrain is null
            ? snapshot
            : snapshot with { Invites = [] };
    }
}
