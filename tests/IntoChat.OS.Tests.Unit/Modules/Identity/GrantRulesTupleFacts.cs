using DigitalBrain;
using DigitalBrain.Access;
using DigitalBrain.Capabilities;
using DigitalBrain.Capabilities.Identity;
using IntoChat.OS.Modules.Identity.Grants;

namespace IntoChat.OS.Authority;

public sealed class GrantRulesTupleFacts
{
    private static Caller App(string key) => IntoChat.OS.Tests.TestEdge.Authority.App(key, new Actor.Person("test-user", "test-user"), new BrainId("test-brain"));
    private static CallRequest Req(string target, params string[] types) => new() { TargetNeuron = target, Operation = "read", SemanticTypeIds = types };

    [Fact]
    public void OwnNamespaceIsAllowedWithoutGrant()
        => Assert.True(CapabilityGrantPolicy.Evaluate(App("photocraft"), Req("test-brain/apps/photocraft/data"), null, [])!.Allowed);

    [Fact]
    public void TargetContainingAppNameAsInnerSegmentIsDenied()
    {
        var d = CapabilityGrantPolicy.Evaluate(App("photocraft"), Req("test-brain/apps/x/shared/photocraft/data"), null, []);
        Assert.False(d!.Allowed); Assert.Equal(CallDenial.MissingGrant, d.Denial);
    }

    [Fact]
    public void WildcardTargetMatchesChildren()
    {
        var grant = Grant.Tuple("brain:test-brain", "app:photocraft", "test-brain/posts/*", "view");
        Assert.True(CapabilityGrantPolicy.IsGranted("view", "test-brain/posts/42", AppPrincipal.Id("photocraft"), "test-brain", [grant]));
        Assert.False(CapabilityGrantPolicy.IsGranted("view", "test-brain/rooms/42", AppPrincipal.Id("photocraft"), "test-brain", [grant]));
    }

    // A plain neuron's target is {type}/{brain}/{key}; the call filter names its brain, which owns the grant.
    [Fact]
    public void GrantOnAPlainNeuronMatchesThroughTheTargetBrain()
    {
        var grant = Grant.Tuple("brain:test-brain", "app:photocraft", "ui.workspace/test-brain/main", GrantRelations.Run);
        var request = Req("ui.workspace/test-brain/main") with { TargetScope = "test-brain" };
        Assert.True(CapabilityGrantPolicy.Evaluate(App("photocraft"), request, null, [grant])!.Allowed);
        Assert.False(CapabilityGrantPolicy.Evaluate(App("photocraft"), request with { TargetScope = "other-brain" }, null, [grant])!.Allowed);
    }

    [Fact]
    public void APlainNeuronTargetBelongsToTheBrainAfterItsType()
    {
        Assert.True(IntoChat.OS.Modules.Identity.Authority.BrainAuthorityDecisions.InBrain("ui.workspace/test-brain/main", "test-brain"));
        Assert.True(IntoChat.OS.Modules.Identity.Authority.BrainAuthorityDecisions.InBrain("test-brain/apps/gallery", "test-brain"));
        Assert.False(IntoChat.OS.Modules.Identity.Authority.BrainAuthorityDecisions.InBrain("ui.workspace/other-brain/main", "test-brain"));
    }

    [Fact]
    public void GrantToOtherAppDoesNotLeakThroughFriendship()
    {
        var grant = Grant.Tuple("brain:test-brain", "app:ino", "test-brain/apps/files", GrantRelations.Run);
        Assert.False(CapabilityGrantPolicy.Evaluate(App("photocraft"), Req("test-brain/apps/files"), null, [grant])!.Allowed);
    }
}
