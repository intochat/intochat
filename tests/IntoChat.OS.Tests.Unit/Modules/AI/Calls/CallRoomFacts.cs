using System.Net;
using System.Net.Http.Json;
using System.Reflection;
using System.Text;
using System.Text.Json;
using Aspire.Hosting;
using Aspire.Hosting.ApplicationModel;
using DigitalBrain;
using DigitalBrain.Access;
using DigitalBrain.Brains;
using DigitalBrain.Capabilities.Connections.Connectors;
using DigitalBrain.Capabilities.Connections.Integrations;
using DigitalBrain.Capabilities.Http;
using DigitalBrain.Capabilities.Identity;
using DigitalBrain.Neurons;
using DigitalBrain.Testing;
using IntoChat.OS.Aspire.Hosting;
using IntoChat.OS.Host.Configuration;
using IntoChat.OS.Modules.AI;
using IntoChat.OS.Modules.AI.Agents;
using IntoChat.OS.Modules.AI.Aspire.Hosting;
using IntoChat.OS.Modules.AI.Calls;
using IntoChat.OS.Modules.AI.Calls.Application;
using IntoChat.OS.Modules.AI.Calls.Domain;
using IntoChat.OS.Modules.AI.Calls.Infrastructure;
using IntoChat.OS.Modules.AI.Calls.Presentation;
using ThreadRef = IntoChat.OS.Modules.Flutter.Conversations.ThreadRef;
using IntoChat.OS.Modules.AI.Models;
using IntoChat.OS.Modules.AI.Voice;
using IntoChat.OS.Modules.Identity.Accounts;
using IntoChat.OS.Modules.Identity.Contracts.Accounts;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace IntoChat.OS.Tests.Unit.Modules.AI.Calls;

