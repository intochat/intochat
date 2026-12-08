using System.Reflection;
using System.Text;
using DigitalBrain;
using DigitalBrain.Access;
using DigitalBrain.Runtime.Http.Storage;
using DigitalBrain.Runtime.Http.Surface;
using DigitalBrain.Testing;
using IntoChat.OS.Modules.Apps;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;

namespace IntoChat.OS.Tests.Unit.Authority;

// #698 review: moving a caller into a route's or a message's brain (StorageContentHosting's route filter, the gRPC channel) used to
// re-mint every person as a fresh person in person there. The move now keeps what the caller was, so the storage overwrite answer
// (and every gate behind the filter) still refuses a relayed, delegated or remote person.
public sealed class RouteRemintFacts
{
    private static readonly BrainId Brain = new("ada");
    private static readonly BrainId Elsewhere = new("ada-elsewhere");
    private static EdgeAuthority Edge => TestEdge.Authority;
    private static readonly string Storage = Convert.ToBase64String(Encoding.UTF8.GetBytes("local-disk/main")).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    public static TheoryData<string> NotInPerson => ["remote", "relayed", "delegated", "remote-moved", "relayed-moved", "delegated-moved"];

    private static Caller Of(string kind) => kind switch
    {
        "remote" => Edge.VerifiedRemotePerson("ada", "ada", Brain),
        "relayed" => Edge.RelayedPerson("ada", "ada", Brain),
        "delegated" => TestCallers.With(Edge.Person("ada", "ada", Brain), Standing.Owner, Agency.Delegated.Undeclared("flow")),
        "remote-moved" => Edge.ActingIn(Edge.VerifiedRemotePerson("ada", "ada", Elsewhere), Brain),
        "relayed-moved" => Edge.ActingIn(Edge.RelayedPerson("ada", "ada", Elsewhere), Brain),
        _ => Edge.ActingIn(TestCallers.With(Edge.Person("ada", "ada", Elsewhere), Standing.Owner, Agency.Delegated.Undeclared("flow")), Brain),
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

    [Theory]
    [MemberData(nameof(NotInPerson))]
    public async Task TheRouteFilterAndTheOverwriteAnswerRefuseThem(string kind)
    {
        var (seen, answer) = await ThroughTheRoute(Of(kind));
        Assert.NotNull(seen);
        Assert.False(seen.IsPersonInPerson(Brain));
        Assert.Equal(StatusCodes.Status403Forbidden, answer);
    }

    [Fact]
    public async Task ThePersonInPersonPassesTheRouteAndReachesTheBook()
    {
        var (seen, answer) = await ThroughTheRoute(Edge.Person("ada", "ada", Brain));
        Assert.True(seen!.IsPersonInPerson(Brain));
        // Past the gate: no overwrite of that file is waiting.
        Assert.Equal(StatusCodes.Status404NotFound, answer);
    }

    // The caller the edge entered goes through StorageContentHosting's route filter; the overwrite answer runs behind it.
    private static async Task<(Caller? Seen, int Answer)> ThroughTheRoute(Caller caller)
    {
        var services = new ServiceCollection()
            .AddSingleton(TestEdge.Callers)
            .AddSingleton(Edge)
            .AddSingleton(new UploadPlanBook())
            .BuildServiceProvider();
        var http = new DefaultHttpContext { RequestServices = services };
        http.Request.RouteValues["brainId"] = Brain.Value;

        var filter = typeof(StorageContentHosting).GetMethod("ActInTheRoutesBrain", BindingFlags.NonPublic | BindingFlags.Static)!;
        var answerMethod = typeof(StorageContentHosting).GetMethod("Answer", BindingFlags.NonPublic | BindingFlags.Static)!;
        Caller? seen = null;
        var status = 0;
        using (Edge.Enter(caller))
        {
            EndpointFilterDelegate next = _ =>
            {
                seen = HttpCaller.Current(http);
                var result = (IResult)answerMethod.Invoke(null, [http, Brain.Value, Storage, "plan-1", new OverwriteAnswer(Approve: false)])!;
                status = result is IStatusCodeHttpResult { StatusCode: { } code } ? code : 0;
                return ValueTask.FromResult<object?>(null);
            };
            await ((ValueTask<object?>)filter.Invoke(null, [new DefaultEndpointFilterInvocationContext(http), next])!).ConfigureAwait(true);
        }
        return (seen, status);
    }
}
