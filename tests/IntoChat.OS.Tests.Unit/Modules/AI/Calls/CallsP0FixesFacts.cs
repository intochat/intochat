using System.Net;
using System.Net.Http.Json;
using System.Reflection;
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
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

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

        // Joining again must report wasEmpty = true so JoinCallHandler re-dispatches ino-voice.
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
    public async Task WorkerToolEndpoint_RejectsMissingOrInvalidWorkerKey_AndUnknownTool_AndExecutesAllFiveCuratedTools()
    {
        await using var os = TestOS.Local();
        var proxies = new RecordingCuratedToolProxies();
        await using var app = await StartCallsEndpointHostAsync(os, proxies, workerKey: "test-worker-key");
        using var client = new HttpClient { BaseAddress = new Uri(app.Urls.Single()) };

        // 1. Missing worker key -> 401
        using (var unauth = await client.PostAsJsonAsync(
            "/ai/calls/worker/tool",
            new WorkerToolCallRequest("owner", "tasks_create", JsonSerializer.SerializeToElement(new { title = "T" })),
            Ct))
        {
            Assert.Equal(HttpStatusCode.Unauthorized, unauth.StatusCode);
        }

        // 2. Wrong worker key -> 401
        using (var wrongKeyReq = new HttpRequestMessage(HttpMethod.Post, "/ai/calls/worker/tool")
        {
            Content = JsonContent.Create(new WorkerToolCallRequest("owner", "tasks_create")),
        })
        {
            wrongKeyReq.Headers.Add("X-Call-Worker-Key", "wrong-key");
            using var wrongKeyResp = await client.SendAsync(wrongKeyReq, Ct);
            Assert.Equal(HttpStatusCode.Unauthorized, wrongKeyResp.StatusCode);
        }

        // 3. Unknown tool -> 400
        using (var unknownReq = AuthedToolRequest("test-worker-key", new WorkerToolCallRequest("owner", "unknown_tool")))
        using (var unknownResp = await client.SendAsync(unknownReq, Ct))
        {
            Assert.Equal(HttpStatusCode.BadRequest, unknownResp.StatusCode);
        }

        // 4. All 5 curated tools -> 200 OK with Succeeded = true and canonical DefaultKeys
        var cases = new (string Tool, object Args, string ExpectedNeuronType, string ExpectedKey)[]
        {
            ("personal_memory_search", new { query = "Qdrant", person = "Elena", limit = 5 }, "ai.personal-memory", IPersonalMemory.DefaultKey),
            ("personal_memory_person_brief", new { nameOrEmail = "elena@example.com" }, "ai.personal-memory", IPersonalMemory.DefaultKey),
            ("personal_memory_import_exports", new { calendarPath = "cal.sqlite", plaudPath = "plaud.sqlite" }, "ai.memory-ingestor", IMemoryIngestor.DefaultKey),
            ("behavior_authoring_propose", new { scriptId = "s-1", title = "T1", csharpSource = "// src" }, "behavior.authoring", IBehaviorAuthoring.DefaultKey),
            ("tasks_create", new { title = "Ship P0", description = "LiveKit fix" }, "tasks", ITasks.DefaultKey),
        };

        foreach (var (tool, args, expectedType, expectedKey) in cases)
        {
            proxies.Invocations.Clear();
            using var req = AuthedToolRequest(
                "test-worker-key",
                new WorkerToolCallRequest("owner", tool, JsonSerializer.SerializeToElement(args), CallId: "c1", RoomId: "call-main", ConversationId: "main"));
            using var resp = await client.SendAsync(req, Ct);
            Assert.Equal(HttpStatusCode.OK, resp.StatusCode);

            var body = await resp.Content.ReadFromJsonAsync<WorkerToolCallResponse>(Ct);
            Assert.NotNull(body);
            Assert.True(body!.Succeeded, $"Tool '{tool}' failed: {body.Error}");
            Assert.False(string.IsNullOrWhiteSpace(body.Result));
            var call = Assert.Single(proxies.Invocations);
            Assert.Equal(expectedType, call.Id.Type);
            Assert.Equal(expectedKey, call.Id.Key);
            Assert.Equal("owner", call.Id.Brain.Value);
        }
    }

    private static HttpRequestMessage AuthedToolRequest(string key, WorkerToolCallRequest body)
    {
        var req = new HttpRequestMessage(HttpMethod.Post, "/ai/calls/worker/tool")
        {
            Content = JsonContent.Create(body),
        };
        req.Headers.Add("X-Call-Worker-Key", key);
        return req;
    }

    private static async Task<WebApplication> StartCallsEndpointHostAsync(TestOS os, INeuronProxies proxies, string workerKey)
    {
        var builder = WebApplication.CreateBuilder();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
        {
            [$"{LiveKitOptions.SectionName}:WorkerKey"] = workerKey,
        });
        builder.Services.AddSingleton(os.Edge);
        builder.Services.AddSingleton(os.Callers);
        builder.Services.AddSingleton(proxies);
        builder.Services.AddSingleton<ICallRoomRepository, InMemoryCallRoomRepository>();
        builder.Services.AddSingleton<ICallTransport>(new NoOpCallTransport());
        builder.Services.AddSingleton<JoinCallHandler>();
        builder.Services.AddSingleton<StartCallHandler>(_ => null!);
        builder.Services.AddSingleton<IRealtimeWebRtcTokenPort>(_ => null!);

        var app = builder.Build();
        app.MapCallsEndpoints();
        await app.StartAsync(Ct);
        return app;
    }

    private sealed class NoOpCallTransport : ICallTransport
    {
        public Task<RoomJoinToken> ConnectAsync(CallRoom room, Participant participant, CancellationToken ct)
            => Task.FromResult(new RoomJoinToken("ws://localhost:7880", "tok", room.Id.Value, participant.Id.Value));

        public Task<AgentDispatchResult> DispatchAgentAsync(CallId roomId, string brainId, string conversationId, CancellationToken ct)
            => Task.FromResult(new AgentDispatchResult(true));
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
                    new TaskRecord("task-1", "Ship P0", "LiveKit fix", IntoChat.OS.Modules.Apps.Tasks.TaskStatus.Queued, "Task", string.Empty, DateTimeOffset.UtcNow, DateTimeOffset.UtcNow)),
                _ => throw new NotSupportedException($"Unexpected tool invocation '{name}'."),
            };
        }
    }
}
