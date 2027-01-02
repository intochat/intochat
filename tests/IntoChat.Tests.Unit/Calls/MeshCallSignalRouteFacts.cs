using System.Buffers.Text;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text.Json;
using IntoChat.Access;
using IntoChat.Kernel;
using IntoChat.Neurons;
using IntoChat.Sdk.AI.Media;
using IntoChat.Sdk.Identity;
using IntoChat.Sdk.Identity.Access;
using IntoChat.Sdk.Identity.Mesh;
using IntoChat.Software.Calls.Contracts;
using IntoChat.Software.Calls.Domain;
using IntoChat.Software.Calls.Infrastructure;
using IntoChat.Software.Calls.Infrastructure.Wire;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;
using Xunit;

namespace IntoChat.Tests.Unit.Calls;

/// <summary>Calls the two mapped signalling routes, with the kernel's own access gate in front of the call room.</summary>
public sealed class MeshCallSignalRouteFacts
{
    private const string PostRoute = "/mesh/v1/calls/{callId}/signal";
    private const string GetRoute = "/mesh/v1/calls/{callId}/signal/{peerId}";
    private static readonly DateTimeOffset Now = new(2026, 12, 30, 12, 0, 0, TimeSpan.Zero);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task AnAnonymousRequest_IsRefused_AndASignedInParticipantIsServed()
    {
        await using var host = new SignalHost(Room("call-1", "alice", "alice", "bob"));

        Assert.Equal(StatusCodes.Status401Unauthorized, (await host.Post("call-1", "bob", "alice", hostBrain: "alice")).Status);
        Assert.Equal(StatusCodes.Status202Accepted, (await host.Post("call-1", "bob", "alice", hostBrain: "alice", signedInAs: "bob")).Status);

        Assert.Equal(StatusCodes.Status401Unauthorized, (await host.Get("call-1", "alice", hostBrain: "alice")).Status);
        var drained = await host.Get("call-1", "alice", signedInAs: "alice");
        Assert.Equal(StatusCodes.Status200OK, drained.Status);
        Assert.Equal("bob", Assert.Single(drained.Signals).FromPeerId);
    }

    [Fact]
    public async Task ACertifiedPeerWithAGrantFromTheHost_PostsAndDrainsItsOwnMailbox()
    {
        using var alice = new MeshPeer("alice");
        using var bob = new MeshPeer("bob");
        using var eve = new MeshPeer("eve");
        await using var host = new SignalHost(
            new AllowListedCapabilityGrantTrustPolicy().AddTrustedIssuer("alice", alice.Spki),
            Room("call-mesh", "alice", "alice", "bob"));
        var bobGrant = alice.Grant("bob", bob.Spki);

        Assert.Equal(StatusCodes.Status202Accepted, (await host.Post("call-mesh", "bob", "alice", peer: bob, grant: bobGrant)).Status);
        Assert.Equal("bob", Assert.Single((await host.Get("call-mesh", "alice", signedInAs: "alice")).Signals).FromPeerId);

        Assert.Equal(StatusCodes.Status202Accepted, (await host.Post("call-mesh", "alice", "bob", signedInAs: "alice")).Status);
        Assert.Single((await host.Get("call-mesh", "bob", peer: bob, grant: bobGrant, urlGrant: true)).Signals);

        Assert.Equal(StatusCodes.Status403Forbidden, (await host.Get("call-mesh", "alice", peer: bob, grant: bobGrant)).Status);
        Assert.Equal(StatusCodes.Status403Forbidden, (await host.Post("call-mesh", "eve", "alice", peer: eve, grant: alice.Grant("eve", eve.Spki))).Status);
        Assert.Equal(StatusCodes.Status401Unauthorized, (await host.Get("call-mesh", "bob", peer: bob)).Status);
    }

    [Fact]
    public async Task ATrustedIssuer_SpeaksForItself_InACallAnotherBrainHosts()
    {
        using var carol = new MeshPeer("carol");
        await using var host = new SignalHost(
            new AllowListedCapabilityGrantTrustPolicy().AddTrustedIssuer("carol", carol.Spki),
            Room("call-1", "alice", "alice", "carol"));

        var posted = await host.Post("call-1", "carol", "alice", hostBrain: "alice", peer: carol, grant: carol.Grant("alice", carol.Spki));

        Assert.Equal(StatusCodes.Status202Accepted, posted.Status);
        Assert.Equal("carol", Assert.Single((await host.Get("call-1", "alice", signedInAs: "alice")).Signals).FromPeerId);
    }

