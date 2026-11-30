using System.Diagnostics.Metrics;
using DigitalBrain.Access;
using DigitalBrain.Capabilities.Identity;
using DigitalBrain.Runtime.Http;
using DigitalBrain.Testing;

namespace DigitalBrain.Tests.Unit.Access;

// Standing and agency on the stamped caller (item 857, step 1a, shadow mode): what the edge mints, what Stand proves, how a hop
// downgrades, and the owner predicates read from them.
public sealed class AuthorityFacts
{
    private static readonly BrainId Brain = new("alice-brain");
    private static readonly BrainId Other = new("bob-brain");
    private static readonly EdgeAuthority Edge = EdgeAuthority.CreateInternal();

    [OwnerSurface] private sealed class SurfaceScreen;
    private sealed class PlainNeuron;
    [OwnerSurface] private interface ISurfaceContract;
    private sealed class ContractSurface : ISurfaceContract;
    [OwnerDelegate("test.flow", Acts = ["act.a"])] private sealed class DeclaredFlow;
    private sealed class UndeclaredFlow;

    private static Member Membership(string principal, MemberRole role) => new()
    {
        PrincipalId = principal,
        AccountId = principal,
        BrainId = Brain.Value,
        Role = role,
        DisplayName = principal,
    };

    // What the edge does after its membership decision (BrainRouteGroups.Stood).
    private static Caller Stood(Caller caller, Member? member, bool presentEdgeApp = false)
        => Edge.Stand(caller, BrainRouteGroups.StandingOf(caller, member), presentEdgeApp);

    private static NeuronId Neuron(string type, BrainId? brain = null) => new(brain ?? Brain, type, "default");

    [Fact]
    public void EveryMintStartsAtNoStandingWithTheAgencyItsActorAllows()
    {
        var person = Edge.Person("alice", "alice", Brain);
        Assert.Equal(Standing.None, person.Standing);
        Assert.IsType<Agency.Direct>(person.Agency);
        Assert.IsType<Agency.Delegated>(Edge.Agent(new Actor.Person("alice", "alice"), Brain).Agency);
        Assert.Equal(new Agency.App("cli"), Edge.App("cli", new Actor.Person("alice", "alice"), Brain).Agency);
        Assert.Equal(new Agency.App("guest"), Edge.Guest("try-1", "try-1", Brain).Agency);
        Assert.IsType<Agency.Delegated>(Edge.RelayedPerson("alice", "alice", Brain, Neuron("relay")).Agency);
        Assert.IsType<Agency.Delegated>(Edge.OnBehalfOf(new Actor.Person("alice", "alice"), Brain, typeof(DeclaredFlow), via: Neuron("flow")).Agency);
        foreach (var platform in new[] { Edge.Module("m", Brain), Edge.Scheduler(Brain), Edge.Kernel(Brain) })
        {
            Assert.Equal(Standing.None, platform.Standing);
            Assert.IsType<Agency.Platform>(platform.Agency);
            Assert.False(platform.IsOwnerPresent);
        }
    }

    [Fact]
    public void StandProvesStandingFromTheMembershipOfTheCallersOwnPerson()
    {
        var person = Edge.Person("alice", "alice", Brain);
        Assert.Equal(Standing.Owner, Stood(person, Membership("alice", MemberRole.Owner)).Standing);
        Assert.Equal(Standing.Member, Stood(person, Membership("alice", MemberRole.Member)).Standing);
        Assert.Equal(Standing.None, Stood(person, Membership("alice", MemberRole.App)).Standing);
        Assert.Equal(Standing.None, Stood(person, null).Standing);
        // Someone else's membership proves nothing for this caller.
        Assert.Equal(Standing.None, Stood(person, Membership("bob", MemberRole.Owner)).Standing);
        Assert.Equal(Standing.Guest, Stood(Edge.Guest("try-1", "try-1", new BrainId("try-1")), Membership("try-1", MemberRole.Owner)).Standing);
        // Stand replaces: a later edge with no membership leaves no standing behind.
        Assert.Equal(Standing.None, Stood(Stood(person, Membership("alice", MemberRole.Owner)), null).Standing);
    }

    [Fact]
    public void OwnerPresentNeedsAPresentPersonWhoOwnsTheBrain()
    {
        var owner = Stood(Edge.Person("alice", "alice", Brain), Membership("alice", MemberRole.Owner));
        var member = Stood(Edge.Person("alice", "alice", Brain), Membership("alice", MemberRole.Member));
        var agent = Stood(Edge.Agent(new Actor.Person("alice", "alice"), Brain), Membership("alice", MemberRole.Owner));
        var app = Stood(Edge.App("notes", new Actor.Person("alice", "alice"), Brain), Membership("alice", MemberRole.Owner));

        Assert.True(owner.IsOwnerPresent);
        Assert.True(owner.IsOwnerAct("any"));
        Assert.False(member.IsOwnerPresent);
        Assert.False(agent.HumanPresent);
        Assert.False(agent.IsOwnerPresent);
        Assert.False(app.HumanPresent);
        Assert.False(app.IsOwnerPresent);
    }

