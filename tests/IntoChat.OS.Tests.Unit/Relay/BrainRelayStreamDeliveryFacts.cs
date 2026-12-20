using System.Net.Http.Headers;
using System.Net.WebSockets;
using System.Text.Json;
using DigitalBrain.Access;
using DigitalBrain.Components;
using DigitalBrain.Invocation;
using DigitalBrain.Testing;

namespace DigitalBrain.Tests.Unit.Invocation;

public sealed class BrainRelayStreamDeliveryFacts
{
    [Fact]
    public async Task WebSocketStreamAuthenticatesViaHeadersOnlyAndAcksOneWayAfterLocalDelivery()
    {
        var ct = TestContext.Current.CancellationToken;
        var clock = BrainRelayStreamTestKit.NewClock();
        BrainId aliceBrain = new("alice"), bobBrain = new("bob");
        using var aliceKeys = BrainKeyPair.Generate();
        using var bobKeys = BrainKeyPair.Generate();
        await using var aliceOS = TestOS.Local();
        aliceOS.Register<RemoteSecretNoteNeuron>();
        var noteId = new NeuronId(aliceBrain, "facts.transport.note", "ws-oneway-1");
        await OfferNoteAsync(aliceOS, aliceBrain, noteId, ct);

        var aliceReceiver = BrainRelayStreamTestKit.CreateReceiver(aliceBrain, aliceKeys, aliceOS, clock, b => b == bobBrain ? bobKeys.ExportPublicKeys() : null);
        var socket = new FakeWebSocket();
        socket.EnqueueText(BuildDeliverFrame(noteId, bobBrain, aliceBrain, bobKeys, aliceKeys, clock));

        var (connectedUri, capturedHeaders, ackJson) = await RunDeliveryStreamOnceAsync(aliceReceiver, clock, socket, ct);
        AssertAuthAndAck(connectedUri, capturedHeaders, ackJson);
        await AssertNoteUpdatedAsync(aliceOS, aliceBrain, noteId, ct);
    }

    private static async Task<(Uri? Uri, Dictionary<string, string>? Headers, string AckJson)> RunDeliveryStreamOnceAsync(
        BrainEnvelopeReceiver aliceReceiver, TestClock clock, FakeWebSocket socket, CancellationToken ct)
    {
        Uri? connectedUri = null;
        Dictionary<string, string>? capturedHeaders = null;
        using var loopCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        using var http = BrainRelayStreamTestKit.CreateNoContentHttpClient();
        var client = CreateAuthClient(http, clock, socket, (uri, headers) =>
        {
            connectedUri = uri;
            capturedHeaders = new Dictionary<string, string>(headers, StringComparer.OrdinalIgnoreCase);
        });
        var loopTask = client.RunStreamLoopAsync(aliceReceiver, loopCts.Token);
        var ackJson = await socket.FirstSentFrame.Task.WaitAsync(TimeSpan.FromSeconds(5), ct);
        await loopCts.CancelAsync();
        await loopTask;
        return (connectedUri, capturedHeaders, ackJson);
    }

    private static async Task OfferNoteAsync(TestOS aliceOS, BrainId aliceBrain, NeuronId noteId, CancellationToken ct)
    {
        using (aliceOS.Edge.Enter(aliceOS.Edge.Person("alice", "alice", aliceBrain)))
        {
            var offers = aliceOS.Get<IOffers>(new NeuronId(aliceBrain, "component.offers", IOffers.DefaultKey));
            await offers.Offer(noteId, "bob", Role.Editor, ct);
        }
    }

    private static string BuildDeliverFrame(NeuronId noteId, BrainId bobBrain, BrainId aliceBrain, BrainKeyPair bobKeys, BrainKeyPair aliceKeys, TestClock clock)
    {
        var request = new RemoteInvocationRequest(
            noteId,
            new RuntimeInvocation(string.Empty, "facts.transport.note", noteId.ToString(), nameof(IRemoteSecretNote.Write), [JsonSerializer.SerializeToElement("from-ws-stream", RuntimeProtocol.Json)]),
            "bob",
            "bob",
            bobBrain,
            OneWay: true);
        var envelope = BrainEnvelopeSealer.Seal(bobBrain, aliceBrain, "msg-ws-oneway-1", JsonSerializer.SerializeToUtf8Bytes(request, RuntimeProtocol.Json), bobKeys, aliceKeys.ExportPublicKeys(), sentAtUtc: clock.GetUtcNow(), oneWay: true);
        return JsonSerializer.Serialize(new BrainStreamFrame(BrainStreamFrameTypes.Deliver, Envelope: envelope, LeaseId: "lease-42", LeaseExpiresAt: clock.GetUtcNow().AddSeconds(30)), BrainStreamJsonContext.Default.BrainStreamFrame);
    }

