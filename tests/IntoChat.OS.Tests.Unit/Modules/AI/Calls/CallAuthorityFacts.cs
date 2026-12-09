using DigitalBrain;
using DigitalBrain.Access;
using DigitalBrain.Components;
using DigitalBrain.Testing;
using IntoChat.OS.Modules.AI.Calls;
using IntoChat.OS.Modules.AI.Calls.Domain;

namespace IntoChat.OS.Tests.Unit.Modules.AI.Calls;

public sealed class CallAuthorityFacts
{
    private static readonly BrainId Host = new("owner");
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static CallRoomSnapshot Room() => new(
        RoomId: "call-main",
        ConversationId: "main",
        IncludeIno: true,
        Media: CallMediaKind.Audio,
        AgentDispatched: false,
        AgentDispatchError: null,
        Participants:
        [
            new CallRoomParticipant("alice", "Alice", IsHuman: true),
            new CallRoomParticipant("bob", "Bob", IsHuman: true),
        ],
        Invites: [new CallRoomInvite("owner~call-main.secret", DateTimeOffset.UtcNow.AddHours(1))],
        HostBrain: Host.Value);

    [Theory]
    [InlineData("owner", "owner", "Configure", true)]
    [InlineData("owner", "owner", "MarkAgentDispatched", true)]
    [InlineData("owner", "owner", "Summon", true)]
    [InlineData("alice", "alice", "Join", true)]
    [InlineData("alice", "alice", "Read", true)]
    [InlineData("alice", "alice", "Invite", true)]
    [InlineData("alice", "alice", "Leave", true)]
    [InlineData("bob", "bob", "Join", true)]
    [InlineData("eve", "eve", "Read", false)]
    [InlineData("eve", "eve", "Join", false)]
    [InlineData("eve", "eve", "Configure", false)]
    [InlineData("eve", "eve", "Invite", false)]
    [InlineData("eve", "eve", "Leave", false)]
    [InlineData("eve", "eve", "MarkAgentDispatched", false)]
    [InlineData("alice", "alice", "Summon", false)]
    [InlineData("eve", "eve", "Summon", false)]
    public async Task TheTruthTableAdmitsExactlyOneSetOfActs(string account, string brain, string actName, bool allowed)
    {
        await using var os = TestOS.Local();
        var caller = os.Edge.Person(account, account, new BrainId(brain));
        var act = Enum.Parse<CallAct>(actName);
        var authority = new CallAuthority(new NobodyIsAFriend(), TimeProvider.System);

        if (allowed)
        {
            await authority.RequireAsync(Room(), Host, caller, act, inviteCode: null, Ct);
            return;
        }

        await Assert.ThrowsAsync<UnauthorizedAccessException>(
            () => authority.RequireAsync(Room(), Host, caller, act, inviteCode: null, Ct));
    }

    [Fact]
    public async Task AFriendIsAdmittedAndAnInviteIsAdmittedExactlyOnce()
    {
        await using var os = TestOS.Local();
        var authority = new CallAuthority(new Friends("bob"), TimeProvider.System);
        var bob = os.Edge.Person("bob", "bob", new BrainId("bob"));
        var eve = os.Edge.Person("eve", "eve", new BrainId("eve"));

        await authority.RequireAsync(Room(), Host, bob, CallAct.Read, inviteCode: null, Ct);
        await authority.RequireAsync(Room(), Host, eve, CallAct.Join, "owner~call-main.secret", Ct);
        await Assert.ThrowsAsync<UnauthorizedAccessException>(
            () => authority.RequireAsync(Room(), Host, eve, CallAct.Join, "owner~call-main.expired", Ct));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(
            () => authority.RequireAsync(Room(), Host, eve, CallAct.Read, "owner~call-main.secret", Ct));
    }

    [Fact]
    public async Task AnExpiredInviteAndANonHostDispatchAreDenied()
    {
        await using var os = TestOS.Local();
        var authority = new CallAuthority(new NobodyIsAFriend(), TimeProvider.System);
        var eve = os.Edge.Person("eve", "eve", new BrainId("eve"));
        var alice = os.Edge.Person("alice", "alice", new BrainId("alice"));
        var expired = Room() with { Invites = [new CallRoomInvite("owner~call-main.secret", DateTimeOffset.UtcNow.AddMinutes(-1))] };

        await Assert.ThrowsAsync<UnauthorizedAccessException>(
            () => authority.RequireAsync(expired, Host, eve, CallAct.Join, "owner~call-main.secret", Ct));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(
            () => authority.RequireAsync(Room(), Host, alice, CallAct.MarkAgentDispatched, null, Ct));
    }

    [Fact]
    public async Task ACallerlessInProcessCallIsTheHost()
    {
        var authority = new CallAuthority(new NobodyIsAFriend(), TimeProvider.System);
        await authority.RequireAsync(Room(), Host, caller: null, CallAct.MarkAgentDispatched, inviteCode: null, Ct);
    }

    private sealed class NobodyIsAFriend : IFriendCheck
    {
        public Task<bool> IsFriend(BrainId owner, string account, CancellationToken ct = default) => Task.FromResult(false);
    }

    private sealed class Friends(params string[] accounts) : IFriendCheck
    {
        public Task<bool> IsFriend(BrainId owner, string account, CancellationToken ct = default)
            => Task.FromResult(accounts.Contains(account, StringComparer.Ordinal));
    }
}