    [Fact]
    public void OnlyAnEdgeAppTheEdgeProvedTheOwnerPresentOnIsPresent()
    {
        var alice = new Actor.Person("alice", "alice");
        var cli = Stood(Edge.App("cli", alice, Brain), Membership("alice", MemberRole.Owner), presentEdgeApp: true);
        Assert.Equal(new Agency.OwnerSurface("edge:cli"), cli.Agency);
        Assert.True(cli.HumanPresent);
        Assert.True(cli.IsOwnerPresent);

        // Not asked for, a member's session, or an agent: never present.
        Assert.False(Stood(Edge.App("cli", alice, Brain), Membership("alice", MemberRole.Owner)).IsOwnerPresent);
        Assert.False(Stood(Edge.App("cli", alice, Brain), Membership("alice", MemberRole.Member), presentEdgeApp: true).IsOwnerPresent);
        Assert.False(Stood(Edge.Agent(alice, Brain), Membership("alice", MemberRole.Owner), presentEdgeApp: true).IsOwnerPresent);
        // An app whose agency names another app's edge surface is not present.
        var forged = TestCallers.With(Edge.App("notes", alice, Brain), Standing.Owner, new Agency.OwnerSurface("edge:cli"));
        Assert.False(forged.HumanPresent);
    }

    [Fact]
    public void AHopThroughADeclaredSurfaceKeepsTheOwnerPresentAndAnyOtherDelegates()
    {
        var owner = Stood(Edge.Person("alice", "alice", Brain), Membership("alice", MemberRole.Owner));

        var throughSurface = TestCallers.Hop(owner, Neuron("app.surface"), typeof(SurfaceScreen));
        Assert.Equal(new Agency.OwnerSurface("app.surface"), throughSurface.Agency);
        Assert.True(throughSurface.IsOwnerPresent);
        Assert.True(TestCallers.Hop(owner, Neuron("app.contract"), typeof(ContractSurface)).IsOwnerPresent);

        var throughPlain = TestCallers.Hop(throughSurface, Neuron("plain"), typeof(PlainNeuron));
        Assert.Equal(Agency.Delegated.Undeclared("plain", ownerPresentOrigin: true), throughPlain.Agency);
        Assert.Equal(Standing.Owner, throughPlain.Standing);
        Assert.False(throughPlain.IsOwnerPresent);
        Assert.False(throughPlain.IsOwnerAct("any"));

        // Delegated never rises again, a surface of another brain or an unloaded class is no surface.
        Assert.False(TestCallers.Hop(throughPlain, Neuron("app.surface"), typeof(SurfaceScreen)).IsOwnerPresent);
        Assert.False(TestCallers.Hop(owner, Neuron("app.surface", Other), typeof(SurfaceScreen)).IsOwnerPresent);
        Assert.False(TestCallers.Hop(owner, Neuron("app.surface"), fromClass: null).IsOwnerPresent);
    }

    [Fact]
    public void NoAgencyClaimsMoreThanTheCallersPositionShows()
    {
        var owner = Stood(Edge.Person("alice", "alice", Brain), Membership("alice", MemberRole.Owner));

        // A call that reached a neuron inside the cluster with no sending neuron (a resolver proxy, a direct grain call) is not
        // the person in person, though the agency it carried said Direct.
        var inside = TestCallers.Hop(owner, from: null, fromClass: null, inside: true);
        Assert.Equal(Agency.Delegated.Undeclared("inside"), inside.Agency);
        Assert.False(inside.IsOwnerPresent);

        // Direct with an intermediary, a surface named by another neuron, or an edge surface inside the cluster: all delegated.
        var relayed = Edge.RelayedPerson("alice", "alice", Brain, Neuron("relay"));
        Assert.False(TestCallers.With(relayed, Standing.Owner, new Agency.Direct()).IsOwnerPresent);
        Assert.False(TestCallers.With(relayed, Standing.Owner, new Agency.OwnerSurface("app.surface")).IsOwnerPresent);
        var cli = Stood(Edge.App("cli", new Actor.Person("alice", "alice"), Brain), Membership("alice", MemberRole.Owner), presentEdgeApp: true);
        Assert.True(cli.IsOwnerPresent);
        Assert.False(TestCallers.Hop(cli, from: null, fromClass: null, inside: true).IsOwnerPresent);
    }

