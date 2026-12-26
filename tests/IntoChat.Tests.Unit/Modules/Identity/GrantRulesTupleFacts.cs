using IntoChat.Access;
using IntoChat.Sdk.Identity;
using IntoChat.Sdk.Identity.Access;
using IntoChat.Sdk.Identity.Friends;
using IntoChat.Capabilities.Identity;
using IntoChat.Identity.Authority;

namespace IntoChat.Authority;

public sealed class GrantRulesTupleFacts
{
    private static Caller App(string key) => IntoChat.Tests.TestEdge.Authority.App(key, new Actor.Person("test-user", "test-user"), new BrainId("test-brain"));
    private static CallRequest Req(string target) => new() { TargetNeuron = target, Operation = "read" };

    [Fact]
    public void OwnNamespaceIsAllowedWithoutGrant()
        => Assert.True(BrainAuthorityDecisions.EvaluateGrants(App("photocraft"), Req("test-brain/apps/photocraft/data"), null, []).Allowed);

    [Fact]
    public void TargetContainingAppNameAsInnerSegmentIsDenied()
    {
        var d = BrainAuthorityDecisions.EvaluateGrants(App("photocraft"), Req("test-brain/apps/x/shared/photocraft/data"), null, []);
        Assert.False(d.Allowed);
        Assert.Equal(CallDenial.MissingGrant, d.Denial);
    }

    [Fact]
    public void WildcardTargetMatchesChildren()
    {
        var grant = Grant.Tuple("brain:test-brain", "app:photocraft", "test-brain/posts/*", GrantRelations.Run);
        Assert.True(BrainAuthorityDecisions.EvaluateGrants(App("photocraft"), Req("test-brain/posts/42"), null, [grant]).Allowed);
        Assert.False(BrainAuthorityDecisions.EvaluateGrants(App("photocraft"), Req("test-brain/rooms/42"), null, [grant]).Allowed);
    }

    [Fact]
    public void GrantOnAPlainNeuronMatchesThroughTheTargetBrain()
    {
        var grant = Grant.Tuple("brain:test-brain", "app:photocraft", "ui.workspace/test-brain/main", GrantRelations.Run);
        var request = Req("ui.workspace/test-brain/main") with { TargetScope = "test-brain" };
        Assert.True(BrainAuthorityDecisions.EvaluateGrants(App("photocraft"), request, null, [grant]).Allowed);
        Assert.False(BrainAuthorityDecisions.EvaluateGrants(App("photocraft"), request with { TargetScope = "other-brain" }, null, [grant]).Allowed);
    }

    [Fact]
    public void APlainNeuronTargetBelongsToTheBrainAfterItsType()
    {
        Assert.True(BrainAuthorityDecisions.InBrain("ui.workspace/test-brain/main", "test-brain"));
        Assert.True(BrainAuthorityDecisions.InBrain("test-brain/apps/gallery", "test-brain"));
        Assert.False(BrainAuthorityDecisions.InBrain("ui.workspace/other-brain/main", "test-brain"));
    }

    [Fact]
    public void GrantToOtherAppDoesNotLeakThroughFriendship()
    {
        var grant = Grant.Tuple("brain:test-brain", "app:ino", "test-brain/apps/files", GrantRelations.Run);
        Assert.False(BrainAuthorityDecisions.EvaluateGrants(App("photocraft"), Req("test-brain/apps/files"), null, [grant]).Allowed);
    }
}
