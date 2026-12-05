using System.Text;
using System.Text.Json;
using DigitalBrain;
using DigitalBrain.Access;
using DigitalBrain.Components;
using DigitalBrain.Testing;
using IntoChat.OS.Apps.Creator;
using IntoChat.OS.Modules.AI.Calls;
using IntoChat.OS.Modules.AI.Calls.Application;
using IntoChat.OS.Modules.AI.Calls.Domain;
using IntoChat.OS.Modules.AI.Calls.Infrastructure;
using IntoChat.OS.Modules.AI.Calls.Presentation;
using IntoChat.OS.Modules.Apps.Scripts;
using IntoChat.OS.Modules.Flutter.Conversations;
using IntoChat.OS.Modules.Identity.Contracts;
using IntoChat.OS.Tests.Integration.Journeys;
using IntoChat.OS.Tests.Support.Fakes;
using IntoChat.OS.Tests.Support.Fakes.AI;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using CallParticipant = IntoChat.OS.Modules.AI.Calls.Domain.Participant;

namespace IntoChat.OS.Tests.Integration.Modules.AI.Calls;

/// <summary>
/// End-to-end journey proving cloud video calls with Friends + Ino orchestrated by
/// the <c>ino-call-orchestrator.cs</c> behavior script on top of neurons.
/// </summary>
public sealed class CloudCallWithFriendsAndInoScriptFacts
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static NeuronId IndexOf(Person person) => new(person.Brain, Threads.Type, IThreadDirectory.DefaultKey);

    [Fact]
    public async Task CloudVideoCallWithFriendsAndIno_ScriptStaysSilentOnBanterAndRespondsOnWakeWord()
    {
        var recording = new RecordingChatClient("Got it! Weekend trip to Lisbon, departing Friday.");
        await using var os = await Journey.Start(
            NeuronRuntimeKind.TestOS,
            fakes => fakes.Llm(LlmScript.New()).Configure(services => services.AddSingleton<IChatClient>(recording)),
            Ct);

        var (alice, bob) = (os.Person("alice"), os.Person("bob"));
        await alice.Befriend(bob, Ct);

        // 1. Create a shared room for Alice + Bob and mount default Ino behavior scripts (including ino-call-orchestrator.cs).
        var aliceIndex = alice.Get<IThreadDirectory>(IndexOf(alice));
        var conversationId = await aliceIndex.CreateShared("Weekend Trip Call", ThreadKind.SharedRoom, "weekend-trip-call");
        await alice.Get<IConversation>(conversationId).Configure(
            ThreadTrustPosture.CrossBrainShared,
            ThreadKind.SharedRoom,
            "Weekend Trip Call");
        await alice.Get<IConversation>(conversationId).Invite(new AccountId(bob.Account), bob.Brain, Role.Editor);

        var callScriptSource = InoBehaviorScripts.ReadSource(InoBehaviorScripts.CallOrchestratorScript);
        Assert.Contains("CallTranscriptSpoken", callScriptSource, StringComparison.Ordinal);

        var behaviorHost = alice.Get<IBehaviorHost>(new NeuronId(alice.Brain, "behavior.host", IBehaviorHost.DefaultKey));
        await InoBehaviorScripts.EnsureDefaultBehaviorsMountedAsync(behaviorHost, Ct);

        // 2. Plan & join a cloud LiveKit video call via the DDD ICallTransport boundary.
        var config = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["LiveKit:ServerUrl"] = "wss://intochat-prod.livekit.cloud",
                ["LiveKit:ApiKey"] = "API_CLOUD_KEY",
                ["LiveKit:ApiSecret"] = "SUPER_SECRET_CLOUD_KEY_1234567890",
            })
            .Build();

        var rooms = new InMemoryCallRoomRepository();
        var livekit = new LiveKitMediaRoomAdapter(
            config,
            new StubHttpClientFactory(),
            TimeProvider.System,
            NullLogger<LiveKitMediaRoomAdapter>.Instance);
        var joinHandler = new JoinCallHandler(rooms, livekit);

        var callId = CallId.From($"call-{conversationId.Key}");
        var aliceTicket = await joinHandler.HandleAsync(
            callId,
            conversationId.Key,
            new CallParticipant(ParticipantId.From(alice.Account), "Alice", ParticipantKind.Human),
            Ct);
        var bobTicket = await joinHandler.HandleAsync(
            callId,
            conversationId.Key,
            new CallParticipant(ParticipantId.From(bob.Account), "Bob", ParticipantKind.Human),
            Ct);

        Assert.Equal("wss://intochat-prod.livekit.cloud", aliceTicket.ServerUrl);
        Assert.Equal(callId.Value, aliceTicket.RoomName);
        Assert.Equal(callId.Value, bobTicket.RoomName);
        Assert.True(aliceTicket.AgentDispatched);
        Assert.Equal(3, aliceTicket.Token.Split('.').Length);
        Assert.Equal(3, bobTicket.Token.Split('.').Length);

        var activeStatus = await joinHandler.GetRoomStatusAsync(callId, Ct);
        Assert.NotNull(activeStatus);
        Assert.True(activeStatus!.IsActive);
        Assert.Equal(2, activeStatus.HumanCount);

        // 3. Publish real CallTranscriptSpoken signals via ICallRoom on Alice's brain:
        //    - 2-human banter = 0 turns
        //    - wake-word / PushToAsk = 1 turn
        //    - 1:1 = 1 turn
        var signalEmitter = alice.Get<ICallRoom>(new NeuronId(alice.Brain, ICallRoom.Type, callId.Value));
        await signalEmitter.PublishTranscriptAsync(
            new CallTranscriptSpoken(callId.Value, conversationId.Key, "Alice", "Hey Bob, can you see my camera? Thinking Lisbon on Friday.", HumanCount: 2, PushToAsk: false, TurnId: "t-banter"),
            Ct);
        await os.Idle();
        Assert.Equal(0, recording.CallCount);

        await signalEmitter.PublishTranscriptAsync(
            new CallTranscriptSpoken(callId.Value, conversationId.Key, "Bob", "Hey Ino, summarize our weekend trip plan.", HumanCount: 2, PushToAsk: false, TurnId: "t-wake"),
            Ct);

        await WaitUntilAsync(
            async () => recording.CallCount >= 1
                && (await alice.Get<IConversation>(conversationId).Read()).Entries.OfType<Said>()
                    .Any(m => m.Text.Contains("Lisbon", StringComparison.OrdinalIgnoreCase)),
            os.Idle,
            Ct);

        Assert.Equal(1, recording.CallCount);

        await signalEmitter.PublishTranscriptAsync(
            new CallTranscriptSpoken("room-1on1", conversationId.Key, "Alice", "What time is our flight?", HumanCount: 1, PushToAsk: false, TurnId: "t-1on1"),
            Ct);

        await WaitUntilAsync(
            () => Task.FromResult(recording.CallCount >= 2),
            os.Idle,
            Ct);

        Assert.Equal(2, recording.CallCount);

        // 4. Verify /ai/calls/worker/* X-Call-Worker-Key constant-time auth (401 on missing/wrong, 200 on valid).
        var workerAuthConfig = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { ["LiveKit:WorkerKey"] = "integration-worker-key" })
            .Build();
        Assert.False(CallsEndpoints.IsValidWorkerKey(new DefaultHttpContext(), workerAuthConfig));
        var wrongKeyCtx = new DefaultHttpContext();
        wrongKeyCtx.Request.Headers["X-Call-Worker-Key"] = "wrong-key";
        Assert.False(CallsEndpoints.IsValidWorkerKey(wrongKeyCtx, workerAuthConfig));
        var validKeyCtx = new DefaultHttpContext();
        validKeyCtx.Request.Headers["X-Call-Worker-Key"] = "integration-worker-key";
        Assert.True(CallsEndpoints.IsValidWorkerKey(validKeyCtx, workerAuthConfig));

        // 6. Both participants leave -> room transitions to inactive.
        await joinHandler.LeaveAsync(callId, ParticipantId.From(alice.Account), Ct);
        await joinHandler.LeaveAsync(callId, ParticipantId.From(bob.Account), Ct);
        var endedStatus = await joinHandler.GetRoomStatusAsync(callId, Ct);
        Assert.NotNull(endedStatus);
        Assert.False(endedStatus!.IsActive);
        Assert.Equal(0, endedStatus.HumanCount);
    }

    private static async Task WaitUntilAsync(Func<Task<bool>> predicate, Func<Task> idle, CancellationToken ct)
    {
        var deadline = DateTimeOffset.UtcNow.AddSeconds(10);
        while (DateTimeOffset.UtcNow < deadline)
        {
            await idle();
            if (await predicate()) { return; }
            await Task.Delay(25, ct);
        }

        Assert.True(await predicate(), "Condition was not satisfied before timeout.");
    }

    private sealed class StubHttpClientFactory : IHttpClientFactory
    {
        public HttpClient CreateClient(string name) => new(new OkHandler());

        private sealed class OkHandler : HttpMessageHandler
        {
            protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
                => Task.FromResult(new HttpResponseMessage(System.Net.HttpStatusCode.OK)
                {
                    Content = new StringContent(JsonSerializer.Serialize(new { ok = true }), Encoding.UTF8, "application/json"),
                });
        }
    }
}
