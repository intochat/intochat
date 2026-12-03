using DigitalBrain;
using DigitalBrain.Capabilities.Identity;
using DigitalBrain.Identity.Local.Directory;
using DigitalBrain.Testing;

namespace IntoChat.OS.Authority.Tests.Flows;

public sealed class GrantFlowFacts(IdentityFixture fixture) : IClassFixture<IdentityFixture>
{
    public static TheoryData<NeuronRuntimeKind> Kinds => IdentityFixture.Kinds;

    [Theory, MemberData(nameof(Kinds))]
    public async Task GrantThenRevokeIsVisibleThroughDirectoryList(NeuronRuntimeKind kind)
    {
        var runtime = await fixture.Runtime(kind);
        var brainId = "facts-grant-flow-" + kind;
        using (runtime.Edge.EnterKernel(new BrainId("system")))
        {
            var directory = runtime.Get<IDirectory>(new NeuronId(new BrainId("system"), IDirectory.Type, "main"));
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
                Id = "grant-flow-" + kind,
            };

            await directory.GrantAsOwner(brainId, grant);
            Assert.Single(await directory.ListGrants(brainId), g => g.Id == grant.Id);

            Assert.True(await directory.RevokeGrantAsOwner(brainId, grant.Id));
            Assert.DoesNotContain(await directory.ListGrants(brainId), g => g.Id == grant.Id);
        }
    }
}
