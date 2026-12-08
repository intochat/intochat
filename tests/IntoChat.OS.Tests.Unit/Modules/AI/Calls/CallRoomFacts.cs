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
        Assert.False(room.ShouldInoRespond("hey bob, did you see the PR?", pushToAsk: false, assistantHandle: "ino"));
        Assert.True(room.ShouldInoRespond("Hey Ino, summarize the PR", pushToAsk: false, assistantHandle: "ino"));
        Assert.True(room.ShouldInoRespond("Ino, what do you think?", pushToAsk: false, assistantHandle: "ino"));
        Assert.True(room.ShouldInoRespond("can you check @ino?", pushToAsk: false, assistantHandle: "ino"));
        Assert.True(room.ShouldInoRespond("quiet side comment", pushToAsk: true, assistantHandle: "ino"));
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

    [Fact]
    public void LiveKit_admin_jwt_includes_room_roomAdmin_roomCreate_and_nbf()
    {
        var nbf = 1_700_000_000L;
        var exp = 1_700_000_300L;
        var jwt = LiveKitMediaRoomAdapter.CreateLiveKitAdminJwt(
            apiKey: "devkey",
            apiSecret: "secret",
            roomName: "call-room-99",
            nbf: nbf,
            exp: exp);

        var parts = jwt.Split('.');
        Assert.Equal(3, parts.Length);

        var payloadJson = Encoding.UTF8.GetString(Base64UrlDecode(parts[1]));
        using var doc = JsonDocument.Parse(payloadJson);
        var root = doc.RootElement;
        Assert.Equal("devkey", root.GetProperty("iss").GetString());
        Assert.Equal(nbf, root.GetProperty("nbf").GetInt64());
        Assert.Equal(exp, root.GetProperty("exp").GetInt64());

        var video = root.GetProperty("video");
        Assert.True(video.GetProperty("roomAdmin").GetBoolean());
        Assert.True(video.GetProperty("roomCreate").GetBoolean());
        Assert.Equal("call-room-99", video.GetProperty("room").GetString());
    }

    [Fact]
    public async Task JoinCallHandler_skips_dispatch_when_IncludeIno_is_false()
    {
        var rooms = new InMemoryCallRoomRepository();
        var transport = new RecordingCallTransport(new AgentDispatchResult(Dispatched: true));
        var handler = new JoinCallHandler(rooms, transport);

        var token = await handler.HandleAsync(
            CallId.From("room-no-ino"),
            "conv-1",
            new Participant(ParticipantId.From("alice"), "Alice", ParticipantKind.Human),
            Ct,
            includeIno: false);

        Assert.Equal(0, transport.DispatchCount);
        Assert.False(token.AgentDispatched);
        Assert.Null(token.AgentDispatchError);
    }

    [Fact]
    public async Task JoinCallHandler_surfaces_agent_dispatch_failure_on_token_and_status()
    {
        var rooms = new InMemoryCallRoomRepository();
        var transport = new RecordingCallTransport(new AgentDispatchResult(Dispatched: false, Error: "401 Unauthorized"));
        var handler = new JoinCallHandler(rooms, transport);

        var token = await handler.HandleAsync(
            CallId.From("room-fail"),
            "conv-2",
            new Participant(ParticipantId.From("alice"), "Alice", ParticipantKind.Human),
            Ct,
            includeIno: true);

        Assert.Equal(1, transport.DispatchCount);
        Assert.False(token.AgentDispatched);
        Assert.Equal("401 Unauthorized", token.AgentDispatchError);

        var status = await handler.GetRoomStatusAsync(CallId.From("room-fail"), Ct);
        Assert.NotNull(status);
        Assert.False(status!.AgentDispatched);
        Assert.Equal("401 Unauthorized", status.AgentDispatchError);
    }

    [Fact]
    public void TalkEndpoint_sets_TranscriptionOptions_and_strips_foundry_prefix_from_realtime_model()
    {
        var foundryTalk = new TalkVoice(Client: null, Model: KnownModels.FoundryGptRealtime.Id, RecordsItself: false, InputRate: 24_000, Unavailable: null);
        var cloudOptions = TalkEndpoint.BuildSessionOptions(foundryTalk, "alloy", "Hi", curatedTools: null);
        Assert.Equal("gpt-realtime", cloudOptions.Model);
        Assert.NotNull(cloudOptions.TranscriptionOptions);
        Assert.Equal(KnownModels.Gpt4oTranscribe.Id.Value, cloudOptions.TranscriptionOptions!.ModelId);

        var localTalk = new TalkVoice(Client: null, Model: null, RecordsItself: true, InputRate: 16_000, Unavailable: null);
        var localOptions = TalkEndpoint.BuildSessionOptions(localTalk, "alloy", null, curatedTools: null);
        Assert.Null(localOptions.TranscriptionOptions);
    }

    [Fact]
    public async Task CallsEndpoints_join_by_invite_route_requires_authentication_and_no_worker_routes_exist()
    {
        await using var os = TestOS.Local();
        var rooms = new InMemoryCallRoomRepository();
        var transport = new RecordingCallTransport(new AgentDispatchResult(Dispatched: true));
        await using var app = await StartCallsAppAsync(os, rooms, transport, new RecordingNeuronProxies(os.Callers));

        var routeEndpoints = ((IEndpointRouteBuilder)app).DataSources
            .SelectMany(static ds => ds.Endpoints)
            .OfType<RouteEndpoint>()
            .ToDictionary(static ep => ep.RoutePattern.RawText ?? string.Empty, StringComparer.OrdinalIgnoreCase);

        Assert.True(routeEndpoints.TryGetValue("/ai/calls/join-by-invite", out var endpoint), "Expected route '/ai/calls/join-by-invite' to be mapped.");
        Assert.Null(endpoint!.Metadata.GetMetadata<IAllowAnonymous>());

        // Zero Python external worker callback routes exist in the pure-C# architecture.
        Assert.DoesNotContain("/ai/calls/worker/transcript", routeEndpoints.Keys);
        Assert.DoesNotContain("/ai/calls/worker/brain-turn", routeEndpoints.Keys);
        Assert.DoesNotContain("/ai/calls/worker/exchange", routeEndpoints.Keys);
        Assert.DoesNotContain("/ai/calls/worker/tool", routeEndpoints.Keys);
    }

    [Fact]
    public async Task CallsEndpoints_join_by_invite_rejects_anonymous_requests_with_401_to_prevent_resource_waste()
    {
        await using var os = TestOS.Local();
        var innerRooms = new InMemoryCallRoomRepository();
        var recordingRooms = new CallerRecordingCallRoomRepository(innerRooms, os.Callers);
        var transport = new RecordingCallTransport(new AgentDispatchResult(Dispatched: true));
        var seeder = new JoinCallHandler(innerRooms, transport);
        var invite = await seeder.CreateInviteAsync(CallId.From("room-invite"), "conv-invite", TimeSpan.FromMinutes(30), Ct);

        await using var app = await StartCallsAppAsync(os, recordingRooms, transport, new RecordingNeuronProxies(os.Callers));
        using var client = new HttpClient { BaseAddress = new Uri(app.Urls.Single()) };

        using var response = await client.PostAsJsonAsync(
            "/ai/calls/join-by-invite",
            new JoinByInviteRequest(invite.InviteCode, "Guest User"),
            Ct);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Empty(recordingRooms.ObservedCallers);
    }

    [Fact]
    public void CallsEndpoints_TryResolveSharedCallTarget_canonicalizes_cross_brain_conversation_and_room_ids()
    {
        var bobBrain = new BrainId("bob-brain");
        Assert.True(CallsEndpoints.TryResolveSharedCallTarget(
            requestedHostBrain: null,
            rawConversationId: "alice-brain/conversation/conversations/dm-alice-bob",
            callerBrain: bobBrain,
            out var hostBrain,
            out var canonicalConvId));

        Assert.Equal(new BrainId("alice-brain"), hostBrain);
        Assert.Equal("dm-alice-bob", canonicalConvId);
        Assert.Equal("call-dm-alice-bob", CallsEndpoints.NormalizeRoomId("call-alice-brain/conversation/conversations/dm-alice-bob", canonicalConvId));
        Assert.Equal("call-dm-alice-bob", CallsEndpoints.NormalizeRoomId("call-dm-alice-bob", canonicalConvId));
    }

    [Fact]
    public async Task StartCallHandler_GetReadinessAsync_checks_credentials_without_minting_live_realtime_session()
    {
        var credentials = new MaterializingOpenAiCredentials("sk-readiness-key");
        var config = new ConfigurationBuilder().Build();
        var egress = new RecordingEgress();
        var handler = new StartCallHandler(new StubVoiceClients(), new TalkTicketStore(TimeProvider.System), config, credentials: credentials);

        var readiness = await handler.GetReadinessAsync("owner", Ct);

        Assert.True(readiness.CloudWebRtcReady);
        Assert.Null(readiness.CloudUnavailableReason);
        Assert.Equal(0, egress.RequestCount);
    }

    [Fact]
    public async Task LiveKitMediaRoomAdapter_DispatchAgentAsync_forwards_model_voice_and_videoEnabled_metadata()
    {
        var config = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["LiveKit:ServerUrl"] = "ws://localhost:7880",
                ["LiveKit:ApiKey"] = "devkey",
                ["LiveKit:ApiSecret"] = "secret",
                ["OpenAI:RealtimeModel"] = "gpt-realtime-custom",
            })
            .Build();
        var egress = new RecordingEgress();
        var adapter = new LiveKitMediaRoomAdapter(config, egress, TimeProvider.System, Microsoft.Extensions.Logging.Abstractions.NullLogger<LiveKitMediaRoomAdapter>.Instance);

        var result = await adapter.DispatchAgentAsync(
            CallId.From("room-video"),
            "owner",
            "conv-video",
            new CallAgentDispatchOptions(ModelId: "claude-sonnet-5", Voice: "coral", VideoEnabled: true),
            Ct);

        Assert.True(result.Dispatched);
        Assert.NotNull(egress.LastRequestBody);
        using var outer = JsonDocument.Parse(egress.LastRequestBody!);
        var metaJson = outer.RootElement.GetProperty("metadata").GetString();
        Assert.NotNull(metaJson);
        using var meta = JsonDocument.Parse(metaJson!);
        Assert.Equal("owner", meta.RootElement.GetProperty("brainId").GetString());
        Assert.True(meta.RootElement.GetProperty("videoEnabled").GetBoolean());
        Assert.Equal("claude-sonnet-5", meta.RootElement.GetProperty("modelId").GetString());
        Assert.Equal("gpt-realtime-custom", meta.RootElement.GetProperty("realtimeModel").GetString());
        Assert.Equal("coral", meta.RootElement.GetProperty("voice").GetString());
    }

    [Fact]
    public async Task ProblemDetails_exception_handler_returns_rfc7807_json_without_stack_trace()
    {
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions
        {
            EnvironmentName = "Development",
            ApplicationName = typeof(CallRoomFacts).Assembly.GetName().Name,
            ContentRootPath = Path.GetTempPath(),
        });
        builder.WebHost.UseSetting(WebHostDefaults.PreventHostingStartupKey, "true");
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Services.AddProblemDetails();

        await using var app = builder.Build();
        DigitalBrain.Runtime.Http.Surface.ProblemDetailsExceptionHandling.UseProblemDetailsExceptionHandler(app);
        app.MapGet("/boom", new RequestDelegate(_ => throw new InvalidOperationException("Sensitive internal details")));
        app.MapGet("/denied", new RequestDelegate(_ => throw new UnauthorizedAccessException("Cross-brain denied")));
        await app.StartAsync(Ct);

        using var client = new HttpClient { BaseAddress = new Uri(app.Urls.Single()) };

        using var boom = await client.GetAsync("/boom", Ct);
        Assert.Equal(HttpStatusCode.InternalServerError, boom.StatusCode);
        Assert.Equal("application/problem+json", boom.Content.Headers.ContentType?.MediaType);
        var boomBody = await boom.Content.ReadAsStringAsync(Ct);
        Assert.DoesNotContain("Sensitive internal details", boomBody, StringComparison.Ordinal);
        Assert.DoesNotContain("System.InvalidOperationException", boomBody, StringComparison.Ordinal);
        using (var doc = JsonDocument.Parse(boomBody))
        {
            Assert.Equal(500, doc.RootElement.GetProperty("status").GetInt32());
            Assert.Equal("An unexpected error occurred.", doc.RootElement.GetProperty("title").GetString());
        }

        using var denied = await client.GetAsync("/denied", Ct);
        Assert.Equal(HttpStatusCode.Forbidden, denied.StatusCode);
        Assert.Equal("application/problem+json", denied.Content.Headers.ContentType?.MediaType);
        using (var doc = JsonDocument.Parse(await denied.Content.ReadAsStringAsync(Ct)))
        {
            Assert.Equal(403, doc.RootElement.GetProperty("status").GetInt32());
            Assert.Equal("Cross-brain denied", doc.RootElement.GetProperty("detail").GetString());
        }
    }

    [Fact]
    public void FormatCallMessageId_produces_distinct_run_ids_across_consecutive_turns()
    {
        var msg1 = CallsEndpoints.FormatCallMessageId("call-conv/1", "turn-1");
        var msg2 = CallsEndpoints.FormatCallMessageId("call-conv/1", "turn-2");

        var run1 = IntoChat.OS.Modules.Flutter.Conversations.EntryIds.RunOf(new IntoChat.OS.Modules.Flutter.Conversations.EntryId(msg1));
        var run2 = IntoChat.OS.Modules.Flutter.Conversations.EntryIds.RunOf(new IntoChat.OS.Modules.Flutter.Conversations.EntryId(msg2));

        Assert.NotNull(run1);
        Assert.NotNull(run2);
        Assert.NotEqual(run1, run2);
        Assert.NotEqual("call", run1);
        Assert.NotEqual(
            IntoChat.OS.Modules.Flutter.Conversations.EntryIds.Reply(run1!),
            IntoChat.OS.Modules.Flutter.Conversations.EntryIds.Reply(run2!));
    }

    [Fact]
    public async Task LiveKit_IssueJoinTokenAsync_trims_trailing_newlines_and_applies_negative_nbf_clock_skew_leeway()
    {
        var config = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["LiveKit:ServerUrl"] = "wss://intocchat-zdi6rzb9.livekit.cloud\n",
                ["LiveKit:ApiKey"] = "  APIRealCloudKey123\r\n",
                ["LiveKit:ApiSecret"] = "  SuperSecretLiveKitKeyMaterial99999\n",
            })
            .Build();
        var egress = new RecordingEgress();
        var adapter = new LiveKitMediaRoomAdapter(
            config,
            egress,
            TimeProvider.System,
            Microsoft.Extensions.Logging.Abstractions.NullLogger<LiveKitMediaRoomAdapter>.Instance);

        var nowBefore = TimeProvider.System.GetUtcNow().ToUnixTimeSeconds();
        var ticket = await adapter.IssueJoinTokenAsync(
            CallId.From("call-main"),
            new Participant(ParticipantId.From("ext-alice"), "Alice", ParticipantKind.Human),
            Ct);

        Assert.Equal("wss://intocchat-zdi6rzb9.livekit.cloud", ticket.ServerUrl);
        var parts = ticket.Token.Split('.');
        Assert.Equal(3, parts.Length);
        var payloadJson = Encoding.UTF8.GetString(Base64UrlDecode(parts[1]));
        using var doc = JsonDocument.Parse(payloadJson);
        Assert.Equal("APIRealCloudKey123", doc.RootElement.GetProperty("iss").GetString());
        Assert.True(doc.RootElement.GetProperty("nbf").GetInt64() <= nowBefore - 25);
    }

    [Fact]
    public async Task LiveKitHealthCheck_reports_unhealthy_on_401_invalid_token_and_healthy_on_200()
    {
        var config = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["LiveKit:ServerUrl"] = "wss://intocchat-zdi6rzb9.livekit.cloud",
                ["LiveKit:ApiKey"] = "APIWrongProjectKey",
                ["LiveKit:ApiSecret"] = "WrongProjectSecretMaterial123456",
            })
            .Build();

        var unauthorizedCheck = new LiveKitHealthCheck(config, new StatusEgress(HttpStatusCode.Unauthorized), TimeProvider.System);
        var unauthorizedResult = await unauthorizedCheck.CheckHealthAsync(new Microsoft.Extensions.Diagnostics.HealthChecks.HealthCheckContext(), Ct);
        Assert.Equal(Microsoft.Extensions.Diagnostics.HealthChecks.HealthStatus.Unhealthy, unauthorizedResult.Status);
        Assert.Contains("rejected token (401)", unauthorizedResult.Description, StringComparison.Ordinal);

        var healthyCheck = new LiveKitHealthCheck(config, new StatusEgress(HttpStatusCode.OK), TimeProvider.System);
        var healthyResult = await healthyCheck.CheckHealthAsync(new Microsoft.Extensions.Diagnostics.HealthChecks.HealthCheckContext(), Ct);
        Assert.Equal(Microsoft.Extensions.Diagnostics.HealthChecks.HealthStatus.Healthy, healthyResult.Status);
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

        public Task<RoomJoinToken> ConnectAsync(CallRoom room, Participant participant, CancellationToken ct)
            => Task.FromResult(new RoomJoinToken("ws://localhost:7880", "tok.en.sig", room.Id.Value, participant.Id.Value));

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

        public Task<CallRoom> GetOrCreateAsync(CallId callId, string conversationId, CancellationToken ct)
        {
            ObservedCallers.Add(callers.Current);
            return inner.GetOrCreateAsync(callId, conversationId, ct);
        }

        public Task<CallRoom?> FindAsync(CallId callId, CancellationToken ct)
        {
            ObservedCallers.Add(callers.Current);
            return inner.FindAsync(callId, ct);
        }

        public Task<CallRoom?> FindByInviteCodeAsync(string inviteCode, DateTimeOffset nowUtc, CancellationToken ct)
        {
            ObservedCallers.Add(callers.Current);
            return inner.FindByInviteCodeAsync(inviteCode, nowUtc, ct);
        }

        public Task SaveAsync(CallRoom room, CancellationToken ct)
        {
            ObservedCallers.Add(callers.Current);
            return inner.SaveAsync(room, ct);
        }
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