    [Theory]
    [InlineData("alice", true)]
    [InlineData("alice", false)]
    [InlineData("bob", true)]
    [InlineData("bob", false)]
    public async Task ATrustedIssuer_CannotNameItselfSomebodyElse(string victim, bool withOwnKey)
    {
        using var carol = new MeshPeer("carol");
        using var carolSecondKey = new MeshPeer("carol");
        await using var host = new SignalHost(
            new AllowListedCapabilityGrantTrustPolicy().AddTrustedIssuer("carol", carol.Spki),
            Room("call-1", "alice", "alice", "bob", "carol"));
        var peer = withOwnKey ? carol : carolSecondKey;
        var grant = carol.Grant(victim, peer.Spki);
        Assert.Equal(StatusCodes.Status202Accepted, (await host.Post("call-1", "bob", "alice", hostBrain: "alice", signedInAs: "bob")).Status);
        Assert.Equal(StatusCodes.Status202Accepted, (await host.Post("call-1", "alice", "bob", signedInAs: "alice")).Status);

        Assert.Equal(StatusCodes.Status403Forbidden, (await host.Post("call-1", victim, "bob", hostBrain: "alice", peer: peer, grant: grant)).Status);
        Assert.Equal(StatusCodes.Status403Forbidden, (await host.Get("call-1", victim, hostBrain: "alice", peer: peer, grant: grant)).Status);

        Assert.Single((await host.Get("call-1", "alice", signedInAs: "alice")).Signals);
        Assert.Equal("alice", Assert.Single((await host.Get("call-1", "bob", hostBrain: "alice", signedInAs: "bob")).Signals).FromPeerId);
    }

    [Fact]
    public async Task ACallWithTheSameIdOnAnotherHost_DoesNotReachThisCallsMailbox()
    {
        await using var host = new SignalHost(Room("call-main", "alice", "alice", "bob"), Room("call-main", "eve", "eve"));

        Assert.Equal(StatusCodes.Status202Accepted, (await host.Post("call-main", "eve", "alice", signedInAs: "eve")).Status);

        Assert.Empty((await host.Get("call-main", "alice", signedInAs: "alice")).Signals);
    }

    private static CallRoomSnapshot Room(string id, string hostBrain, params string[] participants)
        => new(id, "conv-1", IncludeIno: false, CallMediaKind.Audio, AgentDispatched: false, AgentDispatchError: null,
            [.. participants.Select(static p => new CallRoomParticipant(p, p, IsHuman: true))], Invites: [], HostBrain: hostBrain, Attendees: []);

    private sealed class MeshPeer : IDisposable
    {
        private readonly string _brain;
        private readonly ECDsa _key = ECDsa.Create(ECCurve.NamedCurves.nistP256);

        public MeshPeer(string brain)
        {
            _brain = brain;
            Spki = _key.ExportSubjectPublicKeyInfo();
            Certificate = PinnedPeerCertificateTools.CreateSelfSignedPeerCertificate(_key, brain, Now, TimeSpan.FromHours(1));
        }

        public byte[] Spki { get; }
        public X509Certificate2 Certificate { get; }

        public PeerCapabilityGrant Grant(string subject, byte[] subjectSpki)
            => CapabilityGrantVerifier.MintGrant(
                Guid.NewGuid().ToString("N"), new BrainId(_brain), _key, subject, subjectSpki,
                [MeshScopes.EnvelopeRelay], maxStorageBytes: 0, maxRequestsPerMinute: 60, Now.AddMinutes(-1), Now.AddHours(1));

        public void Dispose()
        {
            Certificate.Dispose();
            _key.Dispose();
        }
    }

    private sealed class SignalHost : IAsyncDisposable
    {
        private readonly WebApplication _app;
        private readonly RouteEndpoint[] _routes;

        public SignalHost(params CallRoomSnapshot[] rooms) : this(new AllowListedCapabilityGrantTrustPolicy(), rooms) { }

        public SignalHost(ICapabilityGrantTrustPolicy trust, params CallRoomSnapshot[] rooms)
        {
            var clock = new FakeTimeProvider(Now);
            var authority = new CallAuthority(clock: clock);
            var builder = WebApplication.CreateEmptyBuilder(new WebApplicationOptions());
            builder.WebHost.UseKestrelCore();
            builder.Services.AddRoutingCore();
            builder.Services.AddSingleton<TimeProvider>(clock);
            builder.Services.AddSingleton(new CapabilityGrantVerifier(trust, clock));
            builder.Services.AddSingleton(TestEdge.Callers);
            builder.Services.AddSingleton(TestEdge.Authority);
            builder.Services.AddSingleton(authority);
            builder.Services.AddSingleton<INeuronProxies>(new GatedCallRooms(rooms, authority));
            builder.Services.AddSingleton(new MeshDirectCallSignalBroker(clock));
            _app = builder.Build();
            MeshDirectCallSignalBroker.MapEndpoints(_app);
            _routes = [.. ((IEndpointRouteBuilder)_app).DataSources.SelectMany(static source => source.Endpoints).OfType<RouteEndpoint>()];
        }

        public async Task<(int Status, MeshWebRtcSignalEnvelope[] Signals)> Post(
            string callId, string from, string to, string? hostBrain = null, string? signedInAs = null, MeshPeer? peer = null, PeerCapabilityGrant? grant = null)
        {
            var http = Context(callId, hostBrain, peer, grant, urlGrant: false);
            http.Request.Method = HttpMethods.Post;
            http.Request.ContentType = "application/json";
            http.Request.Body = new MemoryStream(JsonSerializer.SerializeToUtf8Bytes(
                new MeshWebRtcSignalEnvelope(callId, from, to, "ice", "candidate", 1), PluginsMediaJsonContext.Default.MeshWebRtcSignalEnvelope));
            return await Send(PostRoute, http, signedInAs);
        }

