using IntoChat.OS.Modules.AI.Calls;
using IntoChat.OS.Modules.AI.Calls.Domain;
using IntoChat.OS.Modules.AI.Calls.Infrastructure;

namespace IntoChat.OS.Tests.Unit.Modules.AI.Calls;

public sealed class CallRoomStateFacts
{
    private static readonly DateTimeOffset At = new(2026, 12, 9, 12, 0, 0, TimeSpan.Zero);

    private static CallRoomPersistedState FullState() => new()
    {
        Initialized = true,
        RoomId = "call-main",
        ConversationId = "main",
        IncludeIno = false,
        Media = CallMediaKind.Video,
        AgentDispatched = true,
        AgentDispatchError = "401 Unauthorized",
        Participants =
        [
            new CallRoomParticipant("alice", "Alice", IsHuman: true),
            new CallRoomParticipant("agent-ino", "Ino", IsHuman: false),
        ],
        Invites = [new CallRoomInvite("owner~call-main.secret", At.AddHours(1))],
    };

    [Fact]
    public void AFullStateRoundTripsThroughTheAggregateAndBack()
    {
        var state = FullState();

        var room = CallRoomState.FromState(state, neuronKey: "fallback-room", hostBrain: "owner");
        Assert.Equal("call-main", room.Id.Value);
        Assert.Equal("main", room.ConversationId);
        Assert.False(room.IncludeIno);
        Assert.Equal(CallMedia.Video, room.Media);
        Assert.True(room.AgentDispatched);
        Assert.Equal("401 Unauthorized", room.AgentDispatchError);
        Assert.Equal(1, room.HumanCount);
        Assert.Single(room.Invites);

        var persisted = CallRoomState.Persist(room);
        Assert.Equal(state.RoomId, persisted.RoomId);
        Assert.Equal(state.ConversationId, persisted.ConversationId);
        Assert.Equal(state.IncludeIno, persisted.IncludeIno);
        Assert.Equal(state.Media, persisted.Media);
        Assert.Equal(state.AgentDispatched, persisted.AgentDispatched);
        Assert.Equal(state.AgentDispatchError, persisted.AgentDispatchError);
        Assert.Equal(state.Participants, persisted.Participants);
        Assert.Equal(state.Invites, persisted.Invites);
    }

    [Fact]
    public void AnUninitializedStateFallsBackToTheNeuronKey()
    {
        var room = CallRoomState.FromState(new CallRoomPersistedState(), neuronKey: "call-from-key", hostBrain: "owner", fallbackConversationId: "dm-1");

        Assert.Equal("call-from-key", room.Id.Value);
        Assert.Equal("dm-1", room.ConversationId);
        Assert.True(room.IncludeIno);
        Assert.Equal(0, room.HumanCount);
    }

    [Fact]
    public void OnlyTheHostSeesTheInvites()
    {
        var snapshot = CallRoomState.Snapshot(FullState(), neuronKey: "call-main", hostBrain: "owner");

        Assert.Equal("owner", snapshot.HostBrain);
        Assert.Equal(2, snapshot.Participants.Length);
        Assert.Single(CallRoomState.ForActor(snapshot, "owner").Invites);
        Assert.Empty(CallRoomState.ForActor(snapshot, "bob").Invites);
        Assert.Single(CallRoomState.ForActor(snapshot, callerBrain: null).Invites);
    }
}
