using System.Text;
using IntoChat.OS.Modules.AI.Voice.Huddle;

namespace IntoChat.OS.Tests.Unit.Modules.AI.Voice;

public sealed class HuddleFacts
{
    [Fact]
    public async Task OpusBroadcast_RoutesNMinus1EchoFree_ToHumansAndIno()
    {
        var hub = new HuddleRoomHub();
        var aliceInbox = new List<byte[]>();
        var bobInbox = new List<byte[]>();
        var inoInbox = new List<byte[]>();

        var alice = hub.Join("room-1", "@alice", isAgent: false, (buf, _) => { aliceInbox.Add(buf.ToArray()); return ValueTask.CompletedTask; });
        var bob = hub.Join("room-1", "@bob", isAgent: false, (buf, _) => { bobInbox.Add(buf.ToArray()); return ValueTask.CompletedTask; });
        var ino = hub.Join("room-1", "@ino", isAgent: true, (buf, _) => { inoInbox.Add(buf.ToArray()); return ValueTask.CompletedTask; });

        var opusPacket = new byte[] { 0xFC, 0x01, 0x02, 0x03 };
        await hub.BroadcastOpusAsync("room-1", alice.Slot, seq: 42, opusPacket, TestContext.Current.CancellationToken);

        Assert.Empty(aliceInbox);
        Assert.Single(bobInbox);
        Assert.Single(inoInbox);

        Assert.True(HuddleWireFrame.TryDecode(bobInbox[0], out var frameType, out var slot, out var seq, out var payload));
        Assert.Equal(HuddleWireFrame.FrameTypeOpusAudio, frameType);
        Assert.Equal(alice.Slot, slot);
        Assert.Equal(42u, seq);
        Assert.Equal(opusPacket, payload.ToArray());

        // Ino responds -> both humans receive, Ino does not echo itself.
        await hub.BroadcastOpusAsync("room-1", ino.Slot, seq: 1, new byte[] { 0xAA, 0xBB }, TestContext.Current.CancellationToken);
        Assert.Single(aliceInbox);
        Assert.Equal(2, bobInbox.Count);
        Assert.Single(inoInbox);
    }

    [Fact]
    public void HuddleJoinTicket_ValidatesFreshTicket_AndRejectsExpiredOrWrongRoom()
    {
        var secret = Encoding.UTF8.GetBytes("test-huddle-hmac-secret-key-32bytes!");
        var now = new DateTimeOffset(2026, 12, 4, 1, 0, 0, TimeSpan.Zero);

        var ticket = HuddleJoinTicket.Issue("brain-a", "room-42", "@vlad", TimeSpan.FromMinutes(5), secret, now);

        Assert.True(HuddleJoinTicket.TryValidate(ticket, "brain-a", "room-42", secret, out var handle, now.AddMinutes(2)));
        Assert.Equal("@vlad", handle);

        // Wrong room rejected
        Assert.False(HuddleJoinTicket.TryValidate(ticket, "brain-a", "room-99", secret, out _, now.AddMinutes(2)));

        // Expired rejected
        Assert.False(HuddleJoinTicket.TryValidate(ticket, "brain-a", "room-42", secret, out _, now.AddMinutes(10)));

        // Tampered rejected
        Assert.False(HuddleJoinTicket.TryValidate(ticket + "x", "brain-a", "room-42", secret, out _, now.AddMinutes(1)));
    }

    [Fact]
    public void MultiHumanWakeWordGate_SuppressesUnpromptedInoSpeech()
    {
        var hub = new HuddleRoomHub();
        hub.Join("room-2", "@alice", isAgent: false, (_, _) => ValueTask.CompletedTask);
        Assert.True(hub.ShouldTriggerIno("room-2", "just talking 1-on-1", pushToAskIno: false));

        hub.Join("room-2", "@bob", isAgent: false, (_, _) => ValueTask.CompletedTask);
        Assert.False(hub.ShouldTriggerIno("room-2", "hey bob what do you think?", pushToAskIno: false));
        Assert.True(hub.ShouldTriggerIno("room-2", "Hey Ino, pull up the Q4 chart", pushToAskIno: false));
        Assert.True(hub.ShouldTriggerIno("room-2", "any utterance", pushToAskIno: true));
    }
}
