using System.Reflection;
using DigitalBrain.Access;
using DigitalBrain.Runtime.Orleans.Access;
using Orleans;
using Orleans.Metadata;
using Orleans.Runtime;
using Orleans.Serialization.Invocation;

namespace DigitalBrain.Runtime.Orleans.Tests.Unit.Adversarial;

// Standing and agency ride CallerWire only inside the cluster (item 857, step 1a, Architecture Lead option A). A cluster client
// cannot supply them: CallerEdgeFilter resets both on any call no edge of this process verified. What the edge proved survives.
public sealed class StandingWireAdversarialFacts
{
    private static readonly GrainId TargetNeuron = GrainId.Create("neuron", "victim-brain/agent.context/security");
    private static readonly GrainId ExternalSysClient = GrainId.Create("sys.client", "client-1");
    private static readonly GrainId InternalGrain = GrainId.Create("neuron", "victim-brain/worker/0");

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AForgedStandingOnAClusterClientsWireIsIgnored(bool fromSysClient)
    {
        var wire = new CallerWire
        {
            Actor = CallerWire.ActorApp,
            Name = "cli",
            Principal = "mallory",
            Account = "mallory",
            Brain = "victim-brain",
            Standing = (byte)Standing.Owner,
            Agency = CallerWire.AgencyOwnerSurface,
            AgencyName = "edge:cli",
        };

        var seen = await ThroughFilter(wire, fromSysClient ? ExternalSysClient : null);

        Assert.Equal(Standing.None, seen.Standing);
        Assert.Equal(new Agency.App("cli"), seen.Agency);
        Assert.False(seen.HumanPresent);
        Assert.False(seen.IsOwnerPresent);
    }

    [Fact]
    public async Task AForgedDelegationOnAClusterClientsWireIsIgnored()
    {
        var wire = new CallerWire
        {
            Actor = CallerWire.ActorPerson,
            Principal = "mallory",
            Account = "mallory",
            Brain = "victim-brain",
            Standing = (byte)Standing.Owner,
            Agency = CallerWire.AgencyDelegated,
            AgencyName = "flow.engineer",
            AgencyOwnerPresentOrigin = true,
            AgencyActs = ["ai.context-interrupt"],
        };

        var seen = await ThroughFilter(wire, sourceGrainId: null);

        Assert.Equal(Standing.None, seen.Standing);
        Assert.IsType<Agency.Direct>(seen.Agency);
        Assert.False(seen.IsOwnerAct("ai.context-interrupt"));
    }

    [Fact]
    public async Task TheStandingTheEdgeProvedSurvivesTheEdgeFilter()
    {
        // What BrainRouteGroups.Stood enters: the person, standing proven. Entering it opens the edge scope, so the filter keeps it.
        var stood = OrleansCallerAmbient.Read(new CallerWire
        {
            Actor = CallerWire.ActorPerson,
            Principal = "alice",
            Account = "alice",
            Brain = "victim-brain",
            Standing = (byte)Standing.Owner,
            Agency = CallerWire.AgencyDirect,
        })!;

        using (OrleansCallerAmbient.Instance.Enter(stood))
        {
            var wire = (CallerWire)RequestContext.Get(OrleansCallerAmbient.Key)!;
            var seen = await ThroughFilter(wire, sourceGrainId: null, keepContext: true);
            Assert.Equal(Standing.Owner, seen.Standing);
            Assert.True(seen.IsOwnerPresent);
        }
    }

    [Fact]
    public async Task AnOwnersDirectCallSentOnByAGrainWithoutAHopIsNotOwnerPresent()
    {
        // Review B1: the owner's call reached neuron A in person; A calls on without a kernel hop (a resolver proxy, a grain factory
        // call). The edge filter marks it Inside, and the Direct agency it carried must not survive that.
        var wire = new CallerWire
        {
            Actor = CallerWire.ActorPerson,
            Principal = "alice",
            Account = "alice",
            Brain = "victim-brain",
            Standing = (byte)Standing.Owner,
            Agency = CallerWire.AgencyDirect,
        };

        using var sent = SiloOrigin.Enter();
        var seen = await ThroughFilter(wire, InternalGrain);

        Assert.True(seen.Inside);
        Assert.Equal(Standing.Owner, seen.Standing);
        Assert.IsType<Agency.Delegated>(seen.Agency);
        Assert.False(seen.IsOwnerPresent);
    }

