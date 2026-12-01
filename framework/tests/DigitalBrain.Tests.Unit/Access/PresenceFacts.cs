using DigitalBrain.Access;
using DigitalBrain.Capabilities;
using DigitalBrain.Capabilities.Storage.Gating;
using DigitalBrain.Confirmation;
using DigitalBrain.Testing;

namespace DigitalBrain.Tests.Unit.Access;

// Caller.PersonInPerson: the one stamped rule for "a person, in person" every person-only gate reads.
public sealed class PresenceFacts
{
    private static readonly BrainId Brain = new("alice-brain");
    private static readonly EdgeAuthority Edge = EdgeAuthority.CreateInternal();
    private static readonly Actor.Person Alice = new("alice", "alice");

    [OwnerSurface] private sealed class SurfaceScreen;

    public static TheoryData<string> Callers =>
    [
        "person", "in-conversation", "app-principal", "no-principal", "relayed-inside", "relayed-via", "surface-hop",
        "stamped-delegated", "agent", "app", "edge-app", "guest", "module", "scheduler", "kernel",
    ];

    private static Caller Of(string kind) => kind switch
    {
        "person" => Edge.Person("alice", "alice", Brain),
        "in-conversation" => Edge.Person("alice", "alice", Brain, "chat-1"),
        "app-principal" => Edge.Person(AppPrincipal.Id("alice-brain/apps/notes"), "alice", Brain),
        "no-principal" => Edge.Person("", "alice", Brain),
        "relayed-inside" => Edge.RelayedPerson("alice", "alice", Brain),
        "relayed-via" => Edge.RelayedPerson("alice", "alice", Brain, via: new NeuronId(Brain, "relay", "default"), inside: false),
        "surface-hop" => TestCallers.Hop(Edge.Person("alice", "alice", Brain), new NeuronId(Brain, "screen", "default"), typeof(SurfaceScreen), inside: false),
        // In position a direct person (no Via, not Inside), but the stamp says delegated: the stamp decides.
        "stamped-delegated" => TestCallers.With(Edge.Person("alice", "alice", Brain), Standing.Owner, Agency.Delegated.Undeclared("flow")),
        "agent" => Edge.Agent(Alice, Brain),
        "app" => Edge.App("notes", Alice, Brain),
        "edge-app" => TestCallers.Stand(Edge.App("cli", Alice, Brain), Standing.Owner, presentEdgeApp: true),
        "guest" => Edge.Guest("try-1", "try-1", new BrainId("try-1")),
        "module" => Edge.Module("m", Brain),
        "scheduler" => Edge.Scheduler(Brain),
        _ => Edge.Kernel(Brain),
    };

    [Theory]
    [MemberData(nameof(Callers))]
    public void OnlyASignedInPersonWithDirectAgencyOutsideAConversationIsInPerson(string kind)
        => Assert.Equal(kind == "person", Of(kind).PersonInPerson);

    [Fact]
    public void PresenceIsReadFromTheStampNotFromThePosition()
    {
        var delegated = Of("stamped-delegated");
        Assert.True(delegated.Direct);
        Assert.False(delegated.PersonInPerson);

        // A present owner through a surface or an edge app is present, but not the person in person.
        Assert.True(Of("surface-hop").HumanPresent);
        Assert.True(Of("edge-app").HumanPresent);
        Assert.False(Of("surface-hop").PersonInPerson);
        Assert.False(Of("edge-app").PersonInPerson);
    }

    // OS-64: the confirmation answerer and the storage gate read the predicate, so a person in a model conversation, under an
    // app principal, or stamped delegated is no longer the person (the storage gate used to admit all three).
    [Theory]
    [MemberData(nameof(Callers))]
    public void TheAnswererAndTheStorageGateReadThePredicate(string kind)
    {
        var caller = Of(kind);
        var platform = kind is "module" or "kernel";
        // A person with no principal has no confirmation principal to answer as.
        if (kind != "no-principal") { Assert.Equal(caller.PersonInPerson, Answerer.Of(caller, caller.Brain).IsPerson); }
        Assert.Equal(caller.PersonInPerson || platform, StorageWriteGate.CanBypassWorkspaceConfirmation(caller.Brain, caller));
    }
}
