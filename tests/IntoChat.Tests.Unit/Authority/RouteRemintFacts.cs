using IntoChat.Access;
using IntoChat.Sdk.Identity;
using IntoChat.Sdk.Identity.Access;
using IntoChat.Sdk.Identity.Friends;
using IntoChat.Testing;

namespace IntoChat.Tests.Unit.Authority;

// #698 review: moving a caller into a route's or a message's brain (StorageContentHosting's route filter, the gRPC channel) used to
// re-mint every person as a fresh person in person there. The move now keeps what the caller was, so the storage overwrite answer
// (and every gate behind the filter) still refuses a relayed, delegated or remote person.
public sealed class RouteRemintFacts
{
    private static readonly BrainId Brain = new("ada");
    private static readonly BrainId Elsewhere = new("ada-elsewhere");
    private static CallerAuthority Edge => TestEdge.Authority;

    public static TheoryData<string> NotInPerson => ["remote", "relayed", "delegated", "remote-moved", "relayed-moved", "delegated-moved"];

    private static Caller Of(string kind) => kind switch
    {
        "remote" => Edge.VerifiedRemotePerson("ada", "ada", Brain),
        "relayed" => Edge.RelayedPerson("ada", "ada", Brain),
        "delegated" => TestCallers.With(Edge.Person("ada", "ada", Brain), Standing.Owner, new Agency.Delegated("flow")),
        "remote-moved" => Edge.ActingIn(Edge.VerifiedRemotePerson("ada", "ada", Elsewhere), Brain),
        "relayed-moved" => Edge.ActingIn(Edge.RelayedPerson("ada", "ada", Elsewhere), Brain),
        _ => Edge.ActingIn(TestCallers.With(Edge.Person("ada", "ada", Elsewhere), Standing.Owner, new Agency.Delegated("flow")), Brain),
    };

    [Theory]
    [MemberData(nameof(NotInPerson))]
    public void MovingACallerIntoABrainNeverMakesThemInPerson(string kind)
    {
        var moved = Edge.ActingIn(Of(kind), Brain);
        Assert.Equal(Brain, moved.Brain);
        Assert.False(moved.IsPersonInPerson(Brain));
        Assert.False(moved.IsOwnerPresent);
    }

    [Fact]
    public void MovingKeepsAPersonInPersonInPersonAndResetsStandingInAnotherBrain()
    {
        var owner = TestCallers.Stand(Edge.Person("ada", "ada", Brain), Standing.Owner);
        Assert.True(Edge.ActingIn(owner, Brain).IsOwnerPresent);
        var moved = Edge.ActingIn(owner, Elsewhere);
        Assert.True(moved.IsPersonInPerson(Elsewhere));
        Assert.Equal(Standing.None, moved.Standing);
        Assert.True(Edge.ActingIn(Edge.VerifiedRemotePerson("ada", "ada", Elsewhere), Brain).RemoteVerified);
    }
}