    [Fact]
    public void AReactionIsNeverThePersonInPerson()
    {
        var owner = Stood(Edge.Person("alice", "alice", Brain), Membership("alice", MemberRole.Owner));
        var throughSurface = TestCallers.Hop(owner, Neuron("app.surface"), typeof(SurfaceScreen));

        foreach (var present in new[] { owner, throughSurface })
        {
            var reacting = DigitalBrain.Kernel.DeliveryCaller.Of(present, Brain);
            Assert.Equal(Agency.Delegated.Undeclared("reaction", ownerPresentOrigin: true), reacting.Agency);
            Assert.Equal(Standing.Owner, reacting.Standing);
            Assert.False(reacting.IsOwnerPresent);
        }

        var app = Stood(Edge.App("notes", new Actor.Person("alice", "alice"), Brain), Membership("alice", MemberRole.Owner));
        Assert.Same(app, DigitalBrain.Kernel.DeliveryCaller.Of(app, Brain));
    }

    [Fact]
    public void AClassFromACollectibleLoadContextIsNeverAnOwnerSurface()
    {
        // A synapse unit or runtime-authored code loads collectible: whatever it declares, it is not a surface of the owner.
        var context = new System.Runtime.Loader.AssemblyLoadContext("authority-facts", isCollectible: true);
        try
        {
            var copy = context.LoadFromAssemblyPath(typeof(AuthorityFacts).Assembly.Location);
            var declared = copy.GetType(typeof(SurfaceScreen).FullName!, throwOnError: true)!;
            Assert.True(Agency.IsOwnerSurface(typeof(SurfaceScreen)));
            Assert.NotNull(declared.GetCustomAttributes(inherit: false).SingleOrDefault(a => a.GetType().Name == nameof(OwnerSurfaceAttribute)));
            Assert.False(Agency.IsOwnerSurface(declared));
        }
        finally
        {
            context.Unload();
        }
    }

    [Fact]
    public void StandingBelongsToTheBrainItWasProvenIn()
    {
        var owner = Stood(Edge.Person("alice", "alice", Brain), Membership("alice", MemberRole.Owner));
        Assert.Equal(Standing.None, owner.ActingIn(Other).Standing);
        Assert.Equal(Standing.Owner, owner.ActingIn(Brain).Standing);
        var app = owner.Through("notes");
        Assert.Equal(new Agency.App("notes"), app.Agency);
        Assert.False(app.IsOwnerPresent);
    }

    [Fact]
    public void ADeclaredDelegateActsOnlyItsListedActsAndOnlyAfterAnOwnerPresentStart()
    {
        var alice = new Actor.Person("alice", "alice");
        Assert.Throws<ArgumentException>(() => Edge.OnBehalfOf(alice, Brain, typeof(UndeclaredFlow), via: Neuron("flow")));

        var minted = Edge.OnBehalfOf(alice, Brain, typeof(DeclaredFlow), via: Neuron("flow"));
        Assert.Equal(new Agency.Delegated("test.flow", false, ["act.a"]), minted.Agency);
        Assert.Equal(Standing.None, minted.Standing);
        Assert.True(minted.Inside);
        Assert.IsType<Actor.Person>(minted.Actor);
        Assert.False(minted.IsOwnerAct("act.a"));

        var started = TestCallers.With(minted, Standing.Owner, new Agency.Delegated("test.flow", true, ["act.a"]));
        Assert.False(started.IsOwnerPresent);
        Assert.True(started.IsOwnerAct("act.a"));
        Assert.False(started.IsOwnerAct("act.b"));
        Assert.False(TestCallers.With(minted, Standing.Member, started.Agency).IsOwnerAct("act.a"));
    }

    [Fact]
    public void TheShadowReturnsTheDecisionMadeAndCountsEveryDisagreement()
    {
        var counted = new List<(long Value, string? Site)>();
        using var listener = new MeterListener();
        listener.InstrumentPublished = (instrument, l) =>
        {
            if (instrument.Meter.Name == AuthorityShadow.MeterName && instrument.Name == AuthorityShadow.DisagreementsName) { l.EnableMeasurementEvents(instrument); }
        };
        listener.SetMeasurementEventCallback<long>((_, value, tags, _) =>
        {
            foreach (var tag in tags) { if (tag.Key == "site" && tag.Value as string == "authority-facts") { counted.Add((value, "authority-facts")); } }
        });
        listener.Start();

        Assert.True(AuthorityShadow.Compare("authority-facts", decided: true, shadow: true, caller: null));
        Assert.True(AuthorityShadow.Compare("authority-facts", decided: true, shadow: false, caller: null));
        Assert.False(AuthorityShadow.Compare("authority-facts", decided: false, shadow: true, caller: null));

        Assert.Equal(2, counted.Count);
    }
}
