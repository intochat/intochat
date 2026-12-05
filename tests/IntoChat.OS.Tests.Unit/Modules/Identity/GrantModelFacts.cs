using DigitalBrain;
using DigitalBrain.Access;
using DigitalBrain.Capabilities;
using DigitalBrain.Capabilities.Identity;
using IntoChat.OS.Modules.Identity.Authority;
using IntoChat.OS.Modules.Identity.Grants;

namespace IntoChat.OS.Authority;

// The grant tuple model as the kernel must evaluate it: one relation for invocation, grants owned by the target
// brain, legacy rows confined to their workspace, and connection use only through a use-via grant.
public sealed class GrantModelFacts
{
    private static Caller App(string key, string brain = "test-brain")
        => IntoChat.OS.Tests.TestEdge.Authority.App(key, new Actor.Person("test-user", "test-user"), new BrainId(brain));

    private static CallRequest Req(string target, params string[] types)
        => new() { TargetNeuron = target, Operation = "read", SemanticTypeIds = types };

    [Fact]
    public void RunGrantAllowsInvocationWithoutSemanticTypes()
    {
        var grant = Grant.Tuple("brain:test-brain", "app:photocraft", "test-brain/apps/gallery", GrantRelations.Run);
        var decision = CapabilityGrantPolicy.Evaluate(App("photocraft"), Req("test-brain/apps/gallery"), null, [grant]);
        Assert.True(decision!.Allowed);
    }

    [Fact]
    public void LegacyRowWithoutTargetIsConfinedToItsWorkspace()
    {
        var legacy = new Grant { AppId = "calc", SemanticTypeId = "person.birthDate", WorkspaceId = "x" };

        Assert.Equal("x/*", Grant.Normalize(legacy).Target);
        Assert.True(CapabilityGrantPolicy.IsGranted("person.birthDate", "x/person/me", AppPrincipal.Id("calc"), "x", [legacy]));
        Assert.False(CapabilityGrantPolicy.IsGranted("person.birthDate", "y/person/me", AppPrincipal.Id("calc"), "y", [legacy]));
    }

    [Fact]
    public void GrantOwnedByAnotherBrainDoesNotReachTheTargetBrain()
    {
        var foreign = Grant.Tuple("brain:y", "app:y/apps/foo", "x/apps/secret", GrantRelations.Run);
        Assert.False(CapabilityGrantPolicy.IsGranted(GrantRelations.Run, "x/apps/secret", AppPrincipal.Id("y/apps/foo"), "x", [foreign]));

        var owned = Grant.Tuple("brain:x", "app:y/apps/foo", "x/apps/secret", GrantRelations.Run);
        Assert.True(CapabilityGrantPolicy.IsGranted(GrantRelations.Run, "x/apps/secret", AppPrincipal.Id("y/apps/foo"), "x", [owned]));
    }

    [Fact]
    public void AuthorityEvaluatesTheTargetBrainNotTheCallerBrain()
    {
        var caller = App("y/apps/foo", "y");
        Assert.Equal("x", BrainAuthorityDecisions.GrantsBrainOf(caller, Req("x/apps/secret")));
        Assert.Equal("y", BrainAuthorityDecisions.GrantsBrainOf(caller, Req("")));
        Assert.Equal("y", BrainAuthorityDecisions.GrantsBrainOf(caller, Req("neuron://y/person/me")));
    }

    [Fact]
    public void StarScopeDoesNotStandInForUseVia()
    {
        var connection = "x/connection/github/main";
        var grantee = AppPrincipal.Id("x/apps/foo");
        var star = Grant.Tuple("brain:x", grantee, connection, "*");
        Assert.False(CapabilityGrantPolicy.IsGranted("use-via:x/apps/foo", connection, grantee, "x", [star]));

        var useVia = Grant.Tuple("brain:x", grantee, connection, "use-via:x/apps/foo");
        Assert.True(CapabilityGrantPolicy.IsGranted("use-via:x/apps/foo", connection, grantee, "x", [useVia]));
    }
}