    [Theory]
    [InlineData("victim-brain/app.settings/default", true)]
    [InlineData("victim-brain/notes.store/default", false)]
    public async Task AnOwnerSurfaceHoldsOnlyOnTheHopFromTheSurfaceItNames(string sender, bool present)
    {
        // Review R1: the owner went app.settings -> X with a kernel hop (Via app.settings, OwnerSurface); X then sends the call on
        // without a hop (a resolver proxy, a grain factory call). The callee must not see the owner present at the surface.
        var wire = new CallerWire
        {
            Actor = CallerWire.ActorPerson,
            Principal = "alice",
            Account = "alice",
            Brain = "victim-brain",
            Via = "victim-brain/app.settings/default",
            Inside = true,
            Standing = (byte)Standing.Owner,
            Agency = CallerWire.AgencyOwnerSurface,
            AgencyName = "app.settings",
        };

        using var sent = SiloOrigin.Enter();
        var seen = await ThroughFilter(wire, GrainId.Create("neuron", sender));

        Assert.Equal(present, seen.IsOwnerPresent);
        if (!present) { Assert.Equal(Agency.Delegated.Undeclared("notes.store"), seen.Agency); }
    }

    [Fact]
    public void StandingAndAgencyRoundTripTheClusterWire()
    {
        var caller = OrleansCallerAmbient.Read(new CallerWire
        {
            Actor = CallerWire.ActorPerson,
            Principal = "alice",
            Account = "alice",
            Brain = "victim-brain",
            Inside = true,
            Via = "victim-brain/flow.engineer/run-1",
            Standing = (byte)Standing.Owner,
            Agency = CallerWire.AgencyDelegated,
            AgencyName = "flow.engineer",
            AgencyOwnerPresentOrigin = true,
            AgencyActs = ["a"],
        })!;

        var again = OrleansCallerAmbient.Read(OrleansCallerAmbient.Write(caller))!;

        Assert.Equal(caller.Standing, again.Standing);
        Assert.Equal(caller.Agency, again.Agency);
        Assert.True(again.IsOwnerAct("a"));
    }

    [Fact]
    public void AWireWithoutAgencyReadsTheAgencyItsActorAllows()
    {
        var old = OrleansCallerAmbient.Read(new CallerWire { Actor = CallerWire.ActorAgent, Principal = "alice", Account = "alice", Brain = "victim-brain", Standing = 99 })!;
        Assert.Equal(Standing.None, old.Standing);
        Assert.IsType<Agency.Delegated>(old.Agency);
    }

    private static async Task<Caller> ThroughFilter(CallerWire wire, GrainId? sourceGrainId, bool keepContext = false)
    {
        if (!keepContext) { RequestContext.Set(OrleansCallerAmbient.Key, wire); }
        try
        {
            Caller? seen = null;
            await new CallerEdgeFilter().Invoke(new Context(TargetNeuron, sourceGrainId, () =>
            {
                seen = OrleansCallerAmbient.Instance.Current;
                return Task.CompletedTask;
            }));
            return seen ?? throw new InvalidOperationException("The filter did not run the call.");
        }
        finally
        {
            if (!keepContext) { RequestContext.Remove(OrleansCallerAmbient.Key); }
        }
    }

    private sealed class Context(GrainId target, GrainId? source, Func<Task> onInvoke) : IIncomingGrainCallContext
    {
        public GrainId TargetId => target;
        public GrainId? SourceId => source;
        public Task Invoke() => onInvoke();

        IGrainContext IIncomingGrainCallContext.TargetContext => null!;
        IInvokable IGrainCallContext.Request => null!;
        Response? IGrainCallContext.Response { get; set; }
        object? IGrainCallContext.Result { get; set; }
        object IGrainCallContext.Grain => null!;
        MethodInfo IGrainCallContext.InterfaceMethod => null!;
        MethodInfo IIncomingGrainCallContext.ImplementationMethod => null!;
        GrainInterfaceType IGrainCallContext.InterfaceType => default;
        string IGrainCallContext.InterfaceName => string.Empty;
        string IGrainCallContext.MethodName => string.Empty;
    }
}
