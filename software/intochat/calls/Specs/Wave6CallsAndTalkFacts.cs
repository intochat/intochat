using System.Buffers.Text;
using System.Collections.Concurrent;
using System.Net;
using System.Net.WebSockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using DigitalBrain;
using IntoChat.Access;
using IntoChat.Sdk.AI.Agents;
using IntoChat.Sdk.AI.Voice;
using IntoChat.Sdk.Connectors;
using IntoChat.Sdk.Identity;
using IntoChat.Sdk.Identity.Access;
using IntoChat.Sdk.Identity.Friends;
using IntoChat.Sdk.Identity.Mesh;
using IntoChat.Sdk.Tools;
using IntoChat.Software;
using IntoChat.Software.Calls.Application;
using IntoChat.Software.Calls.Contracts;
using IntoChat.Software.Calls.Domain;
using IntoChat.Software.Calls.Infrastructure;
using IntoChat.Software.Calls.Infrastructure.Media;
using IntoChat.Software.Calls.Infrastructure.Voice;
using IntoChat.Software.Calls.Infrastructure.Wire;
using IntoChat.Software.Calls.Presentation;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace IntoChat.Software.Calls.Specs;

public sealed class Wave6CallsAndTalkFacts
{
    [Fact]
    public void Descriptor_uses_canonical_options_section_and_declares_neurons()
    {
        var descriptor = CallsSoftware.Descriptor;

        Assert.Equal(typeof(CallsSoftware), descriptor.SoftwareType);
        Assert.NotNull(descriptor.ConfigureServicesAction);
        Assert.Equal(SoftwareConfiguration.Section("intochat", "calls"), descriptor.Hosting?.OptionsSection);
        Assert.Contains(typeof(IntoChat.Software.Calls.Infrastructure.CallRoom), descriptor.NeuronTypes);
        Assert.Contains(typeof(CallArchive), descriptor.NeuronTypes);
        Assert.Contains(typeof(IntoChat.Software.Calls.Infrastructure.CallTranscript), descriptor.NeuronTypes);
    }

    [Fact]
    public void ConfigureServices_registers_required_calls_and_voice_services()
    {
        var services = new ServiceCollection();
        var config = new ConfigurationBuilder().Build();

        CallsSoftware.ConfigureServices(services, config);

        Assert.Contains(services, d => d.ServiceType == typeof(TalkTicketStore));
        Assert.Contains(services, d => d.ServiceType == typeof(IVoiceClients) && d.ImplementationType == typeof(SdkVoiceClients));
        Assert.Contains(services, d => d.ServiceType == typeof(MeshDirectCallSignalBroker));
        Assert.Contains(services, d => d.ServiceType == typeof(IMediaRoomPort) && d.ImplementationType == typeof(LiveKitMediaRoomAdapter));
        Assert.Contains(services, d => d.ServiceType == typeof(CallTransportResolver));
        Assert.Contains(services, d => d.ServiceType == typeof(IInoCallAgentHost) && d.ImplementationType == typeof(InoLiveKitSessionHost));
        Assert.Contains(services, d => d.ServiceType == typeof(CallMemoryIndexer));
        Assert.Contains(services, d => d.ServiceType == typeof(CallArchiveGateway));
        Assert.Contains(services, d => d.ServiceType == typeof(CallArchiveSync));
        Assert.Contains(services, d => d.ServiceType == typeof(StartCallHandler));
        Assert.Contains(services, d => d.ServiceType == typeof(JoinCallHandler));
    }

    [Fact]
    public void Talk_authorization_enforces_single_use_ticket_and_loopback_fallback()
    {
        var store = new TalkTicketStore(TimeProvider.System);
        var owner = Caller.OfPerson(new BrainId("owner"), "owner");
        Assert.True(ConversationId.TryParse("conv-1", out var conv1));
        Assert.True(ConversationId.TryParse("conv-2", out var conv2));
        var (ticket, _) = store.Issue(owner, conv1);

        var mismatchedHttp = new DefaultHttpContext();
        mismatchedHttp.Request.QueryString = new QueryString($"?conversation=conv-2&ticket={ticket}");
        Assert.False(TalkWebSocketEndpoint.TryAuthorize(mismatchedHttp, store, conv2, out _));

        // Re-issue since mismatched redemption consumes the ticket.
        (ticket, _) = store.Issue(owner, conv1);
        var validHttp = new DefaultHttpContext();
        validHttp.Request.QueryString = new QueryString($"?conversation=conv-1&ticket={ticket}");
        Assert.True(TalkWebSocketEndpoint.TryAuthorize(validHttp, store, conv1, out var redeemed));
        Assert.Equal(owner.Brain, redeemed?.Brain);
        Assert.False(TalkWebSocketEndpoint.TryAuthorize(validHttp, store, conv1, out _));

        var loopbackHttp = new DefaultHttpContext();
        loopbackHttp.Connection.RemoteIpAddress = IPAddress.Loopback;
        Assert.True(TalkWebSocketEndpoint.TryAuthorize(loopbackHttp, store, conv1, out _));

        var remoteHttp = new DefaultHttpContext();
        remoteHttp.Connection.RemoteIpAddress = IPAddress.Parse("203.0.113.10");
        Assert.False(TalkWebSocketEndpoint.TryAuthorize(remoteHttp, store, conv1, out _));
    }

