using System.Text.Json;
using IntoChat.Access;
using IntoChat.Capabilities.Identity;
using IntoChat.Chat;
using IntoChat.Modules.Identity.Accounts;
using IntoChat.Testing;
using IntoChat.Tests.Integration.Journeys;
using Microsoft.Extensions.DependencyInjection;

namespace IntoChat.Tests.Integration.Security.AccessFindings;

[Trait("Category", "AccessFindings")]
public sealed class AccessFindingsCrossBrainRoomsFacts(EdgeKernelFixture fixture)
    : IClassFixture<EdgeKernelFixture>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task AForeignBrain_CannotWriteIntoAnotherBrainsRoomIndex_ViaInvited()
    {
        var host = fixture.Host;
        var edge = host.Services.GetRequiredService<CallerAuthority>();

        var victim = new BrainId(host.Scope);
        var attacker = new BrainId("mallory" + Guid.NewGuid().ToString("N")[..8]);

        var attackerRoom = ChatDefaults.ThreadId(attacker, "conversations/r1");

        using (edge.Enter(edge.Person(attacker.Value, attacker.Value, attacker)))
        {
            await Assert.ThrowsAsync<UnauthorizedAccessException>(() => IntegrationTestHelpers.InvitedShelfAsync(host.Services, victim, attackerRoom, ct: Ct));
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

        using (edge.Enter(stranger))
        {
            await IntegrationTestHelpers.ConfigureThreadAsync(host.Services, trap, ThreadTrustPosture.CrossBrainShared, ThreadKind.SharedRoom, "Trap", ct: Ct);
            _ = await IntegrationTestHelpers.SayThreadAsync(host.Services, trap, "mine", ct: Ct);

            await Assert.ThrowsAsync<UnauthorizedAccessException>(() => IntegrationTestHelpers.InvitedShelfAsync(host.Services, victim, trap, ct: Ct));
            await Assert.ThrowsAsync<UnauthorizedAccessException>(() => IntegrationTestHelpers.ChangedShelfAsync(host.Services, victim, trap, 7, ct: Ct));
        }

        using (edge.Enter(edge.Person(AccountSession.DefaultLogin, AccountSession.DefaultLogin, victim)))
        {
            Assert.Equal(0, await IntegrationTestHelpers.LastRevisionAsync(host.Services, victim, trap, ct: Ct));
        }
    }

    [Theory, MemberData(nameof(NeuronRuntimeKinds.Both), MemberType = typeof(NeuronRuntimeKinds))]
    public async Task OnlyAFriendsRoomWritesIntoARoomIndex(NeuronRuntimeKind kind)
    {
        await using var os = await Journey.Start(kind, _ => { }, Ct);
        var (alice, bob, mallory) = (os.Person("alice"), os.Person("bob"), os.Person("mallory"));
        await alice.BefriendAsync(bob, Ct);
        var room = ChatDefaults.ThreadId(alice.Brain, "conversations/hangout");
        await IntegrationTestHelpers.ConfigureThreadAsync(alice.Services, room, ThreadTrustPosture.CrossBrainShared, ThreadKind.SharedRoom, "Hangout", alice.Caller, Ct);
        await IntegrationTestHelpers.InviteMembersAsync(alice.Services, room, new AccountId(bob.Account), bob.Brain, Role.Editor, alice.Caller, Ct);
        _ = await IntegrationTestHelpers.SayThreadAsync(alice.Services, room, "one", alice.Caller, Ct);
        _ = await IntegrationTestHelpers.SayThreadAsync(bob.Services, room, "two", bob.Caller, Ct);

        var expectedRev = (await IntegrationTestHelpers.ReadThreadAsync(alice.Services, room, caller: alice.Caller, ct: Ct)).Revision;
        Assert.Equal(expectedRev, await IntegrationTestHelpers.LastRevisionAsync(bob.Services, bob.Brain, room, bob.Caller, Ct));

        var trap = ChatDefaults.ThreadId(mallory.Brain, "conversations/trap");
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => IntegrationTestHelpers.InvitedShelfAsync(mallory.Services, bob.Brain, trap, caller: mallory.Caller, ct: Ct));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => IntegrationTestHelpers.ChangedShelfAsync(mallory.Services, bob.Brain, trap, 7, caller: mallory.Caller, ct: Ct));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => IntegrationTestHelpers.ChangedShelfAsync(mallory.Services, bob.Brain, room, 99, caller: mallory.Caller, ct: Ct));

        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => IntegrationTestHelpers.ChangedShelfAsync(alice.Services, bob.Brain, room, 99, caller: alice.Caller, ct: Ct));

        Assert.Equal(0, await IntegrationTestHelpers.LastRevisionAsync(bob.Services, bob.Brain, trap, bob.Caller, Ct));
        Assert.Equal(expectedRev, await IntegrationTestHelpers.LastRevisionAsync(bob.Services, bob.Brain, room, bob.Caller, Ct));
    }

    [Fact]
    public async Task AForeignBrain_CannotWriteIntoAnotherBrainsRoomIndex_ViaChanged()
    {
        var host = fixture.Host;
        var edge = host.Services.GetRequiredService<CallerAuthority>();

        var victim = new BrainId(host.Scope);
        var attacker = new BrainId("mallory" + Guid.NewGuid().ToString("N")[..8]);

        var attackerRoom = ChatDefaults.ThreadId(attacker, "conversations/r1");

        using (edge.Enter(edge.Person(attacker.Value, attacker.Value, attacker)))
        {
            await Assert.ThrowsAsync<UnauthorizedAccessException>(() => IntegrationTestHelpers.ChangedShelfAsync(host.Services, victim, attackerRoom, 7, ct: Ct));
        }
    }
}
