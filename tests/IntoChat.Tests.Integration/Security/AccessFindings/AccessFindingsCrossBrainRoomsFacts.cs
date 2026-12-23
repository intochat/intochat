using System.Text.Json;
using IntoChat.Access;
using IntoChat.Components;
using IntoChat.Capabilities.Identity;
using IntoChat.Chat;
using IntoChat.Modules.Identity.Accounts;
using IntoChat.Testing;
using IntoChat.Tests.Integration.Journeys;
using IntoChat.Tests.Support.Chat;
using IntoChat.Tests.Support.Fakes;
using Microsoft.Extensions.DependencyInjection;

namespace IntoChat.Tests.Integration.Security.AccessFindings;

[Trait("Category", "AccessFindings")]
public sealed class AccessFindingsCrossBrainRoomsFacts(Gate20EdgeApprovalWallFacts.EdgeKernelFixture fixture)
    : IClassFixture<Gate20EdgeApprovalWallFacts.EdgeKernelFixture>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task AForeignBrain_CannotWriteIntoAnotherBrainsRoomIndex_ViaInvited()
    {
        var host = fixture.Host;
        var edge = host.Services.GetRequiredService<CallerAuthority>();

        var victim = new BrainId(host.Scope);
        var attacker = new BrainId("mallory" + Guid.NewGuid().ToString("N")[..8]);

        var victimRooms = new TestChatShelf(host.Services, victim);
        var attackerRoom = ChatDefaults.ThreadId(attacker, "conversations/r1");

        using (edge.Enter(edge.Person(attacker.Value, attacker.Value, attacker)))
        {
            await Assert.ThrowsAsync<UnauthorizedAccessException>(() => victimRooms.Invited(attackerRoom));
        }
    }

    [Fact]
    public async Task ARegisteredStranger_CannotWriteIntoAnotherBrainsRoomIndex()
    {
        var host = fixture.Host;
        var edge = host.Services.GetRequiredService<CallerAuthority>();
        var victim = new BrainId(host.Scope);
        var name = "mallory-" + Guid.NewGuid().ToString("N")[..8];
        using var registered = await host.Client.PostAsync(
            "/identity/register", JsonContent.Create(new { principalId = name, password = "correct-horse-battery-staple", displayName = name }), Ct);
        registered.EnsureSuccessStatusCode();
        var member = await registered.Content.ReadFromJsonAsync<JsonElement>(Ct);
        var strangerBrain = new BrainId(member.GetProperty("brainId").GetString()!);
        var stranger = edge.Person(member.GetProperty("principalId").GetString()!, member.GetProperty("accountId").GetString()!, strangerBrain);
        var trap = ChatDefaults.ThreadId(strangerBrain, "conversations/trap");
        var theirs = new TestChatShelf(host.Services, victim);

        using (edge.Enter(stranger))
        {
            var trapConv = new TestChatThread(host.Services, trap);
            await trapConv.Configure(ThreadTrustPosture.CrossBrainShared, ThreadKind.SharedRoom, "Trap");
            _ = await trapConv.Say("mine");

            await Assert.ThrowsAsync<UnauthorizedAccessException>(() => theirs.Invited(trap));
            await Assert.ThrowsAsync<UnauthorizedAccessException>(() => theirs.Changed(trap, 7));
        }

        using (edge.Enter(edge.Person(AccountSession.DefaultLogin, AccountSession.DefaultLogin, victim)))
        {
            Assert.Equal(0, await theirs.LastRevision(trap));
        }
    }

    [Theory, MemberData(nameof(NeuronRuntimeKinds.Both), MemberType = typeof(NeuronRuntimeKinds))]
    public async Task OnlyAFriendsRoomWritesIntoARoomIndex(NeuronRuntimeKind kind)
    {
        await using var os = await Journey.Start(kind, _ => { }, Ct);
        var (alice, bob, mallory) = (os.Person("alice"), os.Person("bob"), os.Person("mallory"));
        await alice.Befriend(bob, Ct);
        var room = ChatDefaults.ThreadId(alice.Brain, "conversations/hangout");
        var aliceRoom = TestChatThread.For(alice, room);
        await aliceRoom.Configure(ThreadTrustPosture.CrossBrainShared, ThreadKind.SharedRoom, "Hangout");
        await aliceRoom.Invite(new AccountId(bob.Account), bob.Brain, Role.Editor);
        _ = await aliceRoom.Say("one");
        _ = await TestChatThread.For(bob, room).Say("two");

        var expectedRev = (await aliceRoom.Read()).Revision;
        var bobsShelf = TestChatShelf.For(bob);
        Assert.Equal(expectedRev, await bobsShelf.LastRevision(room));

        var trap = ChatDefaults.ThreadId(mallory.Brain, "conversations/trap");
        var strangers = new TestChatShelf(mallory.Services, bob.Brain, mallory.Caller);
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => strangers.Invited(trap));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => strangers.Changed(trap, 7));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => strangers.Changed(room, 99));

        var friends = new TestChatShelf(alice.Services, bob.Brain, alice.Caller);
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => friends.Changed(room, 99));

        Assert.Equal(0, await bobsShelf.LastRevision(trap));
        Assert.Equal(expectedRev, await bobsShelf.LastRevision(room));
    }

    [Fact]
    public async Task AForeignBrain_CannotWriteIntoAnotherBrainsRoomIndex_ViaChanged()
    {
        var host = fixture.Host;
        var edge = host.Services.GetRequiredService<CallerAuthority>();

        var victim = new BrainId(host.Scope);
        var attacker = new BrainId("mallory" + Guid.NewGuid().ToString("N")[..8]);

        var victimRooms = new TestChatShelf(host.Services, victim);
        var attackerRoom = ChatDefaults.ThreadId(attacker, "conversations/r1");

        using (edge.Enter(edge.Person(attacker.Value, attacker.Value, attacker)))
        {
            await Assert.ThrowsAsync<UnauthorizedAccessException>(() => victimRooms.Changed(attackerRoom, 7));
        }
    }
}
