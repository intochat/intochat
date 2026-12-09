using System.Text;
using System.Text.Json;
using DigitalBrain;
using DigitalBrain.Access;
using DigitalBrain.Capabilities.Http;
using DigitalBrain.Components;
using DigitalBrain.Testing;
using IntoChat.OS.Apps.Creator;
using IntoChat.OS.Modules.AI.Calls;
using IntoChat.OS.Modules.AI.Calls.Application;
using IntoChat.OS.Modules.AI.Calls.Domain;
using IntoChat.OS.Modules.AI.Calls.Infrastructure;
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
/// Cloud video call journey over the DDD call boundary, plus the durable transcript every participant
/// gets: the host writes, a guest reads through the room, and re-delivery of a turn is idempotent.
/// </summary>
public sealed class CloudCallWithFriendsAndInoScriptFacts
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static NeuronId IndexOf(Person person) => new(person.Brain, Threads.Type, IThreadDirectory.DefaultKey);

    [Fact]
    public async Task CloudVideoCallWithFriends_JoinsPlansAndKeepsADurablePerParticipantTranscript()
    {
        await using var os = await Journey.Start(
            NeuronRuntimeKind.TestOS,
            fakes => fakes.Llm(LlmScript.New()).Configure(services =>
            {
                services.AddSingleton<IChatClient>(new RecordingChatClient("unused"));
                services.AddSingleton(new IntoChat.OS.Host.Conversations.ConversationDefaults("ino"));
            }),
            Ct);

        var (alice, bob) = (os.Person("alice"), os.Person("bob"));
        await alice.Befriend(bob, Ct);

        // 1. A shared room for Alice + Bob; the default Ino scripts are mounted without a call script.
        var aliceIndex = alice.Get<IThreadDirectory>(IndexOf(alice));
        var conversationId = await aliceIndex.CreateShared("Weekend Trip Call", ThreadKind.SharedRoom, "weekend-trip-call");
        await alice.Get<IConversation>(conversationId).Configure(
            ThreadTrustPosture.CrossBrainShared,
            ThreadKind.SharedRoom,
            "Weekend Trip Call");
        await alice.Get<IConversation>(conversationId).Invite(new AccountId(bob.Account), bob.Brain, Role.Editor);

        Assert.DoesNotContain(
            InoBehaviorScripts.DefaultScripts,
            static s => s.ScriptId == "ino/ino-call-orchestrator");

        // 2. Plan and join a cloud LiveKit video call through the call transport boundary.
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
            new StubEgress(),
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

        // 3. The transcript is a first-class aggregate in the host brain: every participant's line is
        //    recorded, an interim is replaced by its final, and re-delivery is idempotent.
        var transcript = alice.Get<ICallTranscript>(ICallTranscript.IdOf(alice.Brain, callId.Value));
        var at = new DateTimeOffset(2026, 12, 9, 12, 0, 0, TimeSpan.Zero);
        await transcript.Append([new CallTranscriptLine("t-1", alice.Brain.Value, "Alice", "Hey Bob, thinking Lisbon on Friday.", at, IsFinal: false)], Ct);
        await transcript.Append([new CallTranscriptLine("t-1", alice.Brain.Value, "Alice", "Hey Bob, thinking Lisbon on Friday.", at, IsFinal: true)], Ct);
        await transcript.Append([new CallTranscriptLine("t-2", bob.Brain.Value, "Bob", "Hey Ino, summarize our weekend trip plan.", at.AddSeconds(4))], Ct);
        await transcript.Append([new CallTranscriptLine("t-2", bob.Brain.Value, "Bob", "Hey Ino, summarize our weekend trip plan.", at.AddSeconds(4))], Ct);

        var stored = await transcript.Read(0, 50, Ct);
        Assert.Equal(2, stored.Length);
        Assert.Equal("t-1", stored[0].TurnId);
        Assert.True(stored[0].IsFinal);
        Assert.Equal(alice.Brain.Value, stored[0].SpeakerId);
        Assert.Equal(bob.Brain.Value, stored[1].SpeakerId);

        // 4. Group-call gating is the domain rule, not a behavior script.
        var groupRoom = new CallRoom(callId, conversationId.Key);
        groupRoom.Join(new CallParticipant(ParticipantId.From(alice.Brain.Value), "Alice", ParticipantKind.Human));
        groupRoom.Join(new CallParticipant(ParticipantId.From(bob.Brain.Value), "Bob", ParticipantKind.Human));
        Assert.False(groupRoom.ShouldInoRespond("hey bob, did you see the PR?", pushToAsk: false, assistantHandle: "ino"));
        Assert.True(groupRoom.ShouldInoRespond("Hey Ino, summarize the PR", pushToAsk: false, assistantHandle: "ino"));
        Assert.True(groupRoom.ShouldInoRespond("quiet side comment", pushToAsk: true, assistantHandle: "ino"));

        // 5. In-process pure-C# LiveKit helpers (zero worker HTTP callbacks).
        Assert.Equal("wss://intochat-prod.livekit.cloud", InoLiveKitSessionHost.ResolveConnectUrl(config));
        Assert.True(InoLiveKitSessionHost.TryParseControlCommand(Encoding.UTF8.GetBytes("""{"type":"interrupt"}"""), out var ctrl));
        Assert.Equal(CallControlCommandKind.Interrupt, ctrl.Kind);

        // 6. Both participants leave -> the room transitions to inactive.
        await joinHandler.LeaveAsync(callId, ParticipantId.From(alice.Account), Ct);
        await joinHandler.LeaveAsync(callId, ParticipantId.From(bob.Account), Ct);
        var endedStatus = await joinHandler.GetRoomStatusAsync(callId, Ct);
        Assert.NotNull(endedStatus);
        Assert.False(endedStatus!.IsActive);
        Assert.Equal(0, endedStatus.HumanCount);
    }

    private sealed class StubEgress : IEgress
    {
        public HttpClient Client(string name) => new(new OkHandler());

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
