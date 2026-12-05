using System.Reflection;
using System.Text;
using System.Text.Json;
using DigitalBrain;
using DigitalBrain.Access;
using DigitalBrain.Neurons;
using DigitalBrain.Testing;
using IntoChat.OS.Modules.AI.Calls;
using IntoChat.OS.Modules.AI.Calls.Application;
using IntoChat.OS.Modules.AI.Calls.Domain;
using IntoChat.OS.Modules.AI.Calls.Infrastructure;
using IntoChat.OS.Modules.AI.Calls.Presentation;
using IntoChat.OS.Modules.AI.Memory;
using IntoChat.OS.Modules.AI.Voice;
using IntoChat.OS.Modules.Apps.Tasks;
using IntoChat.OS.Modules.Behaviors;
using IntoChat.OS.Modules.Flutter.Conversations;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;
using CallParticipant = IntoChat.OS.Modules.AI.Calls.Domain.Participant;

namespace IntoChat.OS.Tests.Unit.Modules.AI.Calls;

public sealed class CallsP0FixesFacts
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task CallRoomNeuron_ConfigureAsync_ResetsStaleParticipantsAndAgentDispatched()
    {
        var brain = new BrainId("owner");
        await using var os = TestOS.Local(o => o.DefaultBrain = brain);
        os.Register<CallRoomNeuron>();

        using var owner = os.Edge.Enter(TestCallers.Stand(os.Edge.Person("owner", "owner", brain), Standing.Owner));
        var room = os.Get<ICallRoom>(ICallRoom.IdOf(brain, "call-main"));

        await room.ConfigureAsync("main", includeIno: true, CallMediaKind.Video, Ct);
        await room.JoinAsync("main", "owner", "Vlad", isHuman: true, includeIno: true, ct: Ct);
        await room.MarkAgentDispatchedAsync(dispatched: true, error: "old-error", ct: Ct);

        // Simulate a fresh call on the same deterministic room after an abrupt prior disconnect (no LeaveAsync).
        var reset = await room.ConfigureAsync("main", includeIno: true, CallMediaKind.Video, Ct);
        Assert.False(reset.AgentDispatched);
        Assert.Null(reset.AgentDispatchError);
        Assert.Empty(reset.Participants);

        // Joining again must report wasEmpty = true so JoinCallHandler re-joins the in-process C# agent.
        var rejoin = await room.JoinAsync("main", "owner", "Vlad", isHuman: true, includeIno: true, ct: Ct);
        Assert.True(rejoin.WasEmpty);
    }

    [Fact]
    public async Task CallRoomNeuron_LeaveAsync_ResetsAgentDispatchedOnlyWhenNoHumansRemain()
    {
        var brain = new BrainId("owner");
        await using var os = TestOS.Local(o => o.DefaultBrain = brain);
        os.Register<CallRoomNeuron>();

        using var owner = os.Edge.Enter(TestCallers.Stand(os.Edge.Person("owner", "owner", brain), Standing.Owner));
        var room = os.Get<ICallRoom>(ICallRoom.IdOf(brain, "call-group"));

        await room.ConfigureAsync("room-1", includeIno: true, CallMediaKind.Video, Ct);
        await room.JoinAsync("room-1", "owner", "Vlad", isHuman: true, includeIno: true, ct: Ct);
        await room.JoinAsync("room-1", "friend-1", "Elena", isHuman: true, includeIno: true, ct: Ct);
        await room.MarkAgentDispatchedAsync(dispatched: true, error: "transient", ct: Ct);

        // One human leaves, another remains: AgentDispatched stays true.
        await room.LeaveAsync("friend-1", Ct);
        var mid = await room.GetSnapshotAsync(Ct);
        Assert.NotNull(mid);
        Assert.True(mid!.AgentDispatched);
        Assert.Single(mid.Participants);

        // Last human leaves: AgentDispatched and AgentDispatchError reset.
        await room.LeaveAsync("owner", Ct);
        var empty = await room.GetSnapshotAsync(Ct);
        Assert.NotNull(empty);
        Assert.False(empty!.AgentDispatched);
        Assert.Null(empty.AgentDispatchError);
        Assert.Empty(empty.Participants);
    }

    [Theory]
    [InlineData("alloy", "alloy")]
    [InlineData("CORAL", "coral")]
    [InlineData("Marin", "marin")]
    [InlineData("cedar", "cedar")]
    [InlineData("default", "alloy")]
    [InlineData("Kore", "alloy")]
    [InlineData("Aoede", "alloy")]
    [InlineData("Puck", "alloy")]
    [InlineData("Charon", "alloy")]
    [InlineData("Fenrir", "alloy")]
    [InlineData("", "alloy")]
    [InlineData(null, "alloy")]
    public void VoiceSettings_ResolveOpenAiRealtimeVoice_MapsInvalidAndGeminiVoicesToFallback(string? input, string expected)
    {
        Assert.Equal(expected, VoiceSettings.ResolveOpenAiRealtimeVoice(input));
    }

    [Fact]
    public void VoiceSettings_ResolveOpenAiRealtimeVoice_UsesCustomValidFallback()
    {
        Assert.Equal("sage", VoiceSettings.ResolveOpenAiRealtimeVoice("Aoede", fallback: "Sage"));
        Assert.Equal("alloy", VoiceSettings.ResolveOpenAiRealtimeVoice("Aoede", fallback: "Kore"));
    }

    [Theory]
    [InlineData("main", "owner", "conversations/main")]
    [InlineData("conversations/main", "owner", "conversations/main")]
    [InlineData("owner/conversations/main", "owner", "conversations/main")]
    [InlineData("/owner/conversations/c-1234", "owner", "conversations/c-1234")]
    [InlineData("conversations/conversations/c-5678", "owner", "conversations/c-5678")]
    [InlineData("   ", "owner", "conversations/main")]
    public void CallsEndpoints_NormalizeConversationKey_StripsBrainAndRepeatedPrefixes(
        string raw,
        string brainId,
        string expected)
    {
        Assert.Equal(expected, CallsEndpoints.NormalizeConversationKey(raw, brainId));
    }

    [Fact]
    public async Task StartCallHandler_RoutesBothVoiceAndVideoToPeerRoomWhenLiveKitConfigured_AndFallsBackToWebSocketTalkOffline()
    {
        await using var os = TestOS.Local();
        var caller = os.Edge.Person("owner", "owner", new BrainId("owner"));
        var tickets = new TalkTicketStore(TimeProvider.System);
        var voiceClients = new ReadyTalkVoiceClients();

        // 1. LiveKit configured -> BOTH videoEnabled: false AND videoEnabled: true route to peer_room.
        var lkConfig = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { ["LiveKit:ServerUrl"] = "wss://intochat-test.livekit.cloud" })
            .Build();
        var rooms = new InMemoryCallRoomRepository();
        var configuredHandler = new StartCallHandler(new DummyWebRtcPort(), voiceClients, tickets, lkConfig, rooms);

        var voicePlan = await configuredHandler.HandleAsync(caller, "main", VoiceModePreference.Auto, includeIno: true, roomId: null, Ct, videoEnabled: false);
        Assert.Equal("peer_room", voicePlan.Kind);
        Assert.Equal("call-main", voicePlan.RoomId);
        Assert.True(voicePlan.IncludeIno);
        Assert.False(voicePlan.VideoEnabled);

        var videoPlan = await configuredHandler.HandleAsync(caller, "main", VoiceModePreference.Auto, includeIno: true, roomId: null, Ct, videoEnabled: true);
        Assert.Equal("peer_room", videoPlan.Kind);
        Assert.Equal("call-main", videoPlan.RoomId);
        Assert.True(videoPlan.IncludeIno);
        Assert.True(videoPlan.VideoEnabled);

        // 2. LiveKit NOT configured -> 1:1 audio falls back to websocket_talk (/ai/talk).
        var offlineConfig = new ConfigurationBuilder().Build();
        var offlineHandler = new StartCallHandler(new DummyWebRtcPort(), voiceClients, tickets, offlineConfig, rooms);

        var offlinePlan = await offlineHandler.HandleAsync(caller, "main", VoiceModePreference.Auto, includeIno: true, roomId: null, Ct, videoEnabled: false);
        Assert.Equal("websocket_talk", offlinePlan.Kind);
        Assert.StartsWith("/ai/talk?conversation=main&ticket=", offlinePlan.WebSocketUrl, StringComparison.Ordinal);
    }

    [Fact]
    public async Task JoinCallHandler_UsesInProcessAgentHost_SurfacesFailures_AndLeavesWhenRoomEmpties()
    {
        var rooms = new InMemoryCallRoomRepository();
        var transport = new NoOpCallTransport();
        var agentHost = new RecordingInoCallAgentHost(new AgentDispatchResult(Dispatched: true));
        var handler = new JoinCallHandler(rooms, transport, agentHost);

        // 1. includeIno = true -> joins via IInoCallAgentHost (no external Twirp dispatch)
        var joinToken = await handler.HandleAsync(
            CallId.From("room-pure-cs"),
            "main",
            new CallParticipant(ParticipantId.From("owner"), "Vlad", ParticipantKind.Human),
            Ct,
            includeIno: true,
            brainId: "owner",
            modelId: "gpt-realtime",
            voice: "coral");

        Assert.True(joinToken.AgentDispatched);
        Assert.Null(joinToken.AgentDispatchError);
        Assert.Single(agentHost.EnsureJoinedCalls);
        Assert.Equal(0, transport.DispatchCount);

        // 2. Last human leaves -> LeaveAsync notifies IInoCallAgentHost to stop session
        await handler.LeaveAsync(CallId.From("room-pure-cs"), ParticipantId.From("owner"), Ct, hostBrain: new BrainId("owner"));
        var leftRoom = Assert.Single(agentHost.LeftRooms);
        Assert.Equal("room-pure-cs", leftRoom.Value);

        // 3. Agent host failure surfaces cleanly on RoomJoinToken & CallRoomStatus
        var failingHost = new RecordingInoCallAgentHost(new AgentDispatchResult(Dispatched: false, Error: "LiveKit unreachable"));
        var failingHandler = new JoinCallHandler(new InMemoryCallRoomRepository(), transport, failingHost);
        var failedToken = await failingHandler.HandleAsync(
            CallId.From("room-err"),
            "main",
            new CallParticipant(ParticipantId.From("owner"), "Vlad", ParticipantKind.Human),
            Ct,
            includeIno: true,
            brainId: "owner");

        Assert.False(failedToken.AgentDispatched);
        Assert.Equal("LiveKit unreachable", failedToken.AgentDispatchError);
    }

    [Fact]
    public async Task InoLiveKitSessionHost_ParsesControlCommands_SerializesEvents_ResolvesUrls_AndDisposesCleanly()
    {
        // Control commands
        Assert.True(InoLiveKitSessionHost.TryParseControlCommand(Encoding.UTF8.GetBytes("""{"type":"interrupt"}"""), out var interruptCmd));
        Assert.Equal(CallControlCommandKind.Interrupt, interruptCmd.Kind);

        Assert.True(InoLiveKitSessionHost.TryParseControlCommand(Encoding.UTF8.GetBytes("""{"type":"push_to_ask","active":true}"""), out var ptaStart));
        Assert.Equal(CallControlCommandKind.PushToAsk, ptaStart.Kind);
        Assert.True(ptaStart.Active);

        Assert.True(InoLiveKitSessionHost.TryParseControlCommand(Encoding.UTF8.GetBytes("""{"type":"push_to_ask","active":false}"""), out var ptaStop));
        Assert.Equal(CallControlCommandKind.PushToAsk, ptaStop.Kind);
        Assert.False(ptaStop.Active);

        Assert.False(InoLiveKitSessionHost.TryParseControlCommand(Encoding.UTF8.GetBytes("""{"type":"unknown"}"""), out _));
        Assert.False(InoLiveKitSessionHost.TryParseControlCommand(Encoding.UTF8.GetBytes("not-json"), out _));

        // Event JSON schema matching Flutter LiveKitCallController
        using (var stateDoc = JsonDocument.Parse(InoLiveKitSessionHost.BuildStateEventJson("listening")))
        {
            Assert.Equal("state", stateDoc.RootElement.GetProperty("type").GetString());
            Assert.Equal("listening", stateDoc.RootElement.GetProperty("state").GetString());
        }
        using (var txDoc = JsonDocument.Parse(InoLiveKitSessionHost.BuildTranscriptEventJson("Ino", "Hello!", isFinal: true, "t-1")))
        {
            Assert.Equal("transcript", txDoc.RootElement.GetProperty("type").GetString());
            Assert.Equal("Ino", txDoc.RootElement.GetProperty("speaker").GetString());
            Assert.Equal("Hello!", txDoc.RootElement.GetProperty("text").GetString());
            Assert.True(txDoc.RootElement.GetProperty("isFinal").GetBoolean());
            Assert.Equal("t-1", txDoc.RootElement.GetProperty("turnId").GetString());
        }
        using (var toolDoc = JsonDocument.Parse(InoLiveKitSessionHost.BuildToolEventJson("c-1", "personal_memory_search", "done", "Searching memory")))
        {
            Assert.Equal("tool", toolDoc.RootElement.GetProperty("type").GetString());
            Assert.Equal("c-1", toolDoc.RootElement.GetProperty("callId").GetString());
            Assert.Equal("personal_memory_search", toolDoc.RootElement.GetProperty("name").GetString());
            Assert.Equal("done", toolDoc.RootElement.GetProperty("status").GetString());
        }
        using (var errDoc = JsonDocument.Parse(InoLiveKitSessionHost.BuildErrorEventJson("No provider")))
        {
            Assert.Equal("error", errDoc.RootElement.GetProperty("type").GetString());
            Assert.Equal("No provider", errDoc.RootElement.GetProperty("message").GetString());
        }

        // URL resolution + agent identity check
        var cfg = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["LiveKit:ServerUrl"] = "wss://pub.livekit.cloud",
                ["LiveKit:InternalUrl"] = "https://int.livekit.cloud",
            })
            .Build();
        Assert.Equal("wss://int.livekit.cloud", InoLiveKitSessionHost.ResolveConnectUrl(cfg));
        Assert.True(InoLiveKitSessionHost.IsAgentIdentity("agent-ino"));
        Assert.False(InoLiveKitSessionHost.IsAgentIdentity("owner"));

        // Unconfigured host returns clean failure and disposes cleanly
        await using var os = TestOS.Local();
        await using var host = new InoLiveKitSessionHost(
            new ConfigurationBuilder().Build(),
            new NoOpCallTransport(),
            new ReadyTalkVoiceClients(),
            new RecordingCuratedToolProxies(),
            brains: null!,
            os.Edge,
            TimeProvider.System,
            NullLogger<InoLiveKitSessionHost>.Instance);

        var result = await host.EnsureJoinedAsync(new BrainId("owner"), CallId.From("room-1"), "main", videoEnabled: false, null, Ct);
        Assert.False(result.Dispatched);
        Assert.Contains("ServerUrl", result.Error!, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void GeminiLiveRealtimeSession_BuildRealtimeMediaJson_SerializesImageJpegMediaChunk()
    {
        var base64 = Convert.ToBase64String([0xFF, 0xD8, 0xFF, 0xD9]);
        var json = GeminiLiveRealtimeSession.BuildRealtimeMediaJson(base64, "image/jpeg");

        using var doc = JsonDocument.Parse(json);
        var chunks = doc.RootElement.GetProperty("realtimeInput").GetProperty("mediaChunks");
        Assert.Equal(JsonValueKind.Array, chunks.ValueKind);
        var first = chunks[0];
        Assert.Equal("image/jpeg", first.GetProperty("mimeType").GetString());
        Assert.Equal(base64, first.GetProperty("data").GetString());
    }

    [Fact]
    public async Task TalkToolDispatcher_TryExecuteCuratedToolAsync_ExecutesAllFiveCuratedToolsInProcessWithDefaultKeys()
    {
        var proxies = new RecordingCuratedToolProxies();
        var brainId = new BrainId("owner");

        var (unknownFound, _) = await TalkToolDispatcher.TryExecuteCuratedToolAsync(proxies, brainId, "unknown_tool", null, Ct);
        Assert.False(unknownFound);

        var cases = new (string Tool, object Args, string ExpectedNeuronType, string ExpectedKey)[]
        {
            ("personal_memory_search", new { query = "Qdrant", person = "Elena", limit = 5 }, "ai.personal-memory", IPersonalMemory.DefaultKey),
            ("personal_memory_person_brief", new { nameOrEmail = "elena@example.com" }, "ai.personal-memory", IPersonalMemory.DefaultKey),
            ("personal_memory_import_exports", new { calendarPath = "cal.sqlite", plaudPath = "plaud.sqlite" }, "ai.memory-ingestor", IMemoryIngestor.DefaultKey),
            ("behavior_authoring_propose", new { scriptId = "s-1", title = "T1", csharpSource = "// src" }, "behavior.authoring", IBehaviorAuthoring.DefaultKey),
            ("tasks_create", new { title = "Ship P0", description = "LiveKit pure-C#" }, "tasks", ITasks.DefaultKey),
        };

        foreach (var (tool, args, expectedType, expectedKey) in cases)
        {
            proxies.Invocations.Clear();
            var (found, result) = await TalkToolDispatcher.TryExecuteCuratedToolAsync(
                proxies,
                brainId,
                tool,
                JsonSerializer.SerializeToElement(args),
                Ct);
            Assert.True(found);
            Assert.False(string.IsNullOrWhiteSpace(result));
            var call = Assert.Single(proxies.Invocations);
            Assert.Equal(expectedType, call.Id.Type);
            Assert.Equal(expectedKey, call.Id.Key);
            Assert.Equal("owner", call.Id.Brain.Value);
        }
    }

    private sealed class DummyWebRtcPort : IRealtimeWebRtcTokenPort
    {
        public Task<RealtimeWebRtcSessionTicket> MintSessionAsync(string brainId, string? voice, string? instructions, CancellationToken ct)
            => throw new InvalidOperationException("Direct WebRTC is retired.");

        public Task<(bool Ready, string? UnavailableReason)> CheckReadinessAsync(string brainId, CancellationToken ct)
            => Task.FromResult<(bool, string?)>((true, null));
    }

#pragma warning disable MEAI001 // Experimental Microsoft.Extensions.AI voice/realtime interfaces in unit test doubles.
    private sealed class ReadyTalkVoiceClients : IVoiceClients
    {
        public Task<Voice<ISpeechToTextClient>> Hear(string brain, CancellationToken ct)
            => Task.FromResult(new Voice<ISpeechToTextClient>(null, null, "unavailable"));

        public Task<Voice<ITextToSpeechClient>> Speak(string brain, CancellationToken ct)
            => Task.FromResult(new Voice<ITextToSpeechClient>(null, null, "unavailable"));

        public Task<TalkVoice> Talk(string brain, ConversationId conversation, CancellationToken ct)
            => Task.FromResult(new TalkVoice(new NoOpRealtimeClient(), Model: null, RecordsItself: true, InputRate: 16_000, Unavailable: null));
    }

    private sealed class NoOpRealtimeClient : IRealtimeClient
    {
        public Task<IRealtimeClientSession> CreateSessionAsync(RealtimeSessionOptions? sessionOptions = null, CancellationToken cancellationToken = default)
            => throw new NotSupportedException();

        public object? GetService(Type serviceType, object? serviceKey = null) => null;

        public void Dispose() { }
    }
#pragma warning restore MEAI001

    private sealed class NoOpCallTransport : IMediaRoomPort
    {
        public int DispatchCount { get; private set; }

        public Task<RoomJoinToken> IssueJoinTokenAsync(CallId roomId, CallParticipant participant, CancellationToken ct)
            => Task.FromResult(new RoomJoinToken("ws://localhost:7880", "tok.en.sig", roomId.Value, participant.Id.Value));

        public Task<AgentDispatchResult> DispatchAgentAsync(CallId roomId, string brainId, string conversationId, CancellationToken ct)
        {
            DispatchCount++;
            return Task.FromResult(new AgentDispatchResult(true));
        }
    }

    private sealed class RecordingInoCallAgentHost(AgentDispatchResult result) : IInoCallAgentHost
    {
        public List<(BrainId Brain, CallId RoomId, string ConversationId, bool VideoEnabled)> EnsureJoinedCalls { get; } = [];
        public List<CallId> LeftRooms { get; } = [];

        public Task<AgentDispatchResult> EnsureJoinedAsync(
            BrainId hostBrain,
            CallId roomId,
            string conversationId,
            bool videoEnabled,
            CallVoicePreferences? voicePreferences,
            CancellationToken ct = default)
        {
            EnsureJoinedCalls.Add((hostBrain, roomId, conversationId, videoEnabled));
            return Task.FromResult(result);
        }

        public Task LeaveAsync(CallId roomId, CancellationToken ct = default)
        {
            LeftRooms.Add(roomId);
            return Task.CompletedTask;
        }
    }

    private sealed class RecordingCuratedToolProxies : INeuronProxies
    {
        public List<(NeuronId Id, string Method)> Invocations { get; } = [];

        public T Get<T>(NeuronId id) where T : class
        {
            var proxy = DispatchProxy.Create<T, StubToolDispatchProxy>();
            var stub = (StubToolDispatchProxy)(object)proxy;
            stub.Id = id;
            stub.Invocations = Invocations;
            return proxy;
        }

        public object Get(Type contract, NeuronId id) => throw new NotSupportedException();
    }

    private class StubToolDispatchProxy : DispatchProxy
    {
        public NeuronId Id { get; set; }
        public List<(NeuronId Id, string Method)> Invocations { get; set; } = null!;

        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
        {
            var name = targetMethod?.Name ?? string.Empty;
            Invocations.Add((Id, name));
            return name switch
            {
                nameof(IPersonalMemory.Search) => Task.FromResult<PersonalMemoryHit[]>(
                    [new PersonalMemoryHit("doc-1", IVectorMemoryIndex.EpisodicSummariesCollection, "meeting", "Qdrant Review", "Discussed hybrid search", 0.92, DateTimeOffset.UtcNow)]),
                nameof(IPersonalMemory.PersonBrief) => Task.FromResult<PersonBriefResult?>(
                    new PersonBriefResult("Elena", "elena@example.com", "IntoChat", 2, ["Qdrant Review"], ["Ship P1"])),
                nameof(IMemoryIngestor.ImportSqliteExports) => Task.FromResult(
                    new MemoryIngestReport("owner", 1, 1, 1, 2, 4, 1, 1, 1)),
                nameof(IBehaviorAuthoring.ProposeScript) => Task.FromResult(
                    new BehaviorProposalOutcome(true, "abc123", "plan-1", [], [], [])),
                nameof(ITasks.Create) => Task.FromResult(
                    new TaskRecord("task-1", "Ship P0", "LiveKit pure-C#", IntoChat.OS.Modules.Apps.Tasks.TaskStatus.Queued, "Task", string.Empty, DateTimeOffset.UtcNow, DateTimeOffset.UtcNow)),
                _ => throw new NotSupportedException($"Unexpected tool invocation '{name}'."),
            };
        }
    }
}