    private static HttpBrainRelayClient CreateAuthClient(HttpClient http, TestClock clock, FakeWebSocket socket, Action<Uri, IReadOnlyDictionary<string, string>> onConnect) =>
        new(
            http,
            new Uri("https://relay.example"),
            authorize: (req, _) =>
            {
                req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", "secret-token");
                req.Headers.TryAddWithoutValidation("X-Machine-Proof", "proof-jwt");
                return ValueTask.CompletedTask;
            },
            timeProvider: clock,
            options: new BrainRelayClientOptions
            {
                WebSocketConnectAsync = (uri, headers, _) =>
                {
                    onConnect(uri, headers);
                    return Task.FromResult<WebSocket>(socket);
                },
            });

    private static void AssertAuthAndAck(Uri? connectedUri, Dictionary<string, string>? capturedHeaders, string ackJson)
    {
        Assert.NotNull(connectedUri);
        Assert.Equal("wss://relay.example/circle/v1/brains/stream", connectedUri!.AbsoluteUri);
        Assert.True(string.IsNullOrEmpty(connectedUri.Query));
        Assert.Equal("Bearer secret-token", capturedHeaders!["Authorization"]);
        Assert.Equal("proof-jwt", capturedHeaders["X-Machine-Proof"]);

        var ackFrame = JsonSerializer.Deserialize(ackJson, BrainStreamJsonContext.Default.BrainStreamFrame);
        Assert.NotNull(ackFrame);
        Assert.Equal(BrainStreamFrameTypes.Ack, ackFrame!.Type);
        Assert.Equal("msg-ws-oneway-1", ackFrame.MessageId);
        Assert.Equal("lease-42", ackFrame.LeaseId);
    }

    private static async Task AssertNoteUpdatedAsync(TestOS aliceOS, BrainId aliceBrain, NeuronId noteId, CancellationToken ct)
    {
        using (aliceOS.Edge.Enter(aliceOS.Edge.Person("alice", "alice", aliceBrain)))
        {
            var note = aliceOS.Get<IRemoteSecretNote>(noteId);
            await aliceOS.Idle();
            var actual = await AsyncWait.ForValueAsync(() => note.Read(), v => v == "from-ws-stream", ct: ct);
            Assert.Equal("from-ws-stream", actual);
        }
    }

    [Fact]
    public async Task WebSocketStreamDoesNotAckWhenLocalDeliveryFails()
    {
        var ct = TestContext.Current.CancellationToken;
        var clock = BrainRelayStreamTestKit.NewClock();
        var aliceBrain = new BrainId("alice");
        using var aliceKeys = BrainKeyPair.Generate();
        using var rogueKeys = BrainKeyPair.Generate();
        await using var aliceOS = TestOS.Local();
        var aliceReceiver = BrainRelayStreamTestKit.CreateReceiver(aliceBrain, aliceKeys, aliceOS, clock);
        var untrustedEnvelope = BrainEnvelopeSealer.Seal(new BrainId("rogue"), aliceBrain, "msg-untrusted", "{}"u8, rogueKeys, aliceKeys.ExportPublicKeys(), sentAtUtc: clock.GetUtcNow(), oneWay: true);

        var socket = new FakeWebSocket();
        socket.EnqueueText(JsonSerializer.Serialize(new BrainStreamFrame(BrainStreamFrameTypes.Deliver, Envelope: untrustedEnvelope, LeaseId: "lease-bad"), BrainStreamJsonContext.Default.BrainStreamFrame));
        socket.EnqueueText(JsonSerializer.Serialize(new BrainStreamFrame(BrainStreamFrameTypes.Ping), BrainStreamJsonContext.Default.BrainStreamFrame));

        using var loopCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        using var http = BrainRelayStreamTestKit.CreateNoContentHttpClient();
        var client = new HttpBrainRelayClient(http, new Uri("https://relay.example"), timeProvider: clock, options: new BrainRelayClientOptions { WebSocketConnectAsync = (_, _, _) => Task.FromResult<WebSocket>(socket) });

        var loopTask = client.RunStreamLoopAsync(aliceReceiver, loopCts.Token);
        var firstFrameJson = await socket.FirstSentFrame.Task.WaitAsync(TimeSpan.FromSeconds(5), ct);
        await loopCts.CancelAsync();
        await loopTask;

        var frame = JsonSerializer.Deserialize(firstFrameJson, BrainStreamJsonContext.Default.BrainStreamFrame);
        Assert.Equal(BrainStreamFrameTypes.Pong, frame!.Type);
        Assert.DoesNotContain(socket.SentTextFrames, f => f.Contains("\"ack\"", StringComparison.Ordinal));
    }