public sealed class CallRoomFacts
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task CallRoomWakeWordLiveKitJwtDispatchTalkOptionsTargetResolutionAndHealthChecksHold()
    {
        var dm = new CallRoom(CallId.From("room-1"), "conv-1");
        dm.Join(new Participant(ParticipantId.From("alice"), "Alice", ParticipantKind.Human));
        Assert.False(dm.IsGroupCall);
        Assert.True(dm.ShouldInoRespond("what is on my calendar today?", pushToAsk: false));

        var grp = new CallRoom(CallId.From("room-2"), "conv-2");
        grp.Join(new Participant(ParticipantId.From("alice"), "Alice", ParticipantKind.Human));
        grp.Join(new Participant(ParticipantId.From("bob"), "Bob", ParticipantKind.Human));
        Assert.True(grp.IsGroupCall);
        Assert.False(grp.ShouldInoRespond("hey bob, did you see the PR?", pushToAsk: false, assistantHandle: "ino"));
        Assert.True(grp.ShouldInoRespond("Hey Ino, summarize the PR", pushToAsk: false, assistantHandle: "ino"));
        Assert.True(grp.ShouldInoRespond("can you check @ino?", pushToAsk: false, assistantHandle: "ino"));
        Assert.True(grp.ShouldInoRespond("quiet side comment", pushToAsk: true, assistantHandle: "ino"));

        var summon = new CallRoom(CallId.From("call-summon"), "conv-summon", includeIno: false);
        summon.Join(new Participant(ParticipantId.From("alice"), "Alice", ParticipantKind.Human));
        summon.MarkAgentDispatched(true);
        summon.SummonAssistant();
        Assert.True(summon.IncludeIno);
        Assert.False(summon.AgentDispatched);
        Assert.Equal(1, summon.HumanCount);

        var jwt = LiveKitMediaRoomAdapter.CreateLiveKitJwt("devkey", "secret", "room-42", "alice", "Alice", 1_700_000_000, 1_700_003_600);
        Assert.Equal(3, jwt.Split('.').Length);
        using (var doc = JsonDocument.Parse(Encoding.UTF8.GetString(Base64UrlDecode(jwt.Split('.')[1]))))
        {
            Assert.False(doc.RootElement.GetProperty("video").TryGetProperty("kind", out _));
            Assert.False(doc.RootElement.TryGetProperty("attributes", out _));
        }

        var agentJwt = LiveKitMediaRoomAdapter.CreateLiveKitJwt(
            "devkey", "secret", "room-42", "agent-ino", "Ino",
            1_700_000_000, 1_700_003_600, CallParticipantRole.Assistant);
        using (var doc = JsonDocument.Parse(Encoding.UTF8.GetString(Base64UrlDecode(agentJwt.Split('.')[1]))))
        {
            Assert.Equal("agent", doc.RootElement.GetProperty("video").GetProperty("kind").GetString());
            Assert.Equal("assistant", doc.RootElement.GetProperty("attributes").GetProperty("intoChat.role").GetString());
        }

        var adminJwt = LiveKitMediaRoomAdapter.CreateLiveKitAdminJwt("devkey", "secret", "call-room-99", 1_700_000_000L, 1_700_000_300L);
        using (var doc = JsonDocument.Parse(Encoding.UTF8.GetString(Base64UrlDecode(adminJwt.Split('.')[1]))))
        {
            Assert.Equal("devkey", doc.RootElement.GetProperty("iss").GetString());
            var video = doc.RootElement.GetProperty("video");
            Assert.True(video.GetProperty("roomAdmin").GetBoolean() && video.GetProperty("roomCreate").GetBoolean());
            Assert.Equal("call-room-99", video.GetProperty("room").GetString());
        }

        // JoinCallHandler dispatch & error surfacing
        var noInoTransport = new RecordingCallTransport(new AgentDispatchResult(Dispatched: true));
        var noInoToken = await new JoinCallHandler(new InMemoryCallRoomRepository(), noInoTransport)
            .HandleAsync(CallId.From("room-no-ino"), "conv-1", new Participant(ParticipantId.From("alice"), "Alice", ParticipantKind.Human), Ct, includeIno: false);
        Assert.Equal((0, false), (noInoTransport.DispatchCount, noInoToken.AgentDispatched));

        var failRooms = new InMemoryCallRoomRepository();
        var failHandler = new JoinCallHandler(failRooms, new RecordingCallTransport(new AgentDispatchResult(Dispatched: false, Error: "401 Unauthorized")));
        var failToken = await failHandler.HandleAsync(CallId.From("room-fail"), "conv-2", new Participant(ParticipantId.From("alice"), "Alice", ParticipantKind.Human), Ct, includeIno: true);
        Assert.Equal((false, "401 Unauthorized"), (failToken.AgentDispatched, failToken.AgentDispatchError));
        Assert.Equal("401 Unauthorized", (await failHandler.GetRoomStatusAsync(CallId.From("room-fail"), Ct))!.AgentDispatchError);

        // TalkEndpoint options
        var cloudOpts = TalkEndpoint.BuildSessionOptions(new TalkVoice(null, KnownModels.FoundryGptRealtime.Id, false, 24_000, null), "alloy", "Hi", null);
        Assert.Equal("gpt-realtime", cloudOpts.Model);
        // One caption ear for every call: the realtime session keeps no transcription of its own,
        // so no deployment-name or Hear-role mistake can decide whether captions appear.
        Assert.Null(cloudOpts.TranscriptionOptions);

        // Target canonicalization + distinct message IDs + readiness
        Assert.True(CallsEndpoints.TryResolveSharedCallTarget(null, "alice-brain/conversation/conversations/dm-alice-bob", new BrainId("bob-brain"), out var hostBrain, out var canonicalConvId));
        Assert.Equal((new BrainId("alice-brain"), "dm-alice-bob"), (hostBrain, canonicalConvId));
        Assert.True(CallsEndpoints.TryResolveSharedCallTarget(null, ThreadRef.Local(new BrainId("alice-brain"), "dm-alice-bob").ToWire(), new BrainId("bob-brain"), out var refHost, out var refConv));
        Assert.Equal((new BrainId("alice-brain"), "dm-alice-bob"), (refHost, refConv));
        Assert.Equal("call-dm-alice-bob", CallsEndpoints.NormalizeRoomId("call-alice-brain/conversation/conversations/dm-alice-bob", canonicalConvId));

        var run1 = IntoChat.OS.Modules.Flutter.Conversations.EntryIds.RunOf(new(CallsEndpoints.FormatCallMessageId("call-conv/1", "turn-1")));
        var run2 = IntoChat.OS.Modules.Flutter.Conversations.EntryIds.RunOf(new(CallsEndpoints.FormatCallMessageId("call-conv/1", "turn-2")));
        Assert.NotEqual(run1, run2);

        var readinessEgress = new RecordingEgress();
        var readiness = await new StartCallHandler(new StubVoiceClients(), new TalkTicketStore(TimeProvider.System), new ConfigurationBuilder().Build(), credentials: new MaterializingOpenAiCredentials("sk-readiness-key"))
            .GetReadinessAsync("owner", Ct);
        Assert.True(readiness.CloudWebRtcReady);
        Assert.Equal(0, readinessEgress.RequestCount);

        // LiveKit dispatch metadata, newline trimming, and health check
        var lkConfig = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["LiveKit:ServerUrl"] = "wss://intocchat-zdi6rzb9.livekit.cloud\n",
            ["LiveKit:ApiKey"] = "  APIRealCloudKey123\r\n",
            ["LiveKit:ApiSecret"] = "  SuperSecretLiveKitKeyMaterial99999\n",
            ["OpenAI:RealtimeModel"] = "gpt-realtime-custom",
        }).Build();
        var lkEgress = new RecordingEgress();
        var lkAdapter = new LiveKitMediaRoomAdapter(lkConfig, lkEgress, TimeProvider.System, Microsoft.Extensions.Logging.Abstractions.NullLogger<LiveKitMediaRoomAdapter>.Instance);
        Assert.True((await lkAdapter.DispatchAgentAsync(CallId.From("room-video"), "owner", "conv-video", new CallAgentDispatchOptions("claude-sonnet-5", "coral", true), Ct)).Dispatched);
        using (var outer = JsonDocument.Parse(lkEgress.LastRequestBody!))
        using (var meta = JsonDocument.Parse(outer.RootElement.GetProperty("metadata").GetString()!))
        {
            Assert.Equal(("owner", "claude-sonnet-5", "gpt-realtime-custom", "coral"),
                (meta.RootElement.GetProperty("brainId").GetString(), meta.RootElement.GetProperty("modelId").GetString(), meta.RootElement.GetProperty("realtimeModel").GetString(), meta.RootElement.GetProperty("voice").GetString()));
        }

        var nowBefore = TimeProvider.System.GetUtcNow().ToUnixTimeSeconds();
        var ticket = await lkAdapter.IssueJoinTokenAsync(CallId.From("call-main"), new Participant(ParticipantId.From("ext-alice"), "Alice", ParticipantKind.Human), Ct);
        Assert.Equal("wss://intocchat-zdi6rzb9.livekit.cloud", ticket.ServerUrl);
        using (var doc = JsonDocument.Parse(Encoding.UTF8.GetString(Base64UrlDecode(ticket.Token.Split('.')[1]))))
        {
            Assert.Equal("APIRealCloudKey123", doc.RootElement.GetProperty("iss").GetString());
            Assert.True(doc.RootElement.GetProperty("nbf").GetInt64() <= nowBefore - 25);
        }

        Assert.Equal(Microsoft.Extensions.Diagnostics.HealthChecks.HealthStatus.Unhealthy, (await new LiveKitHealthCheck(lkConfig, new StatusEgress(HttpStatusCode.Unauthorized), TimeProvider.System).CheckHealthAsync(new(), Ct)).Status);
        Assert.Equal(Microsoft.Extensions.Diagnostics.HealthChecks.HealthStatus.Healthy, (await new LiveKitHealthCheck(lkConfig, new StatusEgress(HttpStatusCode.OK), TimeProvider.System).CheckHealthAsync(new(), Ct)).Status);
    }

    [Fact]
    public async Task CallsEndpointsAndProblemDetailsEnforceAuthHideWorkerRoutesAndRedactStackTraces()
    {
        await using var os = TestOS.Local();
        var innerRooms = new InMemoryCallRoomRepository();
        var recordingRooms = new CallerRecordingCallRoomRepository(innerRooms, os.Callers);
        var transport = new RecordingCallTransport(new AgentDispatchResult(Dispatched: true));
        var invite = await new JoinCallHandler(innerRooms, transport).CreateInviteAsync(CallId.From("room-invite"), "conv-invite", TimeSpan.FromMinutes(30), Ct);

        await using var app = await StartCallsAppAsync(os, recordingRooms, transport, new RecordingNeuronProxies(os.Callers));
        var routeEndpoints = ((IEndpointRouteBuilder)app).DataSources.SelectMany(static ds => ds.Endpoints).OfType<RouteEndpoint>()
            .ToDictionary(static ep => ep.RoutePattern.RawText ?? string.Empty, StringComparer.OrdinalIgnoreCase);

        Assert.True(routeEndpoints.TryGetValue("/ai/calls/join-by-invite", out var endpoint));
        Assert.Null(endpoint!.Metadata.GetMetadata<IAllowAnonymous>());
        Assert.DoesNotContain("/ai/calls/worker/transcript", routeEndpoints.Keys);

        using var client = new HttpClient { BaseAddress = new Uri(app.Urls.Single()) };
        using var response = await client.PostAsJsonAsync("/ai/calls/join-by-invite", new JoinByInviteRequest(invite.InviteCode, "Guest User"), Ct);
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Empty(recordingRooms.ObservedCallers);

        // ProblemDetails RFC7807 redaction
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = "Development", ApplicationName = typeof(CallRoomFacts).Assembly.GetName().Name, ContentRootPath = Path.GetTempPath() });
        builder.WebHost.UseSetting(WebHostDefaults.PreventHostingStartupKey, "true").UseUrls("http://127.0.0.1:0");
        builder.Services.AddProblemDetails();
        await using var pdApp = builder.Build();
        DigitalBrain.Runtime.Http.Surface.ProblemDetailsExceptionHandling.UseProblemDetailsExceptionHandler(pdApp);
        pdApp.MapGet("/boom", new RequestDelegate(_ => throw new InvalidOperationException("Sensitive internal details")));
        pdApp.MapGet("/denied", new RequestDelegate(_ => throw new UnauthorizedAccessException("Cross-brain denied")));
        await pdApp.StartAsync(Ct);

        using var pdClient = new HttpClient { BaseAddress = new Uri(pdApp.Urls.Single()) };
        using var boom = await pdClient.GetAsync("/boom", Ct);
        var boomBody = await boom.Content.ReadAsStringAsync(Ct);
        Assert.Equal(HttpStatusCode.InternalServerError, boom.StatusCode);
        Assert.DoesNotContain("Sensitive internal details", boomBody, StringComparison.Ordinal);

        using var denied = await pdClient.GetAsync("/denied", Ct);
        Assert.Equal(HttpStatusCode.Forbidden, denied.StatusCode);
    }

    private sealed class StatusEgress(HttpStatusCode statusCode) : IEgress
    {
        public HttpClient Client(string name) => new(new StatusHandler(statusCode));

        private sealed class StatusHandler(HttpStatusCode code) : HttpMessageHandler
        {
            protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
                => Task.FromResult(new HttpResponseMessage(code)
                {
                    Content = new StringContent("{}", Encoding.UTF8, "application/json"),
                });
        }
    }

    private static async Task<WebApplication> StartCallsAppAsync(
        TestOS os,
        ICallRoomRepository rooms,
        ICallTransport transport,
        INeuronProxies proxies)
    {
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions
        {
            EnvironmentName = "Production",
            ApplicationName = typeof(CallRoomFacts).Assembly.GetName().Name,
            ContentRootPath = Path.GetTempPath(),
        });
        builder.WebHost.UseSetting(WebHostDefaults.PreventHostingStartupKey, "true");
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
        {
            [AuthKeys.Posture] = IdentityPosture.Secured.ToString(),
        });
        builder.Services.AddSingleton(os.Edge);
        builder.Services.AddSingleton<ICallerAmbient>(os.Callers);
        builder.Services.AddSingleton(rooms);
        builder.Services.AddSingleton(transport);
        builder.Services.AddSingleton<JoinCallHandler>();
        builder.Services.AddSingleton<StartCallHandler>(_ => null!);
        builder.Services.AddSingleton(proxies);
        builder.Services.AddOptions<AuthOptions>().BindConfiguration(AuthKeys.SectionName);

        var app = builder.Build();
        app.UseAccountSession();
        app.MapCallsEndpoints();
        await app.StartAsync(Ct);
        return app;
    }

    private static byte[] Base64UrlDecode(string input)
    {
        var padded = input.Replace('-', '+').Replace('_', '/');
        padded = (padded.Length % 4) switch
        {
            2 => padded + "==",
            3 => padded + "=",
            _ => padded,
        };
        return Convert.FromBase64String(padded);
    }

    private sealed class RecordingCallTransport(AgentDispatchResult result) : ICallTransport
    {
        public int DispatchCount { get; private set; }

        public Task<RoomJoinToken> ConnectAsync(CallId roomId, Participant participant, CancellationToken ct)
            => Task.FromResult(new RoomJoinToken("ws://localhost:7880", "tok.en.sig", roomId.Value, participant.Id.Value));

        public Task<AgentDispatchResult> DispatchAgentAsync(CallId roomId, string brainId, string conversationId, CancellationToken ct)
        {
            DispatchCount++;
            return Task.FromResult(result);
        }
    }

    private sealed class MaterializingOpenAiCredentials(string apiKey) : IAiCredentials
    {
        public Task<IntegrationSnapshot> StatusOf(string integrationId, CancellationToken cancellationToken = default)
            => Task.FromResult(new IntegrationSnapshot
            {
                IntegrationId = integrationId,
                Status = string.Equals(integrationId, "openai", StringComparison.Ordinal)
                    ? IntegrationStatus.Ready
                    : IntegrationStatus.Unconfigured,
                Revision = 1,
            });

        public Task<long> GenerationOf(string integrationId, CancellationToken cancellationToken = default)
            => Task.FromResult(1L);

        public Task<string?> BrainKey(string brainId, AiProvider provider, CancellationToken cancellationToken = default)
            => Task.FromResult<string?>(null);

        public Task<ReleasedIntegration> MaterializeAsync(string integrationId, CancellationToken cancellationToken = default)
            => Task.FromResult(new ReleasedIntegration
            {
                Values = new Dictionary<string, string>(StringComparer.Ordinal)
                {
                    [AiIntegrations.ApiKeyField] = apiKey,
                },
                Snapshot = new IntegrationSnapshot
                {
                    IntegrationId = integrationId,
                    Status = IntegrationStatus.Ready,
                    Revision = 1,
                },
            });

        public Task<string> ReleaseSecretAsync(string integrationId, string field, CancellationToken cancellationToken = default)
            => Task.FromResult(apiKey);
    }

    private sealed class RecordingEgress : IEgress
    {
        public int RequestCount { get; private set; }
        public string? LastAuthHeader { get; private set; }
        public string? LastRequestBody { get; private set; }

        public HttpClient Client(string name) => new(new Handler(this));

        private sealed class Handler(RecordingEgress owner) : HttpMessageHandler
        {
            protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            {
                owner.RequestCount++;
                owner.LastAuthHeader = request.Headers.Authorization?.ToString();
                if (request.Content is not null)
                {
                    owner.LastRequestBody = await request.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
                }
                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent(
                        JsonSerializer.Serialize(new { value = "ephemeral-secret-123" }),
                        Encoding.UTF8,
                        "application/json"),
                };
            }
        }
    }