    [Fact]
    public async Task Full_duplex_loop_emits_listening_handles_barge_in_and_enforces_speaker_tool_authority()
    {
        var owner = Caller.OfPerson(new BrainId("owner"), "owner");
        var turnStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var turnCancelled = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var socket = new FakeWebSocket([
            """{"type":"turn"}""",
            """{"type":"barge_in"}""",
            """{"type":"tool","speaker":"guest-1"}""",
            """{"type":"end"}""",
        ]);

        await TalkWebSocketEndpoint.RunFullDuplexLoopAsync(
            socket,
            owner,
            TestContext.Current.CancellationToken,
            onTurnStart: async ct =>
            {
                turnStarted.TrySetResult();
                try { await Task.Delay(Timeout.InfiniteTimeSpan, ct); }
                catch (OperationCanceledException) { turnCancelled.TrySetResult(); }
            });

        await turnStarted.Task.WaitAsync(TimeSpan.FromSeconds(2), TestContext.Current.CancellationToken);
        await turnCancelled.Task.WaitAsync(TimeSpan.FromSeconds(2), TestContext.Current.CancellationToken);

        var sent = socket.SentMessages.ToArray();
        Assert.Contains(sent, m => m.Contains("\"type\":\"state\"", StringComparison.Ordinal) && m.Contains("\"listening\"", StringComparison.Ordinal));
        Assert.Contains(sent, m => m.Contains("\"type\":\"barge_in_ack\"", StringComparison.Ordinal));
        Assert.Contains(sent, m => m.Contains("\"type\":\"error\"", StringComparison.Ordinal));
    }

    [Fact]
    public async Task SdkVoiceClients_resolves_cascaded_pipeline_when_local_stt_tts_and_assistant_chat_are_ready()
    {
        var stt = new FakeSttClient("Hello Assistant");
        var tts = new FakeTtsClient();
        var chat = new FakeChatClient("Hi there, I can hear you.");
        var clients = new SdkVoiceClients(stt: stt, tts: tts, assistantChat: chat);

        Assert.True(ConversationId.TryParse("conv-voice", out var conv));
        var talk = await clients.Talk("owner", conv, TestContext.Current.CancellationToken);

        Assert.True(talk.IsReady);
        Assert.NotNull(talk.Cascaded);
        talk.Cascaded!.Dispose();
        Assert.False(stt.Disposed);
        Assert.False(tts.Disposed);
    }

    [Fact]
    public async Task HandleTranscribeAsync_rejects_unauthenticated_remote_and_accepts_raw_audio_wav()
    {
        var stt = new FakeSttClient("Binary wav transcript");
        var clients = new SdkVoiceClients(stt: stt);

        var sp = new ServiceCollection().BuildServiceProvider();
        var remoteHttp = new DefaultHttpContext { RequestServices = sp };
        remoteHttp.Connection.RemoteIpAddress = IPAddress.Parse("203.0.113.10");
        var unauth = await TalkWebSocketEndpoint.HandleTranscribeAsync(remoteHttp, clients, TestContext.Current.CancellationToken);
        Assert.IsType<Microsoft.AspNetCore.Http.HttpResults.UnauthorizedHttpResult>(unauth);

        var loopbackHttp = new DefaultHttpContext { RequestServices = sp };
        loopbackHttp.Connection.RemoteIpAddress = IPAddress.Loopback;
        loopbackHttp.Request.ContentType = "audio/wav";
        loopbackHttp.Request.Body = new MemoryStream(new byte[128]);
        var ok = await TalkWebSocketEndpoint.HandleTranscribeAsync(loopbackHttp, clients, TestContext.Current.CancellationToken);
        Assert.NotNull(ok);
        Assert.False(stt.Disposed);
    }