    [Fact]
    public async Task OversizedWebSocketFrameBreaksImmediatelyAndClosesOutputWithoutUnboundedDrain()
    {
        var ct = TestContext.Current.CancellationToken;
        var clock = BrainRelayStreamTestKit.NewClock();
        using var aliceKeys = BrainKeyPair.Generate();
        await using var aliceOS = TestOS.Local();
        var receiver = BrainRelayStreamTestKit.CreateReceiver(new BrainId("alice"), aliceKeys, aliceOS, clock);

        var socket = new FakeWebSocket();
        var chunk = new byte[32];
        for (var i = 0; i < 100; i++)
        {
            socket.EnqueueTextFragment(chunk, endOfMessage: false);
        }

        using var loopCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        using var http = BrainRelayStreamTestKit.CreateNoContentHttpClient();
        var client = new HttpBrainRelayClient(http, new Uri("https://relay.example"), timeProvider: clock, options: new BrainRelayClientOptions { MaxInboundFrameBytes = 64, InitialReconnectDelay = TimeSpan.FromSeconds(10), JitterFactor = 0.0, WebSocketConnectAsync = (_, _, _) => Task.FromResult<WebSocket>(socket) });

        var loopTask = client.RunStreamLoopAsync(receiver, loopCts.Token);
        await socket.Terminated.Task.WaitAsync(TimeSpan.FromSeconds(5), ct);
        await loopCts.CancelAsync();
        await loopTask;

        Assert.Equal(3, socket.ReceiveCount);
        Assert.True(socket.CloseOutputCalled);
        Assert.False(socket.CloseAsyncCalled);
        Assert.Equal(WebSocketCloseStatus.MessageTooBig, socket.CloseStatus);
    }

    [Fact]
    public async Task OversizedWebSocketFrameAbortsSocketWhenCloseOutputTimesOut()
    {
        var ct = TestContext.Current.CancellationToken;
        var clock = BrainRelayStreamTestKit.NewClock();
        using var aliceKeys = BrainKeyPair.Generate();
        await using var aliceOS = TestOS.Local();
        var receiver = BrainRelayStreamTestKit.CreateReceiver(new BrainId("alice"), aliceKeys, aliceOS, clock);
        var socket = new FakeWebSocket { HangCloseOutput = true };
        socket.EnqueueTextFragment(new byte[128], endOfMessage: false);

        using var loopCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        using var http = BrainRelayStreamTestKit.CreateNoContentHttpClient();
        var client = new HttpBrainRelayClient(http, new Uri("https://relay.example"), timeProvider: clock, options: new BrainRelayClientOptions { MaxInboundFrameBytes = 64, InitialReconnectDelay = TimeSpan.FromSeconds(10), JitterFactor = 0.0, WebSocketConnectAsync = (_, _, _) => Task.FromResult<WebSocket>(socket) });

        var loopTask = client.RunStreamLoopAsync(receiver, loopCts.Token);
        await socket.CloseOutputStarted.Task.WaitAsync(TimeSpan.FromSeconds(5), ct);
        clock.Advance(TimeSpan.FromSeconds(3));
        await socket.Terminated.Task.WaitAsync(TimeSpan.FromSeconds(5), ct);
        await loopCts.CancelAsync();
        await loopTask;

        Assert.Equal(1, socket.ReceiveCount);
        Assert.True(socket.CloseOutputCalled);
        Assert.True(socket.Aborted);
    }
}