        public async Task<(int Status, MeshWebRtcSignalEnvelope[] Signals)> Get(
            string callId, string mailbox, string? hostBrain = null, string? signedInAs = null, MeshPeer? peer = null, PeerCapabilityGrant? grant = null, bool urlGrant = false)
        {
            var http = Context(callId, hostBrain, peer, grant, urlGrant);
            http.Request.Method = HttpMethods.Get;
            http.Request.RouteValues["peerId"] = mailbox;
            return await Send(GetRoute, http, signedInAs);
        }

        public ValueTask DisposeAsync() => _app.DisposeAsync();

        private DefaultHttpContext Context(string callId, string? hostBrain, MeshPeer? peer, PeerCapabilityGrant? grant, bool urlGrant)
        {
            var http = new DefaultHttpContext { RequestServices = _app.Services };
            http.Request.RouteValues["callId"] = callId;
            if (hostBrain is not null) { http.Request.QueryString = QueryString.Create("hostBrain", hostBrain); }
            http.Connection.ClientCertificate = peer?.Certificate;
            if (grant is not null && urlGrant)
            {
                http.Request.Headers["X-Mesh-Grant"] = Base64Url.EncodeToString(
                    JsonSerializer.SerializeToUtf8Bytes(grant, MeshGrantJsonContext.Default.PeerCapabilityGrant));
            }
            else if (grant is not null)
            {
                http.Request.Headers[MeshGrantHeaders.GrantHeaderName] = MeshGrantHeaders.EncodeGrantHeader(grant);
            }

            return http;
        }

        private async Task<(int Status, MeshWebRtcSignalEnvelope[] Signals)> Send(string route, DefaultHttpContext http, string? signedInAs)
        {
            using var body = new MemoryStream();
            http.Response.Body = body;
            http.RequestAborted = Ct;
            using (signedInAs is null ? null : TestEdge.Authority.Enter(TestEdge.Authority.Person(signedInAs, signedInAs, new BrainId(signedInAs))))
            {
                await _routes.Single(r => r.RoutePattern.RawText == route).RequestDelegate!(http);
            }

            var status = http.Response.StatusCode;
            return (status, route == GetRoute && status == StatusCodes.Status200OK
                ? JsonSerializer.Deserialize(body.ToArray(), PluginsMediaJsonContext.Default.MeshWebRtcSignalEnvelopeArray)!
                : []);
        }
    }

    /// <summary>Call rooms that admit a caller the way the silo does: through the access gate, then by the room's own rule.</summary>
    private sealed class GatedCallRooms(CallRoomSnapshot[] rooms, CallAuthority authority) : INeuronProxies
    {
        private readonly AccessGate _gate = new(TestEdge.Callers);

        public TGrain Get<TGrain>(NeuronId id) where TGrain : class
            => typeof(TGrain) == typeof(ICallRoom)
                ? (TGrain)(object)new GatedCallRoom(id, rooms.SingleOrDefault(r => r.HostBrain == id.Brain.Value && r.RoomId == id.Key), _gate, authority)
                : throw new NotSupportedException(typeof(TGrain).Name);
    }

    private sealed class GatedCallRoom(NeuronId id, CallRoomSnapshot? room, AccessGate gate, CallAuthority authority) : ICallRoom
    {
        public async Task<CallRoomSnapshot?> GetSnapshotAsync(CancellationToken ct = default)
        {
            var method = typeof(ICallRoom).GetMethod(nameof(ICallRoom.GetSnapshotAsync))!;
            var caller = await gate.Admit(id, new CallDescriptor(method.Name, 0, method.ReturnType, static (_, _) => Task.FromResult<object?>(null))
            {
                Contract = typeof(ICallRoom),
                Method = method,
                Access = OperationAccess.Shared,
                ReadOnly = true,
            }, ct);
            if (room is not null) { _ = await authority.RequireAsync(room, id.Brain, caller, CallAct.Read, inviteCode: null, ct); }
            return room;
        }

        public Task<CallRoomSnapshot> ConfigureAsync(string conversationId, bool includeIno, CallMediaKind media = CallMediaKind.Audio, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<CallRoomJoinResult> JoinAsync(string conversationId, string participantId, string displayName, bool isHuman, bool? includeIno = null, string? inviteCode = null, CancellationToken ct = default) => throw new NotSupportedException();
        public Task LeaveAsync(string participantId, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<CallRoomSnapshot> IncludeInoAsync(CancellationToken ct = default) => throw new NotSupportedException();
        public Task MarkAgentDispatchedAsync(bool dispatched, string? error = null, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<CallRoomInvite> IssueInviteAsync(string conversationId, string code, DateTimeOffset expiresAtUtc, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<bool> IsInviteValidAsync(string code, DateTimeOffset nowUtc, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<bool> ShouldInoRespond(string? transcript, bool pushToAsk, int? fallbackHumanCount = null, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<CallTranscriptLine[]> ReadTranscriptAsync(int skip = 0, int take = 500, CancellationToken ct = default) => throw new NotSupportedException();
    }
}