#pragma warning disable MEAI001
    private sealed class StubVoiceClients : IVoiceClients
    {
        public Task<Voice<Microsoft.Extensions.AI.ISpeechToTextClient>> Hear(string brain, CancellationToken ct)
            => Task.FromResult(new Voice<Microsoft.Extensions.AI.ISpeechToTextClient>(null, null, "Not configured"));

        public Task<Voice<Microsoft.Extensions.AI.ITextToSpeechClient>> Speak(string brain, CancellationToken ct)
            => Task.FromResult(new Voice<Microsoft.Extensions.AI.ITextToSpeechClient>(null, null, "Not configured"));

        public Task<TalkVoice> Talk(string brain, ConversationId conversation, CancellationToken ct)
            => Task.FromResult(new TalkVoice(null, null, false, 16_000, "Not configured"));
    }
#pragma warning restore MEAI001

    private sealed class RecordingNeuronProxies(ICallerAmbient callers) : INeuronProxies
    {
        public List<Caller?> ObservedCallers { get; } = [];

        public T Get<T>(NeuronId id) where T : class
        {
            var proxy = DispatchProxy.Create<T, CallerRecordingDispatchProxy>();
            var recorder = (CallerRecordingDispatchProxy)(object)proxy;
            recorder.Callers = callers;
            recorder.Observed = ObservedCallers;
            return proxy;
        }
    }

    private class CallerRecordingDispatchProxy : DispatchProxy
    {
        public ICallerAmbient Callers { get; set; } = null!;
        public List<Caller?> Observed { get; set; } = null!;

        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
        {
            Observed.Add(Callers.Current);
            return targetMethod?.Name switch
            {
                nameof(ICallRoom.ShouldInoRespond) => Task.FromResult(true),
                nameof(IAgentTurnEngine.ExecuteTurnAsync) => Task.FromResult(new AgentTurnOutcome(true)),
                nameof(IntoChat.OS.Modules.Flutter.Conversations.IConversation.Read) => Task.FromResult(new IntoChat.OS.Modules.Flutter.Conversations.ConversationView(
                    ConversationId.Parse("conv-1"),
                    1,
                    [],
                    [],
                    null,
                    [],
                    false,
                    [])),
                _ => Task.CompletedTask,
            };
        }
    }

    private sealed class CallerRecordingCallRoomRepository(ICallRoomRepository inner, ICallerAmbient callers) : ICallRoomRepository
    {
        public List<Caller?> ObservedCallers { get; } = [];

        private Task<T> Record<T>(Func<Task<T>> next)
        {
            ObservedCallers.Add(callers.Current);
            return next();
        }

        private Task Record(Func<Task> next)
        {
            ObservedCallers.Add(callers.Current);
            return next();
        }

        public Task<CallRoomSnapshot?> FindAsync(CallId callId, CancellationToken ct)
            => Record(() => inner.FindAsync(callId, ct));

        public Task<CallRoomSnapshot?> FindAsync(BrainId hostBrain, CallId callId, CancellationToken ct)
            => Record(() => inner.FindAsync(hostBrain, callId, ct));

        public Task<CallRoomSnapshot?> FindByInviteCodeAsync(string inviteCode, DateTimeOffset nowUtc, CancellationToken ct)
            => Record(() => inner.FindByInviteCodeAsync(inviteCode, nowUtc, ct));

        public Task<CallRoomSnapshot> ConfigureAsync(
            BrainId hostBrain,
            CallId callId,
            string conversationId,
            bool includeIno,
            CallMedia media,
            CancellationToken ct)
            => Record(() => inner.ConfigureAsync(hostBrain, callId, conversationId, includeIno, media, ct));

        public Task<(CallRoomSnapshot Room, bool WasEmpty)> JoinParticipantAsync(
            BrainId hostBrain,
            CallId callId,
            string conversationId,
            Participant participant,
            bool? includeIno,
            string? inviteCode,
            CancellationToken ct)
            => Record(() => inner.JoinParticipantAsync(hostBrain, callId, conversationId, participant, includeIno, inviteCode, ct));

        public Task LeaveParticipantAsync(BrainId hostBrain, CallId callId, ParticipantId participantId, CancellationToken ct)
            => Record(() => inner.LeaveParticipantAsync(hostBrain, callId, participantId, ct));

        public Task<CallRoomSnapshot> IncludeInoAsync(BrainId hostBrain, CallId callId, CancellationToken ct)
            => Record(() => inner.IncludeInoAsync(hostBrain, callId, ct));

        public Task MarkAgentDispatchedAsync(BrainId hostBrain, CallId callId, bool dispatched, string? error, CancellationToken ct)
            => Record(() => inner.MarkAgentDispatchedAsync(hostBrain, callId, dispatched, error, ct));

        public Task<CallInvite> IssueInviteAsync(
            BrainId hostBrain,
            CallId callId,
            string conversationId,
            string code,
            DateTimeOffset expiresAtUtc,
            CancellationToken ct)
            => Record(() => inner.IssueInviteAsync(hostBrain, callId, conversationId, code, expiresAtUtc, ct));

        public Task<IntoChat.OS.Modules.AI.Calls.CallTranscriptLine[]> ReadTranscriptAsync(BrainId hostBrain, CallId callId, CancellationToken ct)
            => Record(() => inner.ReadTranscriptAsync(hostBrain, callId, ct));
    }

    private sealed class TestOsNeuronProxies(TestOS os) : INeuronProxies
    {
        public T Get<T>(NeuronId id) where T : class => os.Get<T>(id);
        public object Get(Type contract, NeuronId id) => throw new NotSupportedException();
    }

    [Neuron("ai.llm")]
    private sealed class StubTurnLlmNeuron : Neuron, IntoChat.OS.Modules.AI.Models.ILLM
    {
        public Task<IntoChat.OS.Modules.AI.Inference.ModelDescriptor> Describe(ModelSelection? selection = null)
            => Task.FromResult(new IntoChat.OS.Modules.AI.Inference.ModelDescriptor("stub", "stub", "stub", "1", IntoChat.OS.Modules.AI.Inference.CapabilitySupport.Supported, IntoChat.OS.Modules.AI.Inference.CapabilitySupport.Supported, IntoChat.OS.Modules.AI.Inference.CapabilitySupport.Supported));

        public Task<IntoChat.OS.Modules.AI.Inference.InferenceResult> Generate(IntoChat.OS.Modules.AI.Inference.InferenceRequest request, CancellationToken cancellationToken = default)
            => Task.FromResult(new IntoChat.OS.Modules.AI.Inference.InferenceResult([new IntoChat.OS.Modules.AI.Inference.AiMessage("assistant", [new IntoChat.OS.Modules.AI.Inference.AiText("Reply")])], "stop", null, null, "stub"));

        public async IAsyncEnumerable<IntoChat.OS.Modules.AI.Inference.InferenceUpdate> GenerateStreaming(IntoChat.OS.Modules.AI.Inference.InferenceRequest request, [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken cancellationToken = default)
        {
            yield return new IntoChat.OS.Modules.AI.Inference.InferenceUpdate("assistant", [new IntoChat.OS.Modules.AI.Inference.AiText("Reply")], "stop", null, null, null, "stub");
            await Task.CompletedTask;
        }

        public Task<string> Ask(string prompt, string? systemPrompt = null, ModelSelection? model = null, CancellationToken cancellationToken = default)
            => Task.FromResult($"Echo: {prompt}");

        public async IAsyncEnumerable<string> StreamAsync(string prompt, string? systemPrompt = null, ModelSelection? model = null, [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken cancellationToken = default)
        {
            yield return $"Echo: {prompt}";
            await Task.CompletedTask;
        }

        public async IAsyncEnumerable<string> StreamTurn(
            string prompt,
            string? systemPrompt = null,
            string[]? toolContracts = null,
            string? conversationKey = null,
            ModelSelection? model = null,
            bool includeOpenAppOperations = false,
            [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken cancellationToken = default)
        {
            yield return $"Echo: {prompt}";
            await Task.CompletedTask;
        }

        public Task<string> ClassifyJson(string prompt, string jsonSchema, string? systemPrompt = null, ModelSelection? model = null, CancellationToken cancellationToken = default)
            => Task.FromResult("""{"intent":"reply"}""");
    }
}
