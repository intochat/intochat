using DigitalBrain;
using DigitalBrain.Access;
using DigitalBrain.Components;
using DigitalBrain.Neurons;
using DigitalBrain.Testing;
using IntoChat.OS.Modules.AI.Calls;
using IntoChat.OS.Modules.AI.Calls.Application;
using IntoChat.OS.Modules.AI.Calls.Domain;
using IntoChat.OS.Modules.AI.Calls.Infrastructure;
using IntoChat.OS.Modules.AI.Voice;
using IntoChat.OS.Tests.Integration.Journeys;
using IntoChat.OS.Tests.Support.Fakes;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Xunit;
using CallParticipant = IntoChat.OS.Modules.AI.Calls.Domain.Participant;

namespace IntoChat.OS.Tests.Integration.Modules.AI.Calls;

/// <summary>
/// Real Orleans Silo integration tests verifying host-brain <see cref="ICallRoom"/> / <see cref="NeuronCallRoomRepository"/>
/// ownership, video call start/join/leave/invite without cross-brain 500s, cross-brain friend access,
/// unauthorized brain rejection, and invite-code joining.
/// </summary>
public sealed class HostBrainCallRoomSiloFacts
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task RealSilo_OwnerVideoCall_AndCrossBrainFriendJoin_AndUnauthorizedRejection()
    {
        await using var os = await Journey.Start(NeuronRuntimeKind.Silo, static _ => { }, Ct);

        var owner = os.Person("owner");
        var friend = os.Person("bob");
        var stranger = os.Person("eve");
        await owner.Befriend(friend, Ct);

        var proxies = new RuntimeNeuronProxies(os.Runtime);
        var callers = os.Runtime.Services.GetRequiredService<ICallerAmbient>();
        var edge = os.Runtime.Services.GetRequiredService<EdgeAuthority>();
        var friendCheck = os.Runtime.Services.GetRequiredService<IFriendCheck>();
        var rooms = new NeuronCallRoomRepository(proxies, new CallAuthority(friendCheck, TimeProvider.System), callers, edge);
        var transport = new RecordingCallTransport();
        // The peer-room path is only offered when a media server is configured; the room itself is a neuron,
        // so no live LiveKit server is needed for this silo test.
        var config = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["LiveKit:ServerUrl"] = "wss://intochat-test.livekit.cloud",
            })
            .Build();

        var startHandler = new StartCallHandler(
            new StubVoiceClients(),
            new TalkTicketStore(TimeProvider.System),
            config,
            rooms);
        var joinHandler = new JoinCallHandler(rooms, transport);

        var callId = CallId.From("call-video-silo-1");

        // 1. Authenticated 'owner' starts a video call (videoEnabled: true) — no Cross-brain security violation!
        using (edge.Enter(edge.Person("owner", "owner", owner.Brain)))
        {
            var plan = await startHandler.HandleAsync(
                callers.Current!,
                conversationId: "main",
                VoiceModePreference.Auto,
                includeIno: true,
                roomId: callId.Value,
                ct: Ct,
                videoEnabled: true);

            Assert.Equal("peer_room", plan.Kind);
            Assert.True(plan.VideoEnabled);
            Assert.Equal(callId.Value, plan.RoomId);

            var ownerTicket = await joinHandler.HandleAsync(
                callId,
                "main",
                new CallParticipant(ParticipantId.From("owner"), "Owner", ParticipantKind.Human),
                Ct,
                includeIno: true,
                brainId: "owner",
                hostBrain: owner.Brain,
                modelId: "claude-sonnet-5",
                voice: "nova");

            Assert.True(ownerTicket.AgentDispatched);
            Assert.Equal(1, transport.DispatchCount);
            Assert.Equal("owner", transport.LastDispatchBrainId);
            Assert.True(transport.LastDispatchOptions?.VideoEnabled);
            Assert.Equal("claude-sonnet-5", transport.LastDispatchOptions?.ModelId);
            Assert.Equal("nova", transport.LastDispatchOptions?.Voice);
        }

        // 2. Owner issues a host-brain-addressed invite code.
        CallInviteTicket invite;
        using (edge.Enter(edge.Person("owner", "owner", owner.Brain)))
        {
            invite = await joinHandler.CreateInviteAsync(callId, "main", TimeSpan.FromMinutes(30), Ct, hostBrain: owner.Brain);
            Assert.StartsWith("owner~call-video-silo-1.", invite.InviteCode, StringComparison.Ordinal);
        }

        // 3. Cross-brain friend 'bob' joins owner's room via [Shared] JoinAsync, reads status (invites stripped), and leaves cleanly.
        using (edge.Enter(edge.Person("bob", "bob", friend.Brain)))
        {
            var bobTicket = await joinHandler.HandleAsync(
                callId,
                "main",
                new CallParticipant(ParticipantId.From("bob"), "Bob", ParticipantKind.Human),
                Ct,
                brainId: "bob",
                hostBrain: owner.Brain);

            Assert.Equal(callId.Value, bobTicket.RoomName);
            Assert.Equal("bob", bobTicket.ParticipantIdentity);
            // Any participant can ask for the assistant, not only the call host.
            Assert.True(bobTicket.CanSummonIno);

            var bobStatus = await joinHandler.GetRoomStatusAsync(callId, Ct, hostBrain: owner.Brain);
            Assert.NotNull(bobStatus);
            Assert.Equal(2, bobStatus!.HumanCount);

            // Invites MUST be stripped for non-host callers.
            var bobSnapshot = await proxies.Get<ICallRoom>(ICallRoom.IdOf(owner.Brain, callId.Value)).GetSnapshotAsync(Ct);
            Assert.NotNull(bobSnapshot);
            Assert.Empty(bobSnapshot!.Invites);

            // A participant joining with their own default may not mute the room's assistant.
            await joinHandler.HandleAsync(
                callId,
                "main",
                new CallParticipant(ParticipantId.From("bob"), "Bob", ParticipantKind.Human),
                Ct,
                includeIno: false,
                brainId: "bob",
                hostBrain: owner.Brain);
            var stillIncluded = await joinHandler.GetRoomStatusAsync(callId, Ct, hostBrain: owner.Brain);
            Assert.True(stillIncluded!.IncludeIno);

            // The participant may ask the host's assistant to join; the host brain still runs it.
            var summoned = await joinHandler.SummonInoAsync(owner.Brain, callId, Ct);
            Assert.False(summoned.Dispatched);
            Assert.Contains("assistant host is not available", summoned.Error, StringComparison.Ordinal);

            await joinHandler.LeaveAsync(callId, ParticipantId.From("bob"), Ct, hostBrain: owner.Brain);
        }

        // 4. Unauthorized stranger 'eve' (not a friend, no invite) is rejected on read, join, configure, and invite.
        using (edge.Enter(edge.Person("eve", "eve", stranger.Brain)))
        {
            await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
                joinHandler.GetRoomStatusAsync(callId, Ct, hostBrain: owner.Brain));

            await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
                joinHandler.HandleAsync(
                    callId,
                    "main",
                    new CallParticipant(ParticipantId.From("eve"), "Eve", ParticipantKind.Human),
                    Ct,
                    brainId: "eve",
                    hostBrain: owner.Brain));

            await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
                proxies.Get<ICallRoom>(ICallRoom.IdOf(owner.Brain, callId.Value))
                    .ConfigureAsync("main", includeIno: false, CallMediaKind.Audio, Ct));

            await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
                proxies.Get<ICallRoom>(ICallRoom.IdOf(owner.Brain, callId.Value))
                    .IssueInviteAsync("main", "forged.code", DateTimeOffset.UtcNow.AddHours(1), Ct));
        }

        // 5. Authenticated stranger 'eve' holding a valid invite code CAN join via JoinByInviteAsync without cross-brain 500.
        using (edge.Enter(edge.Person("eve", "eve", stranger.Brain)))
        {
            var eveTicket = await joinHandler.JoinByInviteAsync(
                invite.InviteCode,
                "Eve Guest",
                Ct,
                authenticatedParticipantId: ParticipantId.From("eve"));
            Assert.NotNull(eveTicket);
            Assert.Equal("eve", eveTicket!.ParticipantIdentity);
        }

        // 6. Owner leaves -> room reflects remaining participants cleanly.
        using (edge.Enter(edge.Person("owner", "owner", owner.Brain)))
        {
            await joinHandler.LeaveAsync(callId, ParticipantId.From("owner"), Ct, hostBrain: owner.Brain);
            var status = await joinHandler.GetRoomStatusAsync(callId, Ct, hostBrain: owner.Brain);
            Assert.NotNull(status);
            Assert.Equal(1, status!.HumanCount);
        }
    }

    private sealed class RuntimeNeuronProxies(INeuronRuntime runtime) : INeuronProxies
    {
        public T Get<T>(NeuronId id) where T : class => runtime.Get<T>(id);
        public object Get(Type contract, NeuronId id) => throw new NotSupportedException();
    }

    private sealed class RecordingCallTransport : ICallTransport
    {
        public int DispatchCount { get; private set; }
        public string? LastDispatchBrainId { get; private set; }
        public CallAgentDispatchOptions? LastDispatchOptions { get; private set; }

        public Task<RoomJoinToken> ConnectAsync(CallId roomId, CallParticipant participant, CancellationToken ct)
            => Task.FromResult(new RoomJoinToken("ws://localhost:7880", "tok.en.sig", roomId.Value, participant.Id.Value));

        public Task<AgentDispatchResult> DispatchAgentAsync(CallId roomId, string brainId, string conversationId, CancellationToken ct)
            => DispatchAgentAsync(roomId, brainId, conversationId, options: null, ct);

        public Task<AgentDispatchResult> DispatchAgentAsync(
            CallId roomId,
            string brainId,
            string conversationId,
            CallAgentDispatchOptions? options,
            CancellationToken ct)
        {
            DispatchCount++;
            LastDispatchBrainId = brainId;
            LastDispatchOptions = options;
            return Task.FromResult(new AgentDispatchResult(Dispatched: true));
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
}
