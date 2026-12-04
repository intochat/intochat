using IntoChat.OS.Modules.AI.Calls.Domain;
using IntoChat.OS.Modules.AI.Calls.Infrastructure;
using Xunit;

namespace IntoChat.OS.Tests.Unit.Modules.AI.Calls;

public sealed class CallRoomFacts
{
    [Fact]
    public void One_on_one_call_always_triggers_ino_without_wake_word()
    {
        var room = new CallRoom(CallId.From("room-1"), "conv-1");
        room.Join(new Participant(ParticipantId.From("alice"), "Alice", ParticipantKind.Human));

        Assert.False(room.IsGroupCall);
        Assert.True(room.ShouldInoRespond("what is on my calendar today?", pushToAsk: false));
    }

    [Fact]
    public void Group_call_with_friends_requires_wake_word_or_push_to_ask()
    {
        var room = new CallRoom(CallId.From("room-2"), "conv-2");
        room.Join(new Participant(ParticipantId.From("alice"), "Alice", ParticipantKind.Human));
        room.Join(new Participant(ParticipantId.From("bob"), "Bob", ParticipantKind.Human));

        Assert.True(room.IsGroupCall);
        Assert.False(room.ShouldInoRespond("hey bob, did you see the PR?", pushToAsk: false));
        Assert.True(room.ShouldInoRespond("Hey Ino, summarize the PR", pushToAsk: false));
        Assert.True(room.ShouldInoRespond("Ino, what do you think?", pushToAsk: false));
        Assert.True(room.ShouldInoRespond("can you check @ino?", pushToAsk: false));
        Assert.True(room.ShouldInoRespond("quiet side comment", pushToAsk: true));
    }

    [Fact]
    public void LiveKit_jwt_has_valid_hs256_three_part_structure()
    {
        var jwt = LiveKitMediaRoomAdapter.CreateLiveKitJwt(
            apiKey: "devkey",
            apiSecret: "secret",
            roomName: "room-42",
            identity: "alice",
            displayName: "Alice",
            nbf: 1_700_000_000,
            exp: 1_700_003_600);

        var parts = jwt.Split('.');
        Assert.Equal(3, parts.Length);
        Assert.All(parts, p => Assert.False(string.IsNullOrWhiteSpace(p)));
    }
}
