using IntoChat.OS.Modules.AI.Calls;
using IntoChat.OS.Modules.AI.Calls.Domain;

namespace IntoChat.OS.Modules.AI.Calls.Infrastructure;

/// <summary>
/// The one translation between the frozen persisted room and its two live forms: the behaviour aggregate
/// the neuron mutates, and the wire snapshot both the neuron and the repository hand out. Nothing else
/// reads <see cref="CallRoomPersistedState"/>'s shape.
/// </summary>
internal static class CallRoomState
{
    public static CallRoom FromState(
        CallRoomPersistedState state,
        string neuronKey,
        string hostBrain,
        string? fallbackConversationId = null)
    {
        var room = new CallRoom(
            CallId.From(string.IsNullOrWhiteSpace(state.RoomId) ? neuronKey : state.RoomId),
            !string.IsNullOrWhiteSpace(state.ConversationId) ? state.ConversationId : fallbackConversationId ?? "main",
            state.Media == CallMediaKind.Video ? CallMedia.Video : CallMedia.Audio,
            state.IncludeIno,
            hostBrain);
        room.MarkAgentDispatched(state.AgentDispatched, state.AgentDispatchError);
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

        foreach (var invite in state.Invites)
        {
            room.IssueInvite(invite.Code, invite.ExpiresAtUtc);
        }

        return room;
    }

    public static CallRoomPersistedState Persist(CallRoom room)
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

    /// <summary>The host sees the room's invites; every other actor only ever sees the participant list.</summary>
    public static CallRoomSnapshot ForActor(CallRoomSnapshot snapshot, string? callerBrain)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        return string.Equals(snapshot.HostBrain, callerBrain, StringComparison.Ordinal) || callerBrain is null
            ? snapshot
            : snapshot with { Invites = [] };
    }
}
