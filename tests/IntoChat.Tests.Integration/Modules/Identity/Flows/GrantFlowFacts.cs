using DigitalBrain;
using IntoChat.Access;
using IntoChat.Capabilities.Identity;
using IntoChat.Modules.Identity.Directory;

namespace IntoChat.Authority.Tests.Flows;

public sealed class GrantFlowFacts
{
    [Fact]
    public async Task GrantThenRevokeIsVisibleThroughDirectoryList()
    {
        var edge = new CallerAuthority();
        IIdentityClient directory = new OsIdentityDirectory(new InMemoryIdentityDirectoryStore(), TimeProvider.System, edge: edge);
        const string brainId = "facts-grant-flow";

        await directory.ProvisionOwner(new Member
        {
            PrincipalId = "facts",
            AccountId = "facts",
            BrainId = brainId,
            Role = MemberRole.Owner,
            DisplayName = "Facts",
        });

        var grant = Grant.Tuple("brain:" + brainId, "app:" + brainId + "/apps/demo", brainId + "/apps/demo", "os.notes") with
        {
            Id = "grant-flow-1",
        };

        using (edge.Enter(edge.Person("facts", "facts", new BrainId(brainId))))
        {
            await directory.GrantAsOwner(brainId, grant);
        }

        Assert.Single(await directory.ListGrants(brainId), g => g.Id == grant.Id);

        using (edge.Enter(edge.Person("facts", "facts", new BrainId(brainId))))
        {
            await directory.RevokeAsOwner(brainId, grant.Id);
        }

        Assert.DoesNotContain(await directory.ListGrants(brainId), g => g.Id == grant.Id);
    }
}
