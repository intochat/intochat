using System.Text;
using IntoChat.Software.Calls.Application;
using IntoChat.Software.Calls.Domain;
using IntoChat.Software.Calls.Infrastructure;
using IntoChat.Software.Calls.Internal;
using Xunit;

namespace IntoChat.Tests.Unit.Calls;

public sealed class Stage12E2eeCallsAndSFrameFacts
{
    [Fact]
    public async Task P2pWebRtcCallTransportEstablishesZeroServerCallOverIrohMlsSignaling()
    {
        var ct = TestContext.Current.CancellationToken;
        var broker = new MeshDirectCallSignalBroker();
        var transport = new P2pWebRtcCallTransport(broker);

        var callId = CallId.From("call-p2p-1to1");
        var joinToken = await transport.ConnectAsync(
            callId,
            new Participant(ParticipantId.From("peer-a"), "Peer A", ParticipantKind.Human),
            ct);

        Assert.Contains("/mesh/v1/calls/", joinToken.ServerUrl, StringComparison.Ordinal);
        Assert.StartsWith("p2p-mls:", joinToken.Token, StringComparison.Ordinal);

        transport.SendEncryptedSignal(
            new BrainId("peer-a"),
            callId.Value,
            "dm:peer-a:peer-b",
            "peer-a",
            "peer-b",
            "sdp-offer",
            "v=0\r\no=- 1 2 IN IP4 127.0.0.1\r\ns=IntoChat-P2P\r\n");

        var received = transport.DrainDecryptedSignals(new BrainId("peer-a"), callId.Value, "dm:peer-a:peer-b", "peer-b");
        Assert.Single(received);
        Assert.Equal("sdp-offer", received[0].Kind);
        Assert.Contains("IntoChat-P2P", received[0].Payload, StringComparison.Ordinal);
    }

    [Fact]
    public void MlsSFrameKeyProviderRotatesKeyOnEpochChangeAndBlocksEvictedParticipant()
    {
        var sframe = new MlsSFrameKeyProvider();
        var snap4 = sframe.RotateEpochKey("owner", "space:design-guild", 4);
        var snap5 = sframe.RotateEpochKey("owner", "space:design-guild", 5);

        Assert.NotEqual(snap4.MediaKey, snap5.MediaKey);

        var packet = MlsSFrameKeyProvider.EncryptMediaFrame(
            snap5.MediaKey,
            epoch: 5,
            Encoding.UTF8.GetBytes("opus-audio-frame-epoch-5"));

        Assert.True(MlsSFrameKeyProvider.TryDecryptMediaFrame(snap5.MediaKey, 5, packet, out var decrypted));
        Assert.Equal("opus-audio-frame-epoch-5", Encoding.UTF8.GetString(decrypted));

        // Evicted Peer C holding epoch 4 key cannot decrypt epoch 5 media frames
        Assert.False(MlsSFrameKeyProvider.TryDecryptMediaFrame(snap4.MediaKey, 4, packet, out _));
        Assert.False(MlsSFrameKeyProvider.TryDecryptMediaFrame(snap4.MediaKey, 5, packet, out _));
    }
}
