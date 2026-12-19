using DigitalBrain.Access;
using DigitalBrain.Capabilities;
using DigitalBrain.Capabilities.Identity;
using DigitalBrain.Capabilities.Identity.Model;
using DigitalBrain.Capabilities.Storage.Gating;
using DigitalBrain.Confirmation;
using DigitalBrain.Identity.Local.Vault;
using DigitalBrain.Testing;

namespace DigitalBrain.Tests.Unit.Access;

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
        "stamped-delegated" => TestCallers.With(Edge.Person("alice", "alice", Brain), Standing.Owner, Agency.Delegated.Undeclared("flow")),
        "agent" => Edge.Agent(Alice, Brain),
        "app" => Edge.App("notes", Alice, Brain),
        "edge-app" => TestCallers.Stand(Edge.App("cli", Alice, Brain), Standing.Owner, presentEdgeApp: true),
        "guest" => Edge.Guest("try-1", "try-1", new BrainId("try-1")),
        "module" => Edge.Module("m", Brain),
        "scheduler" => Edge.Scheduler(Brain),
        "remote-verified" => Edge.VerifiedRemotePerson("alice", "alice", Brain),
        "remote-verified-via" => Edge.VerifiedRemotePerson("alice", "alice", Brain, via: new NeuronId(Brain, "relay", "default")),
        "foreign-brain-person" => Edge.Person("alice", "alice", Foreign),
        _ => Edge.Kernel(Brain),
    };

    [Theory]
    [MemberData(nameof(Callers))]
    public void OnlyASignedInPersonWithDirectAgencyOutsideAConversationInTheGatesBrainIsInPerson(string kind)
        => Assert.Equal(kind == "person", Of(kind).IsPersonInPerson(Brain));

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

        Assert.True(Of("surface-hop").HumanPresent);
        Assert.True(Of("edge-app").HumanPresent);
        Assert.False(Of("surface-hop").IsPersonInPerson(Brain));
        Assert.False(Of("edge-app").IsPersonInPerson(Brain));
    }

    [Theory]
    [MemberData(nameof(Callers))]
    public void TheAnswererAndTheStorageGateReadThePredicate(string kind)
    {
        var caller = Of(kind);
        var platform = kind is "module" or "kernel";
        if (kind != "no-principal") { Assert.Equal(caller.IsPersonInPerson(caller.Brain), Answerer.Of(caller, caller.Brain).IsPerson); }
        Assert.Equal(caller.IsPersonInPerson(caller.Brain) || platform, StorageWriteGate.CanBypassWorkspaceConfirmation(caller.Brain, caller));
    }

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
        Assert.False(directory.OwnedBy(Edge.Person("alice", "alice", Foreign)));

        Assert.True(VaultPolicy.CanStore(owner, "alice"));
        Assert.True(VaultPolicy.CanRemove(owner, "alice"));
        Assert.False(VaultPolicy.CanStore(remote, "alice"));
        Assert.False(VaultPolicy.CanRemove(remote, "alice"));
        Assert.False(VaultPolicy.CanStore(Edge.Person("alice", "alice", Brain, "chat-1"), "alice"));
    }

    [Fact]
    public void StandingACallerNeverRaisesItsAgency()
    {
        var fresh = TestCallers.Stand(Edge.Person("alice", "alice", Brain), Standing.Owner);
        Assert.True(fresh.IsPersonInPerson(Brain));
        Assert.True(fresh.IsOwnerPresent);

        Caller[] notInPerson =
        [
            Edge.ActingIn(Edge.VerifiedRemotePerson("alice", "alice", Foreign), Brain),
            Edge.ActingIn(TestCallers.With(Edge.Person("alice", "alice", Foreign), Standing.Owner, Agency.Delegated.Undeclared("flow")), Brain),
            TestCallers.With(Edge.Person("alice", "alice", Brain), Standing.None, Agency.Delegated.Undeclared("flow")),
        ];
        foreach (var caller in notInPerson)
        {
            var stood = TestCallers.Stand(caller, Standing.Owner);
            Assert.IsType<Agency.Delegated>(stood.Agency);
            Assert.False(stood.IsPersonInPerson(Brain));
            Assert.False(stood.IsOwnerPresent);
        }

        var cli = TestCallers.Stand(Edge.App("cli", Alice, Brain), Standing.Owner, presentEdgeApp: true);
        Assert.True(cli.IsOwnerPresent);
        Assert.Equal(new Agency.App("cli"), TestCallers.Stand(cli, Standing.Owner).Agency);
    }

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