    [Fact]
    public async Task SdkVoiceClients_prefers_personaplex_realtime_when_endpoint_is_configured()
    {
        var stt = new FakeSttClient("Hello");
        var tts = new FakeTtsClient();
        var config = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["IntoChatOS:Software:intochat:calls:PersonaPlexEndpoint"] = "http://192.168.50.38:8000/v1",
            })
            .Build();

        var clients = new SdkVoiceClients(stt: stt, tts: tts, configuration: config);
        Assert.True(ConversationId.TryParse("conv-pp", out var conv));
        var talk = await clients.Talk("owner", conv, TestContext.Current.CancellationToken);

        Assert.True(talk.IsReady);
        Assert.Null(talk.Cascaded);
        Assert.IsType<PersonaPlexRealtimeClient>(talk.Client);
        Assert.Equal("nvidia/personaplex-7b-v1", talk.Model?.Value);
        Assert.Equal(24_000, talk.InputRate);

        var builtUri = PersonaPlexRealtimeClient.BuildConnectionUri(
            new Uri("ws://192.168.50.38:8000/v1/voice/ws"),
            new Microsoft.Extensions.AI.RealtimeSessionOptions { Voice = "alloy", Instructions = "You are Ino." });
        Assert.Contains("voice=NATF2.pt", builtUri.Query, StringComparison.Ordinal);
        Assert.Contains("input_rate=24000", builtUri.Query, StringComparison.Ordinal);
    }

    private sealed class FakeSttClient(string transcript) : Microsoft.Extensions.AI.ISpeechToTextClient
    {
        public bool Disposed { get; private set; }
        public Task<Microsoft.Extensions.AI.SpeechToTextResponse> GetTextAsync(
            Stream audioSpeechStream, Microsoft.Extensions.AI.SpeechToTextOptions? options = null, CancellationToken cancellationToken = default)
            => Task.FromResult(new Microsoft.Extensions.AI.SpeechToTextResponse(transcript));

        public async IAsyncEnumerable<Microsoft.Extensions.AI.SpeechToTextResponseUpdate> GetStreamingTextAsync(
            Stream audioSpeechStream, Microsoft.Extensions.AI.SpeechToTextOptions? options = null, [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken cancellationToken = default)
        {
            await Task.Yield();
            yield return new Microsoft.Extensions.AI.SpeechToTextResponseUpdate(transcript);
        }

        public object? GetService(Type serviceType, object? serviceKey = null) => null;
        public void Dispose() => Disposed = true;
    }

    private sealed class FakeTtsClient : Microsoft.Extensions.AI.ITextToSpeechClient
    {
        public bool Disposed { get; private set; }
        public Task<Microsoft.Extensions.AI.TextToSpeechResponse> GetAudioAsync(
            string text, Microsoft.Extensions.AI.TextToSpeechOptions? options = null, CancellationToken cancellationToken = default)
            => Task.FromResult(new Microsoft.Extensions.AI.TextToSpeechResponse([new Microsoft.Extensions.AI.DataContent(new byte[480], "audio/pcm;rate=24000")]));

        public async IAsyncEnumerable<Microsoft.Extensions.AI.TextToSpeechResponseUpdate> GetStreamingAudioAsync(
            string text, Microsoft.Extensions.AI.TextToSpeechOptions? options = null, [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken cancellationToken = default)
        {
            await Task.Yield();
            yield return new Microsoft.Extensions.AI.TextToSpeechResponseUpdate([new Microsoft.Extensions.AI.DataContent(new byte[480], "audio/pcm;rate=24000")]);
        }

        public object? GetService(Type serviceType, object? serviceKey = null) => null;
        public void Dispose() => Disposed = true;
    }

    private sealed class FakeChatClient(string reply) : Microsoft.Extensions.AI.IChatClient
    {
        public Task<Microsoft.Extensions.AI.ChatResponse> GetResponseAsync(
            IEnumerable<Microsoft.Extensions.AI.ChatMessage> messages, Microsoft.Extensions.AI.ChatOptions? options = null, CancellationToken cancellationToken = default)
            => Task.FromResult(new Microsoft.Extensions.AI.ChatResponse(new Microsoft.Extensions.AI.ChatMessage(Microsoft.Extensions.AI.ChatRole.Assistant, reply)));

        public async IAsyncEnumerable<Microsoft.Extensions.AI.ChatResponseUpdate> GetStreamingResponseAsync(
            IEnumerable<Microsoft.Extensions.AI.ChatMessage> messages, Microsoft.Extensions.AI.ChatOptions? options = null, [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken cancellationToken = default)
        {
            await Task.Yield();
            yield return new Microsoft.Extensions.AI.ChatResponseUpdate(Microsoft.Extensions.AI.ChatRole.Assistant, reply);
        }

        public object? GetService(Type serviceType, object? serviceKey = null) => null;
        public void Dispose() { }
    }

    private sealed class FakeWebSocket : WebSocket
    {
        private readonly ConcurrentQueue<string> _incoming;
        private WebSocketState _state = WebSocketState.Open;

        public FakeWebSocket(IEnumerable<string> incoming)
            => _incoming = new ConcurrentQueue<string>(incoming);

        public ConcurrentQueue<string> SentMessages { get; } = new();
        public override WebSocketCloseStatus? CloseStatus => _state == WebSocketState.Closed ? WebSocketCloseStatus.NormalClosure : null;
        public override string? CloseStatusDescription => null;
        public override WebSocketState State => _state;
        public override string? SubProtocol => null;

        public override void Abort() => _state = WebSocketState.Aborted;
        public override void Dispose() => _state = WebSocketState.Closed;

        public override Task CloseAsync(WebSocketCloseStatus closeStatus, string? statusDescription, CancellationToken cancellationToken)
        {
            _state = WebSocketState.Closed;
            return Task.CompletedTask;
        }

        public override Task CloseOutputAsync(WebSocketCloseStatus closeStatus, string? statusDescription, CancellationToken cancellationToken)
        {
            _state = WebSocketState.Closed;
            return Task.CompletedTask;
        }

        public override Task<WebSocketReceiveResult> ReceiveAsync(ArraySegment<byte> buffer, CancellationToken cancellationToken)
        {
            if (!_incoming.TryDequeue(out var next))
            {
                _state = WebSocketState.CloseReceived;
                return Task.FromResult(new WebSocketReceiveResult(0, WebSocketMessageType.Close, true, WebSocketCloseStatus.NormalClosure, "eof"));
            }

            var bytes = Encoding.UTF8.GetBytes(next);
            bytes.CopyTo(buffer.Array!, buffer.Offset);
            return Task.FromResult(new WebSocketReceiveResult(bytes.Length, WebSocketMessageType.Text, true));
        }

        public override Task SendAsync(ArraySegment<byte> buffer, WebSocketMessageType messageType, bool endOfMessage, CancellationToken cancellationToken)
        {
            SentMessages.Enqueue(Encoding.UTF8.GetString(buffer.Array!, buffer.Offset, buffer.Count));
            return Task.CompletedTask;
        }
    }
}

public sealed class MeshCallSignalingAuthorizationFacts
{
    private static readonly DateTimeOffset FixedNow = new(2026, 12, 30, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task Unauthenticated_callers_receive_401_on_post_and_get()
    {
        var ct = TestContext.Current.CancellationToken;
        var broker = new MeshDirectCallSignalBroker(new FixedTimeProvider(FixedNow));
        var room = CreateActiveRoom("call-1", "alice", ["alice", "bob"]);
        var sp = BuildServices(room, currentCaller: null);

        var postHttp = CreatePostContext(sp, new MeshWebRtcSignalEnvelope("call-1", "bob", "alice", "sdp-offer", "offer", 1), hostBrain: "alice");
        var postResult = await MeshDirectCallSignalBroker.HandlePostSignalAsync("call-1", postHttp, broker, ct);
        Assert.Equal(StatusCodes.Status401Unauthorized, await ExecuteStatusCodeAsync(postResult, sp));

        broker.PostSignal(new MeshWebRtcSignalEnvelope("call-1", "alice", "bob", "sdp-offer", "offer", 1));
        var getHttp = CreateGetContext(sp, hostBrain: "alice");
        var getResult = await MeshDirectCallSignalBroker.HandleGetSignalsAsync("call-1", "bob", getHttp, broker, ct);
        Assert.Equal(StatusCodes.Status401Unauthorized, await ExecuteStatusCodeAsync(getResult, sp));

        // Ensure victim's mailbox was not drained by unauthenticated request.
        Assert.Single(broker.DrainSignals("call-1", "bob"));
    }

    [Fact]
    public async Task Guest_callers_receive_403_on_post_and_get()
    {
        var ct = TestContext.Current.CancellationToken;
        var broker = new MeshDirectCallSignalBroker(new FixedTimeProvider(FixedNow));
        var room = CreateActiveRoom("call-1", "alice", ["alice", "try-guest-1"]);
        var guest = Caller.OfPerson(new BrainId("try-guest-1"), "try-guest-1");
        var sp = BuildServices(room, currentCaller: guest);

        var postHttp = CreatePostContext(sp, new MeshWebRtcSignalEnvelope("call-1", "try-guest-1", "alice", "sdp-offer", "offer", 1), hostBrain: "alice");
        var postResult = await MeshDirectCallSignalBroker.HandlePostSignalAsync("call-1", postHttp, broker, ct);
        Assert.Equal(StatusCodes.Status403Forbidden, await ExecuteStatusCodeAsync(postResult, sp));

        var getHttp = CreateGetContext(sp, hostBrain: "alice");
        var getResult = await MeshDirectCallSignalBroker.HandleGetSignalsAsync("call-1", "try-guest-1", getHttp, broker, ct);
        Assert.Equal(StatusCodes.Status403Forbidden, await ExecuteStatusCodeAsync(getResult, sp));
    }

    [Fact]
    public async Task Authenticated_non_participants_and_friends_receive_403_on_post_and_get()
    {
        var ct = TestContext.Current.CancellationToken;
        var broker = new MeshDirectCallSignalBroker(new FixedTimeProvider(FixedNow));
        var room = CreateActiveRoom("call-1", "alice", ["alice", "bob"], attendees: ["past-peer"]);
        var eve = Caller.OfPerson(new BrainId("eve"), "eve");
        var friend = Caller.OfPerson(new BrainId("charlie"), "charlie");
        var pastAttendee = Caller.OfPerson(new BrainId("past-peer"), "past-peer");

        // Stranger Eve (neither participant nor friend)
        var eveSp = BuildServices(room, currentCaller: eve);
        var evePost = CreatePostContext(eveSp, new MeshWebRtcSignalEnvelope("call-1", "eve", "alice", "sdp-offer", "spoof", 1), hostBrain: "alice");
        Assert.Equal(StatusCodes.Status403Forbidden, await ExecuteStatusCodeAsync(
            await MeshDirectCallSignalBroker.HandlePostSignalAsync("call-1", evePost, broker, ct), eveSp));
        var eveGet = CreateGetContext(eveSp, hostBrain: "alice");
        Assert.Equal(StatusCodes.Status403Forbidden, await ExecuteStatusCodeAsync(
            await MeshDirectCallSignalBroker.HandleGetSignalsAsync("call-1", "eve", eveGet, broker, ct), eveSp));

        // Friend Charlie (friend of host, NOT an active call participant)
        var friendSp = BuildServices(room, currentCaller: friend, friends: [("alice", "charlie")]);
        var friendPost = CreatePostContext(friendSp, new MeshWebRtcSignalEnvelope("call-1", "charlie", "alice", "ice", "cand", 1), hostBrain: "alice");
        Assert.Equal(StatusCodes.Status403Forbidden, await ExecuteStatusCodeAsync(
            await MeshDirectCallSignalBroker.HandlePostSignalAsync("call-1", friendPost, broker, ct), friendSp));
        var friendGet = CreateGetContext(friendSp, hostBrain: "alice");
        Assert.Equal(StatusCodes.Status403Forbidden, await ExecuteStatusCodeAsync(
            await MeshDirectCallSignalBroker.HandleGetSignalsAsync("call-1", "charlie", friendGet, broker, ct), friendSp));

        // Past attendee who already left the call
        var pastSp = BuildServices(room, currentCaller: pastAttendee);
        var pastPost = CreatePostContext(pastSp, new MeshWebRtcSignalEnvelope("call-1", "past-peer", "alice", "ice", "cand", 1), hostBrain: "alice");
        Assert.Equal(StatusCodes.Status403Forbidden, await ExecuteStatusCodeAsync(
            await MeshDirectCallSignalBroker.HandlePostSignalAsync("call-1", pastPost, broker, ct), pastSp));
        var pastGet = CreateGetContext(pastSp, hostBrain: "alice");
        Assert.Equal(StatusCodes.Status403Forbidden, await ExecuteStatusCodeAsync(
            await MeshDirectCallSignalBroker.HandleGetSignalsAsync("call-1", "past-peer", pastGet, broker, ct), pastSp));

        // Stranger omitting hostBrain (defaults to eve's own brain where no room exists) must also get 403
        var eveNoHostPost = CreatePostContext(eveSp, new MeshWebRtcSignalEnvelope("call-1", "eve", "alice", "ice", "cand", 1));
        Assert.Equal(StatusCodes.Status403Forbidden, await ExecuteStatusCodeAsync(
            await MeshDirectCallSignalBroker.HandlePostSignalAsync("call-1", eveNoHostPost, broker, ct), eveSp));

        Assert.Empty(broker.DrainSignals("call-1", "alice"));
    }

    [Fact]
    public async Task Spoofed_fromPeerId_and_mismatched_get_peerId_receive_403_without_draining()
    {
        var ct = TestContext.Current.CancellationToken;
        var broker = new MeshDirectCallSignalBroker(new FixedTimeProvider(FixedNow));
        var room = CreateActiveRoom("call-1", "alice", ["alice", "bob"]);
        var bob = Caller.OfPerson(new BrainId("bob"), "bob");
        var bobSp = BuildServices(room, currentCaller: bob);

        // Bob tries to spoof FromPeerId = "alice"
        var spoofPost = CreatePostContext(bobSp, new MeshWebRtcSignalEnvelope("call-1", "alice", "alice", "sdp-offer", "spoofed", 1), hostBrain: "alice");
        var spoofResult = await MeshDirectCallSignalBroker.HandlePostSignalAsync("call-1", spoofPost, broker, ct);
        Assert.Equal(StatusCodes.Status403Forbidden, await ExecuteStatusCodeAsync(spoofResult, bobSp));
        Assert.Empty(broker.DrainSignals("call-1", "alice"));

        // Alice has a pending signal; Bob tries to drain Alice's mailbox
        broker.PostSignal(new MeshWebRtcSignalEnvelope("call-1", "bob", "alice", "sdp-answer", "secret-sdp", 2));
        var drainAliceHttp = CreateGetContext(bobSp, hostBrain: "alice");
        var drainAliceResult = await MeshDirectCallSignalBroker.HandleGetSignalsAsync("call-1", "alice", drainAliceHttp, broker, ct);
        Assert.Equal(StatusCodes.Status403Forbidden, await ExecuteStatusCodeAsync(drainAliceResult, bobSp));

        // Alice's mailbox must remain intact
        var remaining = broker.DrainSignals("call-1", "alice");
        Assert.Single(remaining);
        Assert.Equal("secret-sdp", remaining[0].Payload);
    }

    [Fact]
    public async Task Authorized_participants_can_post_with_bound_identity_and_drain_own_signals()
    {
        var ct = TestContext.Current.CancellationToken;
        var broker = new MeshDirectCallSignalBroker(new FixedTimeProvider(FixedNow));
        var room = CreateActiveRoom("call-1", "alice", ["alice", "bob"]);
        var alice = Caller.OfPerson(new BrainId("alice"), "alice");
        var bob = Caller.OfPerson(new BrainId("bob"), "bob");
        var aliceSp = BuildServices(room, currentCaller: alice);
        var bobSp = BuildServices(room, currentCaller: bob);

        // Bob posts with empty FromPeerId -> bound automatically to "bob"
        var bobPost = CreatePostContext(bobSp, new MeshWebRtcSignalEnvelope("ignored", "", "alice", "sdp-offer", "v=0", 10), hostBrain: "alice");
        var bobPostResult = await MeshDirectCallSignalBroker.HandlePostSignalAsync("call-1", bobPost, broker, ct);
        Assert.Equal(StatusCodes.Status202Accepted, await ExecuteStatusCodeAsync(bobPostResult, bobSp));

        // Alice (host) drains her own mailbox
        var aliceGet = CreateGetContext(aliceSp);
        var aliceGetResult = await MeshDirectCallSignalBroker.HandleGetSignalsAsync("call-1", "alice", aliceGet, broker, ct);
        var (statusCode, body) = await ExecuteWithBodyAsync(aliceGetResult, aliceSp);
        Assert.Equal(StatusCodes.Status200OK, statusCode);
        var envelopes = JsonSerializer.Deserialize(body, PluginsMediaJsonContext.Default.MeshWebRtcSignalEnvelopeArray);
        Assert.NotNull(envelopes);
        Assert.Single(envelopes);
        Assert.Equal("call-1", envelopes[0].CallId);
        Assert.Equal("bob", envelopes[0].FromPeerId);
        Assert.Equal("alice", envelopes[0].ToPeerId);
        Assert.Equal("v=0", envelopes[0].Payload);
    }

    [Fact]
    public async Task Remote_mesh_peer_with_valid_mtls_cert_and_grant_is_authorized_and_bound_to_grant_peer()
    {
        var ct = TestContext.Current.CancellationToken;
        var clock = new FixedTimeProvider(FixedNow);
        var broker = new MeshDirectCallSignalBroker(clock);
        var room = CreateActiveRoom("call-mesh", "alice", ["alice", "bob"]);

        using var aliceKey = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        using var bobKey = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        using var bobCert = PinnedPeerCertificateTools.CreateSelfSignedPeerCertificate(bobKey, "bob", FixedNow, TimeSpan.FromHours(1));
        using var eveKey = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        using var eveCert = PinnedPeerCertificateTools.CreateSelfSignedPeerCertificate(eveKey, "eve", FixedNow, TimeSpan.FromHours(1));

        var policy = new AllowListedCapabilityGrantTrustPolicy()
            .AddTrustedIssuer("alice", aliceKey.ExportSubjectPublicKeyInfo());
        var verifier = new CapabilityGrantVerifier(policy, clock);

        var bobGrant = CapabilityGrantVerifier.MintGrant(
            grantId: "grant-bob-1",
            issuerBrainId: new BrainId("alice"),
            issuerSigningKey: aliceKey,
            subjectPeerId: "bob",
            subjectPublicKeySpki: bobKey.ExportSubjectPublicKeyInfo(),
            allowedScopes: [MeshScopes.EnvelopeRelay],
            maxStorageBytes: 0,
            maxRequestsPerMinute: 60,
            issuedAtUtc: FixedNow.AddMinutes(-1),
            expiresAtUtc: FixedNow.AddHours(1));

        var eveGrant = CapabilityGrantVerifier.MintGrant(
            grantId: "grant-eve-1",
            issuerBrainId: new BrainId("alice"),
            issuerSigningKey: aliceKey,
            subjectPeerId: "eve",
            subjectPublicKeySpki: eveKey.ExportSubjectPublicKeyInfo(),
            allowedScopes: [MeshScopes.EnvelopeRelay],
            maxStorageBytes: 0,
            maxRequestsPerMinute: 60,
            issuedAtUtc: FixedNow.AddMinutes(-1),
            expiresAtUtc: FixedNow.AddHours(1));

        var sp = BuildServices(room, currentCaller: null, verifier: verifier, clock: clock);

        // Authorized remote mesh peer Bob posts using X-Mesh-Grant (Base64Url)
        var bobPost = CreatePostContext(sp, new MeshWebRtcSignalEnvelope("call-mesh", "bob", "alice", "ice", "cand-1", 42));
        bobPost.Connection.ClientCertificate = bobCert;
        bobPost.Request.Headers["X-Mesh-Grant"] = EncodeBase64UrlGrant(bobGrant);
        Assert.Equal(StatusCodes.Status202Accepted, await ExecuteStatusCodeAsync(
            await MeshDirectCallSignalBroker.HandlePostSignalAsync("call-mesh", bobPost, broker, ct), sp));

        // Bob drains his own mailbox using X-IntoChat-Mesh-Grant (Base64)
        broker.PostSignal(new MeshWebRtcSignalEnvelope("call-mesh", "alice", "bob", "ice", "cand-2", 43));
        var bobGet = CreateGetContext(sp);
        bobGet.Connection.ClientCertificate = bobCert;
        bobGet.Request.Headers[MeshGrantHeaders.GrantHeaderName] = MeshGrantHeaders.EncodeGrantHeader(bobGrant);
        var (bobStatus, bobBody) = await ExecuteWithBodyAsync(
            await MeshDirectCallSignalBroker.HandleGetSignalsAsync("call-mesh", "bob", bobGet, broker, ct), sp);
        Assert.Equal(StatusCodes.Status200OK, bobStatus);
        var bobSignals = JsonSerializer.Deserialize(bobBody, PluginsMediaJsonContext.Default.MeshWebRtcSignalEnvelopeArray);
        Assert.Single(bobSignals!);
        Assert.Equal("cand-2", bobSignals![0].Payload);

        // Bob cannot drain Alice's mailbox over mTLS
        var bobDrainAlice = CreateGetContext(sp);
        bobDrainAlice.Connection.ClientCertificate = bobCert;
        bobDrainAlice.Request.Headers[MeshGrantHeaders.GrantHeaderName] = MeshGrantHeaders.EncodeGrantHeader(bobGrant);
        Assert.Equal(StatusCodes.Status403Forbidden, await ExecuteStatusCodeAsync(
            await MeshDirectCallSignalBroker.HandleGetSignalsAsync("call-mesh", "alice", bobDrainAlice, broker, ct), sp));

        // Non-participant Eve with valid mTLS cert & grant is still denied 403 by CallAuthority
        var evePost = CreatePostContext(sp, new MeshWebRtcSignalEnvelope("call-mesh", "eve", "alice", "ice", "spoof", 44));
        evePost.Connection.ClientCertificate = eveCert;
        evePost.Request.Headers[MeshGrantHeaders.GrantHeaderName] = MeshGrantHeaders.EncodeGrantHeader(eveGrant);
        Assert.Equal(StatusCodes.Status403Forbidden, await ExecuteStatusCodeAsync(
            await MeshDirectCallSignalBroker.HandlePostSignalAsync("call-mesh", evePost, broker, ct), sp));

        // Missing grant header with client cert receives 401
        var missingGrant = CreateGetContext(sp);
        missingGrant.Connection.ClientCertificate = bobCert;
        Assert.Equal(StatusCodes.Status401Unauthorized, await ExecuteStatusCodeAsync(
            await MeshDirectCallSignalBroker.HandleGetSignalsAsync("call-mesh", "bob", missingGrant, broker, ct), sp));
    }

    private static string EncodeBase64UrlGrant(PeerCapabilityGrant grant)
    {
        var json = JsonSerializer.SerializeToUtf8Bytes(grant, MeshGrantJsonContext.Default.PeerCapabilityGrant);
        return Base64Url.EncodeToString(json);
    }

    private static CallRoomSnapshot CreateActiveRoom(
        string roomId,
        string hostBrain,
        string[] participantIds,
        string[]? attendees = null)
        => new(
            RoomId: roomId,
            ConversationId: "conv-1",
            IncludeIno: false,
            Media: CallMediaKind.Audio,
            AgentDispatched: false,
            AgentDispatchError: null,
            Participants: [.. participantIds.Select(static id => new CallRoomParticipant(id, id, IsHuman: true))],
            Invites: [],
            HostBrain: hostBrain,
            Attendees: attendees is null ? [] : [.. attendees.Select(static id => new CallRoomParticipant(id, id, IsHuman: true))]);

    private static ServiceProvider BuildServices(
        CallRoomSnapshot room,
        Caller? currentCaller,
        (string Host, string Peer)[]? friends = null,
        CapabilityGrantVerifier? verifier = null,
        TimeProvider? clock = null)
    {
        var services = new ServiceCollection();
        services.AddLogging();
        if (clock is not null) { services.AddSingleton(clock); }
        if (verifier is not null) { services.AddSingleton(verifier); }
        services.AddSingleton<ICallerAmbient>(new FakeCallerAmbient(currentCaller));
        var friendCheck = new FakeFriendCheck(friends ?? []);
        var authority = new CallAuthority(friendCheck, clock);
        services.AddSingleton(authority);
        services.AddSingleton<INeuronProxies>(new FakeNeuronProxies(room, authority, currentCaller));
        return services.BuildServiceProvider();
    }

    private static DefaultHttpContext CreatePostContext(
        IServiceProvider sp,
        MeshWebRtcSignalEnvelope envelope,
        string? hostBrain = null)
    {
        var http = new DefaultHttpContext { RequestServices = sp };
        var json = JsonSerializer.Serialize(envelope, PluginsMediaJsonContext.Default.MeshWebRtcSignalEnvelope);
        http.Request.Method = HttpMethods.Post;
        http.Request.ContentType = "application/json";
        http.Request.Body = new MemoryStream(Encoding.UTF8.GetBytes(json));
        if (!string.IsNullOrWhiteSpace(hostBrain))
        {
            http.Request.QueryString = new QueryString($"?hostBrain={Uri.EscapeDataString(hostBrain)}");
        }

        return http;
    }

    private static DefaultHttpContext CreateGetContext(IServiceProvider sp, string? hostBrain = null)
    {
        var http = new DefaultHttpContext { RequestServices = sp };
        http.Request.Method = HttpMethods.Get;
        if (!string.IsNullOrWhiteSpace(hostBrain))
        {
            http.Request.QueryString = new QueryString($"?hostBrain={Uri.EscapeDataString(hostBrain)}");
        }

        return http;
    }

    private static async Task<int> ExecuteStatusCodeAsync(IResult result, IServiceProvider sp)
    {
        var (statusCode, _) = await ExecuteWithBodyAsync(result, sp);
        return statusCode;
    }

    private static async Task<(int StatusCode, string Body)> ExecuteWithBodyAsync(IResult result, IServiceProvider sp)
    {
        var http = new DefaultHttpContext { RequestServices = sp };
        using var bodyStream = new MemoryStream();
        http.Response.Body = bodyStream;
        await result.ExecuteAsync(http);
        bodyStream.Position = 0;
        using var reader = new StreamReader(bodyStream, Encoding.UTF8);
        return (http.Response.StatusCode, await reader.ReadToEndAsync());
    }

    private sealed class FixedTimeProvider(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }

    private sealed class FakeCallerAmbient(Caller? current) : ICallerAmbient
    {
        public Caller? Current => current;
    }

    private sealed class FakeFriendCheck((string Host, string Peer)[] pairs) : IFriendCheck
    {
        public Task<bool> IsFriend(BrainId host, string handle, CancellationToken ct = default)
            => Task.FromResult(pairs.Any(p =>
                string.Equals(p.Host, host.Value, StringComparison.Ordinal)
                && string.Equals(p.Peer, handle, StringComparison.Ordinal)));
    }

    private sealed class FakeNeuronProxies(CallRoomSnapshot room, CallAuthority authority, Caller? currentCaller) : INeuronProxies
    {
        public TGrain Get<TGrain>(NeuronId id) where TGrain : class
        {
            if (typeof(TGrain) == typeof(ICallRoom))
            {
                var matched = string.Equals(id.Brain.Value, room.HostBrain, StringComparison.Ordinal)
                    && string.Equals(id.Key, room.RoomId, StringComparison.Ordinal);
                return (TGrain)(object)new FakeCallRoom(matched ? room : null, id.Brain, authority, currentCaller);
            }

            throw new NotSupportedException($"Unexpected grain proxy request: {typeof(TGrain).Name}");
        }
    }

    private sealed class FakeCallRoom(
        CallRoomSnapshot? snapshot,
        BrainId hostBrain,
        CallAuthority authority,
        Caller? currentCaller) : ICallRoom
    {
        public async Task<CallRoomSnapshot?> GetSnapshotAsync(CancellationToken ct = default)
        {
            if (snapshot is null) { return null; }
            if (currentCaller is not null && currentCaller.Brain != hostBrain)
            {
                _ = await authority.RequireAsync(snapshot, hostBrain, currentCaller, CallAct.Read, inviteCode: null, ct);
            }

            return snapshot;
        }

        public Task<CallRoomSnapshot> ConfigureAsync(string conversationId, bool includeIno, CallMediaKind media = CallMediaKind.Audio, CancellationToken ct = default)
            => throw new NotSupportedException();
        public Task<CallRoomJoinResult> JoinAsync(string conversationId, string participantId, string displayName, bool isHuman, bool? includeIno = null, string? inviteCode = null, CancellationToken ct = default)
            => throw new NotSupportedException();
        public Task LeaveAsync(string participantId, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<CallRoomSnapshot> IncludeInoAsync(CancellationToken ct = default) => throw new NotSupportedException();
        public Task MarkAgentDispatchedAsync(bool dispatched, string? error = null, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<CallRoomInvite> IssueInviteAsync(string conversationId, string code, DateTimeOffset expiresAtUtc, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<bool> IsInviteValidAsync(string code, DateTimeOffset nowUtc, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<bool> ShouldInoRespond(string? transcript, bool pushToAsk, int? fallbackHumanCount = null, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<IntoChat.Software.Calls.Contracts.CallTranscriptLine[]> ReadTranscriptAsync(int skip = 0, int take = 500, CancellationToken ct = default) => throw new NotSupportedException();
    }
}
