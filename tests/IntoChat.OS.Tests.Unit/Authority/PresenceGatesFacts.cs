using System.Reflection;
using DigitalBrain;
using DigitalBrain.Access;
using DigitalBrain.Capabilities.Identity;
using DigitalBrain.Testing;
using IntoChat.OS.Modules.Devices;
using IntoChat.OS.Modules.Identity.Accounts;
using IntoChat.OS.Modules.Identity.Integrations;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;

namespace IntoChat.OS.Tests.Unit.Authority;

// OS-64: the person-only gates read Caller.PersonInPerson. Each fact pins a caller one of them used to admit.
public sealed class PresenceGatesFacts
{
    private static readonly BrainId Brain = new(AccountSession.DefaultLogin);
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
    }

    [Fact]
    public async Task TheDeviceEndpointsRefuseARelayedPerson()
    {
        Assert.Equal(StatusCodes.Status204NoContent, await LinkPending(Edge.Person("owner", "owner", Brain)));
        // Used to be admitted: a person relayed through a neuron or sent by a cluster grain (the endpoints never checked Direct).
        Assert.Equal(StatusCodes.Status403Forbidden, await LinkPending(Edge.RelayedPerson("owner", "owner", Brain)));
        Assert.Equal(StatusCodes.Status403Forbidden, await LinkPending(Edge.RelayedPerson("owner", "owner", Brain, via: new NeuronId(Brain, "relay", "default"), inside: false)));
    }

    private static async Task<int> LinkPending(Caller caller)
    {
        var http = new DefaultHttpContext { RequestServices = new ServiceCollection().AddSingleton<ICallerAmbient>(new Ambient(caller)).BuildServiceProvider() };
        var handler = typeof(DevicesEndpoints).GetMethod("GetLinkPendingAsync", BindingFlags.NonPublic | BindingFlags.Static)!;
        await (Task)handler.Invoke(null, [http])!;
        return http.Response.StatusCode;
    }

    private sealed class Ambient(Caller caller) : ICallerAmbient
    {
        public Caller? Current => caller;
    }
}
