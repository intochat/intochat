using System.Reflection;
using DigitalBrain;
using DigitalBrain.Access;
using DigitalBrain.Capabilities.Identity;
using DigitalBrain.Testing;
using IntoChat.OS.Modules.AI.Conversations;
using IntoChat.OS.Modules.Devices;
using IntoChat.OS.Modules.Identity.Accounts;
using IntoChat.OS.Modules.Identity.Integrations;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;

namespace IntoChat.OS.Tests.Unit.Authority;

// OS-64: the person-only gates read Caller.IsPersonInPerson(brain). Each fact pins a caller one of them used to admit.
public sealed class PresenceGatesFacts
{
    private static readonly BrainId Brain = new(AccountSession.DefaultLogin);
    private static readonly BrainId Foreign = new("mallory");
    private static EdgeAuthority Edge => TestEdge.Authority;

    [Fact]
    public void TheIntegrationOperatorIsThePersonInPersonOnly()
    {
        var open = new AuthOptions { Posture = IdentityPosture.Open };
        Assert.True(IntegrationOperatorGate.Allows(Edge.Person(AccountSession.DefaultLogin, AccountSession.DefaultLogin, Brain), open));
        // Used to be admitted: the operator's person inside a model conversation, or carrying a delegated stamp.
        Assert.False(IntegrationOperatorGate.Allows(Edge.Person(AccountSession.DefaultLogin, AccountSession.DefaultLogin, Brain, "chat-1"), open));
        Assert.False(IntegrationOperatorGate.Allows(
            TestCallers.With(Edge.Person(AccountSession.DefaultLogin, AccountSession.DefaultLogin, Brain), Standing.Owner, Agency.Delegated.Undeclared("flow")), open));
        // #690 review N1: a foreign brain naming the operator's principal over the cross-cloud relay.
        Assert.False(IntegrationOperatorGate.Allows(Edge.VerifiedRemotePerson(AccountSession.DefaultLogin, AccountSession.DefaultLogin, Foreign), open));
    }

    [Fact]
    public async Task TheDeviceEndpointsRefuseARelayedPerson()
    {
        Assert.Equal(StatusCodes.Status204NoContent, await Devices("GetLinkPendingAsync", Edge.Person("owner", "owner", Brain)));
        // Used to be admitted: a person relayed through a neuron or sent by a cluster grain (the endpoints never checked Direct).
        Assert.Equal(StatusCodes.Status403Forbidden, await Devices("GetLinkPendingAsync", Edge.RelayedPerson("owner", "owner", Brain)));
        Assert.Equal(StatusCodes.Status403Forbidden, await Devices("GetLinkPendingAsync", Edge.RelayedPerson("owner", "owner", Brain, via: new NeuronId(Brain, "relay", "default"), inside: false)));
        // #690 review N1: a person of another brain, and a person in person but acting in a brain other than the route's.
        Assert.Equal(StatusCodes.Status403Forbidden, await Devices("GetLinkPendingAsync", Edge.VerifiedRemotePerson("owner", "owner", Brain)));
        Assert.Equal(StatusCodes.Status403Forbidden, await Devices("GetLinkPendingAsync", Edge.Person("owner", "owner", Foreign)));
    }

    // #690 review N3: enrolling, linking, leaving and installing are the owner's; any member reads.
    [Fact]
    public async Task OnlyTheOwnerInPersonChangesTheDeviceLink()
    {
        var member = TestCallers.Stand(Edge.Person("bob", "bob", Brain), Standing.Member);
        var owner = TestCallers.Stand(Edge.Person("owner", "owner", Brain), Standing.Owner);

        Assert.Equal(StatusCodes.Status204NoContent, await Devices("GetLinkPendingAsync", member));
        Assert.Equal(StatusCodes.Status403Forbidden, await Devices("PostLinkPendingCancelAsync", member));
        Assert.Equal(StatusCodes.Status403Forbidden, await Devices("PostLinkPendingCancelAsync", Edge.Person("owner", "owner", Brain)));
        Assert.Equal(StatusCodes.Status403Forbidden, await Devices("PostLinkEnrollAsync", member));
        Assert.Equal(StatusCodes.Status403Forbidden, await Devices("PostInstallAsync", member, machineId: "pc-1"));
        Assert.Equal(StatusCodes.Status204NoContent, await Devices("PostLinkPendingCancelAsync", owner));
    }

    // #690 review N6: the host brain's owner a thread enters to send its directory notices (a foreign guest's write triggered them)
    // used to be minted as a person in person. The owner did not act: it is relayed through the thread.
    [Fact]
    public void AThreadsHostCallerIsNotInPerson()
    {
        var thread = new NeuronId(Brain, "conversation", "room-1");
        var host = ConversationSupport.HostCaller(Edge, "ext-owner", "owner", thread);
        Assert.Equal(Brain, host.Brain);
        Assert.Equal(thread, host.Via);
        Assert.False(host.IsPersonInPerson(Brain));
        Assert.False(TestCallers.Stand(host, Standing.Owner).IsOwnerPresent);
    }

    private static async Task<int> Devices(string handlerName, Caller caller, string? machineId = null)
    {
        var http = new DefaultHttpContext { RequestServices = new ServiceCollection().AddSingleton<ICallerAmbient>(new Ambient(caller)).BuildServiceProvider() };
        http.Request.RouteValues["brainId"] = Brain.Value;
        if (machineId is not null) { http.Request.RouteValues["machineId"] = machineId; }
        var handler = typeof(DevicesEndpoints).GetMethod(handlerName, BindingFlags.NonPublic | BindingFlags.Static)!;
        await (Task)handler.Invoke(null, [http])!;
        return http.Response.StatusCode;
    }

    private sealed class Ambient(Caller caller) : ICallerAmbient
    {
        public Caller? Current => caller;
    }
}
