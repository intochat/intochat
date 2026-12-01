using DigitalBrain.Access;
using DigitalBrain.Capabilities;
using DigitalBrain.Capabilities.Identity;
using DigitalBrain.Capabilities.Identity.Model;
using DigitalBrain.Capabilities.Storage.Gating;
using DigitalBrain.Confirmation;
using DigitalBrain.Identity.Local.Vault;
using DigitalBrain.Testing;

namespace DigitalBrain.Tests.Unit.Access;

// Caller.IsPersonInPerson(brain): the one stamped rule for "a person, in person, in this brain" every person-only gate reads.
public sealed class PresenceFacts
{
    private static readonly BrainId Brain = new("alice-brain");
    private static readonly BrainId Foreign = new("mallory-brain");
    private static readonly EdgeAuthority Edge = EdgeAuthority.CreateInternal();
    private static readonly Actor.Person Alice = new("alice", "alice");

    [OwnerSurface] private sealed class SurfaceScreen;

    public static TheoryData<string> Callers =>
    [
        "person", "in-conversation", "app-principal", "no-principal", "relayed-inside", "relayed-via", "surface-hop",
        "stamped-delegated", "agent", "app", "edge-app", "guest", "module", "scheduler", "kernel",
        "remote-verified", "remote-verified-via", "foreign-brain-person",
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
        // A person of another brain, as BrainEnvelopeReceiver mints them: the sender brain names them, with or without a relay.
        "remote-verified" => Edge.VerifiedRemotePerson("alice", "alice", Brain),
        "remote-verified-via" => Edge.VerifiedRemotePerson("alice", "alice", Brain, via: new NeuronId(Brain, "relay", "default")),
        // A person in person, but in another brain than the one the gate guards.
        "foreign-brain-person" => Edge.Person("alice", "alice", Foreign),
        _ => Edge.Kernel(Brain),
    };

    [Theory]
    [MemberData(nameof(Callers))]
    public void OnlyASignedInPersonWithDirectAgencyOutsideAConversationInTheGatesBrainIsInPerson(string kind)
        => Assert.Equal(kind == "person", Of(kind).IsPersonInPerson(Brain));

    // #690 review N1: a person the cross-cloud relay verified, with no relay neuron, used to be Direct (and so in person). Their
    // brain names them, so they are never in person: not in the receiving brain, and not even in their own.
    [Fact]
    public void ARemotePersonIsNeverInPerson()
    {
        var remote = Edge.VerifiedRemotePerson("alice", "alice", Foreign);
        Assert.True(remote.Direct);
        Assert.Equal(Agency.Delegated.Undeclared("remote"), remote.Agency);
        Assert.False(remote.IsPersonInPerson(Brain));
        Assert.False(remote.IsPersonInPerson(Foreign));
    }

    [Fact]
    public void PresenceIsReadFromTheStampNotFromThePosition()
    {
        var delegated = Of("stamped-delegated");
        Assert.True(delegated.Direct);
        Assert.False(delegated.IsPersonInPerson(Brain));

        // A present owner through a surface or an edge app is present, but not the person in person.
        Assert.True(Of("surface-hop").HumanPresent);
        Assert.True(Of("edge-app").HumanPresent);
        Assert.False(Of("surface-hop").IsPersonInPerson(Brain));
        Assert.False(Of("edge-app").IsPersonInPerson(Brain));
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
        if (kind != "no-principal") { Assert.Equal(caller.IsPersonInPerson(caller.Brain), Answerer.Of(caller, caller.Brain).IsPerson); }
        Assert.Equal(caller.IsPersonInPerson(caller.Brain) || platform, StorageWriteGate.CanBypassWorkspaceConfirmation(caller.Brain, caller));
    }

    // #690 review N4: the vault, the brain directory and brain creation read Caller.Direct (the position) and admitted a person
    // the cross-cloud relay verified under the owner's principal. They read the predicate now.
    [Fact]
    public void TheVaultAndTheDirectoryRefuseARemotePersonUnderTheOwnersPrincipal()
    {
        var owner = Edge.Person("alice", "alice", Brain);
        var remote = Edge.VerifiedRemotePerson("alice", "alice", Foreign);
        var directory = new BrainDirectory
        {
            BrainId = Brain.Value,
            Members = [new Member { PrincipalId = "alice", AccountId = "alice", BrainId = Brain.Value, Role = MemberRole.Owner, DisplayName = "Alice", JoinedAt = DateTimeOffset.UnixEpoch }],
        };

        Assert.True(directory.OwnedBy(owner));
        Assert.False(directory.OwnedBy(remote));
        // The owner in person, but acting in another brain, does not own this one's membership.
        Assert.False(directory.OwnedBy(Edge.Person("alice", "alice", Foreign)));

        Assert.True(VaultPolicy.CanStore(owner, "alice"));
        Assert.True(VaultPolicy.CanRemove(owner, "alice"));
        Assert.False(VaultPolicy.CanStore(remote, "alice"));
        Assert.False(VaultPolicy.CanRemove(remote, "alice"));
        Assert.False(VaultPolicy.CanStore(Edge.Person("alice", "alice", Brain, "chat-1"), "alice"));
    }

    // #690 review N3: the predicate says nothing about standing, so an owner-only gate reads Standing.Owner beside it.
    [Fact]
    public void AMemberInPersonIsInPersonButNotTheOwner()
    {
        var member = TestCallers.Stand(Edge.Person("bob", "bob", Brain), Standing.Member);
        var owner = TestCallers.Stand(Edge.Person("alice", "alice", Brain), Standing.Owner);
        Assert.True(member.IsPersonInPerson(Brain));
        Assert.False(member.IsOwnerPresent);
        Assert.True(owner.IsPersonInPerson(Brain));
        Assert.True(owner.IsOwnerPresent);
    }
}
