using System.Text.Json;
using IntoChat.Access;
using IntoChat.Capabilities.Identity;
using IntoChat.Host.Directory;
using IntoChat.Identity.Accounts;
using IntoChat.Identity.Authority;
using IntoChat.Identity.Directory;
using IntoChat.Sdk.Identity;
using IntoChat.Sdk.Identity.Access;
using IntoChat.Sdk.Identity.Friends;
using IntoChat.Testing;
using Microsoft.Extensions.Options;

namespace IntoChat.Authority.Identity;

public sealed class OwnerBootstrapFacts
{
    [Fact]
    public async Task UpgradedOpenBrainRegainsOwnerOnActivation()
    {
        var initial = JsonSerializer.Deserialize<DirectoryState>("""
            {
              "accounts": [{ "accountId": "owner", "ownerPrincipalId": "owner", "name": "owner" }],
              "principals": [],
              "brains": [{ "brainId": "owner", "accountId": "owner", "members": [], "grants": [], "ownerProvisioned": false, "kind": 0 }],
              "operations": []
            }
            """, new JsonSerializerOptions { PropertyNameCaseInsensitive = true })!;

        var store = new InMemoryIdentityDirectoryStore(initial);
        await using var os = RingZeroTestHarness.Create();
        var edge = os.Edge;
        var identity = new OsIdentityDirectory(store, TimeProvider.System, edge: edge, auth: Options.Create(new AuthOptions { Posture = IdentityPosture.Open }), observer: new AuthorityMirror());
        IIdentityClient client = identity;

        Assert.Null(await client.Membership("owner", "owner"));

        var births = new NoOpBrainBirths();
        var bootstrap = new OwnerBootstrap(client, births, Options.Create(new AuthOptions { Posture = IdentityPosture.Open }), TimeProvider.System);

        var ct = TestContext.Current.CancellationToken;
        await bootstrap.Execute(ct);
        var member = await client.Membership("owner", "owner");
        Assert.NotNull(member);
        Assert.Equal(MemberRole.Owner, member!.Role);

        await bootstrap.Execute(ct);
        var state = await store.LoadAsync(ct);
        Assert.Single(state.Brains, b => b.BrainId == "owner");
        Assert.Single(state.Members, m => m.BrainId == "owner");
    }

    [Fact]
    public async Task OpenOwnerManagesGrantsThroughMembershipOnly()
    {
        var store = new InMemoryIdentityDirectoryStore();
        await using var os = RingZeroTestHarness.Create();
        var edge = os.Edge;
        var identity = new OsIdentityDirectory(store, TimeProvider.System, edge: edge, auth: Options.Create(new AuthOptions { Posture = IdentityPosture.Open }), observer: new AuthorityMirror());
        IIdentityClient client = identity;
        var bootstrap = new OwnerBootstrap(client, new NoOpBrainBirths(), Options.Create(new AuthOptions { Posture = IdentityPosture.Open }), TimeProvider.System);

        using (edge.Enter(edge.Person("owner", "owner", new BrainId("owner"))))
        {
            Assert.Null(await identity.GrantAsOwner(Grant.Tuple("brain:owner", "app:owner/apps/demo", "owner/apps/demo", "os.notes"), TestContext.Current.CancellationToken));
        }

        await bootstrap.Execute(TestContext.Current.CancellationToken);
        Grant? grant;
        using (edge.Enter(edge.Person("owner", "owner", new BrainId("owner"))))
        {
            grant = await identity.GrantAsOwner("owner", Grant.Tuple("brain:owner", "app:owner/apps/demo", "owner/apps/demo", "os.notes"));
        }
        Assert.NotNull(grant);
        Assert.Equal("os.notes", grant!.Scope);

        var appAllowed = await client.Authorize(
            edge.App("owner/apps/demo", new Actor.Person("owner", "owner"), new BrainId("owner")),
            new CallRequest { TargetNeuron = "owner/apps/demo", Operation = "read", SemanticTypeIds = ["os.notes"] });
        Assert.NotNull(appAllowed);
        Assert.True(appAllowed!.Allowed);

        var appDenied = await client.Authorize(
            edge.App("owner/apps/stranger", new Actor.Person("owner", "owner"), new BrainId("owner")),
            new CallRequest { TargetNeuron = "owner/apps/demo", Operation = "read", SemanticTypeIds = ["os.notes"] });
        Assert.NotNull(appDenied);
        Assert.False(appDenied!.Allowed);
    }

    internal sealed class NoOpBrainBirths : IBrainBirths
    {
        public Task<Member> Born(BrainProvision provision) => Task.FromResult(provision.Member);
    }
}
