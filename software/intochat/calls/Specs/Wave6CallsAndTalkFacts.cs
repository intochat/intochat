using IntoChat.Sdk.AI.Agents;
using IntoChat.Software.Calls.Infrastructure.Voice;
using System.Collections.Concurrent;
using System.Net;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using DigitalBrain;
using IntoChat.Access;
using IntoChat.Sdk.Identity;
using IntoChat.Sdk.Identity.Access;
using IntoChat.Sdk.Identity.Friends;
using IntoChat.Software.Calls.Application;
using IntoChat.Software.Calls.Infrastructure;
using IntoChat.Software.Calls.Infrastructure.Media;
using IntoChat.Software.Calls.Infrastructure.Wire;
using IntoChat.Software.Calls.Presentation;
using IntoChat.Sdk.AI.Voice;
using IntoChat.Software;
using IntoChat.Sdk.Connectors;
using IntoChat.Sdk.Tools;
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
    public async Task CallsScreen_separates_mute_from_device_picker_and_renders_fallback_notice_banner()
    {
        await using var harness = await IntoChat.Testing.SoftwareTestHarness<CallsSoftware>.StartAsync(
            IntoChat.Testing.SoftwareRuntimeMode.InMemory,
            defaultBrain: "owner",
            configureFakes: services => services.AddSingleton<IConfiguration>(new ConfigurationBuilder().Build()),
            ct: TestContext.Current.CancellationToken);
        using var scope = IntoChat.Sdk.Identity.Access.OrleansCallerAmbient.Instance.Enter(Caller.OfPerson(new BrainId("owner"), "owner"));
        var screen = (IntoChat.Software.Calls.Internal.CallsScreen)harness.Get<IntoChat.Software.Calls.Contracts.ICallsScreen>("default");

        await screen.On(new IntoChat.Software.Calls.Internal.CallsStartAssistantCall());
        await screen.On(new IntoChat.Software.Calls.Internal.CallsSyncDevices("""{"mics":["USB Headset Mic"],"speakers":["USB Headset Speaker"],"selectedMic":"USB Headset Mic"}"""));
        await screen.On(new IntoChat.Software.Calls.Internal.CallsSyncMediaState("""{"phase":"live","notice":"Microphone \"USB Headset Mic\" disconnected. Switched to System Default.","selectedMic":"System Default"}"""));

        var json = IntoChat.Sdk.UI.ViewValidation.Serialize(screen.Render());
        Assert.Contains("\"key\":\"btn:mic\"", json, StringComparison.Ordinal);
        Assert.Contains("\"signal\":\"calls.screen.toggle-mute\"", json, StringComparison.Ordinal);
        Assert.Contains("\"key\":\"btn:audio-devices\"", json, StringComparison.Ordinal);
        Assert.Contains("\"signal\":\"calls.screen.toggle-device-picker\"", json, StringComparison.Ordinal);
        Assert.Contains("\"key\":\"banner:calls-audio-notice\"", json, StringComparison.Ordinal);
        Assert.Contains("Switched to System Default.", json, StringComparison.Ordinal);
        Assert.Contains("System Default", json, StringComparison.Ordinal);

        await screen.On(new IntoChat.Software.Calls.Internal.CallsDismissAudioNotice());
        var dismissedJson = IntoChat.Sdk.UI.ViewValidation.Serialize(screen.Render());
        Assert.DoesNotContain("banner:calls-audio-notice", dismissedJson, StringComparison.Ordinal);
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
