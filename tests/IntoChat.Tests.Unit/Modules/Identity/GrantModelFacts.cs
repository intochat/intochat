using IntoChat.Access;
using IntoChat.Sdk.Identity;
using IntoChat.Sdk.Identity.Access;
using IntoChat.Sdk.Identity.Friends;
using IntoChat.Capabilities.Identity;
using IntoChat.Identity.Authority;

namespace IntoChat.Authority;

public sealed class GrantModelFacts
{
    private static Caller App(string key, string brain = "test-brain")
        => IntoChat.Tests.TestEdge.Authority.App(key, new Actor.Person("test-user", "test-user"), new BrainId(brain));

    private static CallRequest Req(string target)
        => new() { TargetNeuron = target, Operation = "read" };

    [Fact]
    public void RunGrantAllowsInvocation()
    {
        var grant = Grant.Tuple("brain:test-brain", "app:photocraft", "test-brain/apps/gallery", GrantRelations.Run);
        var decision = BrainAuthorityDecisions.EvaluateGrants(App("photocraft"), Req("test-brain/apps/gallery"), null, [grant]);
        Assert.True(decision.Allowed);
    }

    [Fact]
    public void GrantOwnedByAnotherBrainDoesNotReachTheTargetBrain()
    {
        var req = Req("x/apps/secret") with { TargetScope = "x" };
        var caller = App("y/apps/foo", "y");

        var foreign = Grant.Tuple("brain:y", "app:y/apps/foo", "x/apps/secret", GrantRelations.Run);
        Assert.False(BrainAuthorityDecisions.EvaluateGrants(caller, req, null, [foreign]).Allowed);

        var owned = Grant.Tuple("brain:x", "app:y/apps/foo", "x/apps/secret", GrantRelations.Run);
        Assert.True(BrainAuthorityDecisions.EvaluateGrants(caller, req, null, [owned]).Allowed);
    }

    [Fact]
    public void AuthorityEvaluatesTheTargetBrainNotTheCallerBrain()
    {
        var caller = App("y/apps/foo", "y");
        Assert.Equal("x", BrainAuthorityDecisions.GrantsBrainOf(caller, Req("x/apps/secret")));
        Assert.Equal("y", BrainAuthorityDecisions.GrantsBrainOf(caller, Req("")));
        Assert.Equal("y", BrainAuthorityDecisions.GrantsBrainOf(caller, Req("neuron://y/person/me")));
    }
}
