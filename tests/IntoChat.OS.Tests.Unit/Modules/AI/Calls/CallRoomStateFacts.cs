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

    [Fact]
    public void FourPersonGroupCallPreservesAllAttendeesAfterEveryoneLeavesAndSharesAcrossAllFourBrains()
    {
        var hostBrain = new DigitalBrain.BrainId("alice-brain");
        var room = new CallRoom(CallId.From("call-group-4"), "conv-team", CallMedia.Audio, includeIno: true, hostBrain: hostBrain.Value);

        room.Join(new Participant(ParticipantId.From("alice-brain"), "Alice", ParticipantKind.Human));
        room.Join(new Participant(ParticipantId.From("bob-brain"), "Bob", ParticipantKind.Human));
        room.Join(new Participant(ParticipantId.From("carol-brain"), "Carol", ParticipantKind.Human));
        room.Join(new Participant(ParticipantId.From("dave-brain"), "Dave", ParticipantKind.Human));
        Assert.Equal(4, room.HumanCount);
        Assert.Equal(4, room.Attendees.Count);

        // All 4 participants hang up before post-call summary runs:
        room.Leave(ParticipantId.From("alice-brain"));
        room.Leave(ParticipantId.From("bob-brain"));
        room.Leave(ParticipantId.From("carol-brain"));
        room.Leave(ParticipantId.From("dave-brain"));

        Assert.Empty(room.Participants);
        Assert.Equal(4, room.Attendees.Count);

        var persisted = CallRoomState.Persist(room);
        var snapshot = CallRoomState.Snapshot(persisted, neuronKey: "call-group-4", hostBrain: hostBrain.Value);
        Assert.Empty(snapshot.Participants);
        Assert.Equal(4, snapshot.Attendees!.Length);

        var recordParticipants = InoLiveKitSessionHost.BuildRecordParticipants(snapshot, hostBrain, hostAccount: "alice-account");
        Assert.Equal(4, recordParticipants.Length);
        Assert.Contains(recordParticipants, p => p.BrainId == "alice-brain" && p.Role == CallRecordParticipantDto.RoleHost);
        Assert.Contains(recordParticipants, p => p.BrainId == "bob-brain" && p.Role == CallRecordParticipantDto.RoleParticipant);
        Assert.Contains(recordParticipants, p => p.BrainId == "carol-brain" && p.Role == CallRecordParticipantDto.RoleParticipant);
        Assert.Contains(recordParticipants, p => p.BrainId == "dave-brain" && p.Role == CallRecordParticipantDto.RoleParticipant);

        var record = new CallRecordDto(
            CallId: "call-group-4",
            HostBrain: hostBrain.Value,
            ConversationId: "conv-team",
            StartedAt: At,
            EndedAt: At.AddMinutes(15),
            Media: "voice",
            Participants: recordParticipants,
            Transcript:
            [
                new CallTranscriptLine("t1", "alice-brain", "Alice", "Welcome to the 4-person sprint sync.", At),
                new CallTranscriptLine("t2", "bob-brain", "Bob", "Backend is green.", At.AddSeconds(5)),
                new CallTranscriptLine("t3", "carol-brain", "Carol", "Flutter captions work.", At.AddSeconds(10)),
                new CallTranscriptLine("t4", "dave-brain", "Dave", "Action item: ship v0.41 today.", At.AddSeconds(15)),
            ],
            Summary: "Voice call · 900 s");

        var shares = IntoChat.OS.Modules.AI.Calls.Application.CallShares.For(record, TimeProvider.System);
        Assert.Equal(3, shares.Length);
        Assert.Equal(["bob-brain", "carol-brain", "dave-brain"], shares.Select(static s => s.ToBrain).OrderBy(static b => b).ToArray());
    }
}
