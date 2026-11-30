using System.Text.Json;
using DigitalBrain;
using DigitalBrain.Access;
using DigitalBrain.Capabilities.Identity;
using DigitalBrain.Capabilities.Identity.Model;
using DigitalBrain.Invocation;
using DigitalBrain.Runtime.Http;
using DigitalBrain.Testing;
using IntoChat.OS.Apps.Ino;
using IntoChat.OS.Apps.Settings;
using IntoChat.OS.Kernel.Platform;
using IntoChat.OS.Kernel.Sandbox;
using IntoChat.OS.Modules.AI.Agents.Context.Rules;
using IntoChat.OS.Modules.Apps;
using IntoChat.OS.Modules.Apps.Flows;
using IntoChat.OS.Sandbox.Wire;
using OwnerActs = IntoChat.OS.Modules.Identity.Contracts.Accounts.OwnerActs;
using ShippedGrants = IntoChat.OS.Modules.Identity.Contracts.Grants.ShippedGrants;

namespace IntoChat.OS.Tests.Unit.Modules.Identity;

// Item 857, step 1a (shadow mode): the stamped predicates (Caller.IsOwnerPresent / IsOwnerAct) beside the owner checks that still
// decide. Every caller kind is run through every shadowed check; each row states what the old check decides and what the predicate
// says. Where they differ the row carries its reason, and only the reasons listed here are accepted.
public sealed class AuthorityShadowFacts
{
    private static readonly BrainId Brain = new("ada");
    private static readonly Actor.Person Ada = new("ada", "ada");
    private static readonly Actor.Person Bob = new("bob", "bob");
    private static readonly Actor.Person Eve = new("eve", "eve");

    private static Member Membership(Actor.Person person, MemberRole role) => new()
    {
        PrincipalId = person.Principal,
        AccountId = person.Account,
        BrainId = Brain.Value,
        Role = role,
        DisplayName = person.Principal,
    };

    // What the edge does after its membership decision (BrainRouteGroups.Stood).
    private static Caller Stood(EdgeAuthority edge, Caller caller, Member? member, bool presentEdgeApp = false)
        => edge.Stand(caller, BrainRouteGroups.StandingOf(caller, member), presentEdgeApp);

    private sealed class Owners : IBrainOwners
    {
        public Task<string?> OwnerAccount(BrainId brain, CancellationToken cancellationToken = default)
            => Task.FromResult<string?>(brain == Brain ? Ada.Account : null);
    }

    private sealed class PlainNeuron;

    private static readonly BrainDirectory Directory = new()
    {
        BrainId = Brain.Value,
        AccountId = Ada.Account,
        Members = [Membership(Ada, MemberRole.Owner), Membership(Bob, MemberRole.Member)],
    };

    private static NeuronId At(string type, string key = "default") => new(Brain, type, key);

    // Known, intended disagreements. Each is a reason the predicate and the old check differ, and the decision that explains it.
    private const string UnionOfSurfaces =
        "owner decision (d): one declared [OwnerSurface] set (app.settings, settings.general, app.ino, app.files) replaces the two per-check lists";
    private const string CliIsAnOwnerSurface =
        "owner decision (b): the shipped cli with the owner's live session is OwnerSurface(edge:cli) and may do owner-present acts";
    private const string SurfaceIsPresence =
        "the model: a person through a declared owner surface is present; BrainDirectory.OwnedBy accepted only a Direct person";
    private const string StandingOnlyFromDecide =
        "standing is proven only by the edge's membership decision: a person minted without it (an edge outside the brain route groups, a relayed or bootstrap person) stands at None";
    private const string RemoteRelayUnproven =
        "the cross-cloud relay edge does not prove standing yet (VerifiedRemotePerson stands at None); the old check trusts the verified handshake";

    public sealed record Row(string Site, string Caller, bool Old, bool New, string? Reason)
    {
        public override string ToString() => $"{Site} / {Caller}";
    }

    private static Dictionary<string, Caller> Callers(EdgeAuthority edge)
    {
        var owner = Stood(edge, edge.Person(Ada.Principal, Ada.Account, Brain), Membership(Ada, MemberRole.Owner));
        var throughFiles = TestCallers.Hop(owner, At("app.files"), typeof(FilesWorkspaceScreen));
        return new()
        {
            ["owner direct"] = owner,
            ["owner via app.settings"] = TestCallers.Hop(owner, At("app.settings"), typeof(SettingsApp)),
            ["owner via settings.general"] = TestCallers.Hop(owner, At("settings.general"), typeof(GeneralAppearanceSettings)),
            ["owner via app.ino"] = TestCallers.Hop(owner, At("app.ino"), typeof(InoApp)),
            ["owner via app.files"] = throughFiles,
            ["owner via a plain neuron"] = TestCallers.Hop(owner, At("notes.store"), typeof(PlainNeuron)),
            ["owner via app.files then the shared-with-me relay"] = TestCallers.Hop(throughFiles, At(SharedWithMeDefaults.TypeName, SharedWithMeDefaults.KeyPart), typeof(SharedWithMeNeuron)),
            ["member direct"] = Stood(edge, edge.Person(Bob.Principal, Bob.Account, Brain), Membership(Bob, MemberRole.Member)),
            ["agent for the owner"] = Stood(edge, edge.Agent(Ada, Brain), Membership(Ada, MemberRole.Owner)),
            ["agent for the owner via app.ino"] = TestCallers.Hop(Stood(edge, edge.Agent(Ada, Brain), Membership(Ada, MemberRole.Owner)), At("app.ino"), typeof(InoApp)),
            ["app for the owner"] = Stood(edge, edge.App("app.notes", Ada, Brain), Membership(Ada, MemberRole.Owner)),
            ["foreign person"] = Stood(edge, edge.Person(Eve.Principal, Eve.Account, Brain), null),
            ["delegated engineer flow"] = edge.OnBehalfOf(Ada, Brain, typeof(EngineerFlow), via: At(EngineerFlow.Alias, "run-1")),
            ["delegated connected engineering"] = edge.OnBehalfOf(Ada, Brain, typeof(LocalConnectedEngineeringExecutor), via: At("devices.link", "device-link")),
            ["delegated code block"] = edge.OnBehalfOf(Ada, Brain, typeof(CodeBlockDelegate), via: At("flow.code-orchestration", "block-1")),
            ["cli, owner's live session"] = Stood(edge, edge.App(ShippedGrants.CliApp, Ada, Brain), Membership(Ada, MemberRole.Owner), presentEdgeApp: true),
            ["cli, member's session"] = Stood(edge, edge.App(ShippedGrants.CliApp, Bob, Brain), Membership(Bob, MemberRole.Member), presentEdgeApp: true),
            ["script app, owner's session"] = Stood(edge, edge.App("script.backup", Ada, Brain), Membership(Ada, MemberRole.Owner)),
            ["unattended run (scheduler)"] = edge.Scheduler(Brain),
            ["module"] = edge.Module("apps.files", Brain),
            ["owner person without the edge's decision"] = edge.Person(Ada.Principal, Ada.Account, Brain),
            ["owner relayed inside without a neuron"] = edge.RelayedPerson(Ada.Principal, Ada.Account, Brain, via: null, inside: true),
            ["owner relayed through the shared-with-me relay"] = edge.RelayedPerson(Ada.Principal, Ada.Account, Brain, via: At(SharedWithMeDefaults.TypeName, SharedWithMeDefaults.KeyPart)),
            ["remote verified owner through the relay"] = edge.VerifiedRemotePerson(Ada.Principal, Ada.Account, Brain, via: At(SharedWithMeDefaults.TypeName, SharedWithMeDefaults.KeyPart)),
        };
    }

    // Site, caller, old decision, predicate, reason when they differ.
    private static readonly Row[] Table =
    [
        // PersonActs.Require (file shares, friends): old surfaces app.files and app.settings.
        new("person-acts", "owner direct", true, true, null),
        new("person-acts", "owner via app.settings", true, true, null),
        new("person-acts", "owner via app.files", true, true, null),
        new("person-acts", "owner via settings.general", false, true, UnionOfSurfaces),
        new("person-acts", "owner via app.ino", false, true, UnionOfSurfaces),
        new("person-acts", "owner via a plain neuron", false, false, null),
        new("person-acts", "member direct", false, false, null),
        new("person-acts", "agent for the owner", false, false, null),
        new("person-acts", "agent for the owner via app.ino", false, false, null),
        new("person-acts", "app for the owner", false, false, null),
        new("person-acts", "foreign person", false, false, null),
        new("person-acts", "delegated engineer flow", false, false, null),
        new("person-acts", "delegated connected engineering", false, false, null),
        new("person-acts", "delegated code block", false, false, null),
        new("person-acts", "cli, owner's live session", false, true, CliIsAnOwnerSurface),
        new("person-acts", "cli, member's session", false, false, null),
        new("person-acts", "script app, owner's session", false, false, null),
        new("person-acts", "unattended run (scheduler)", false, false, null),
        new("person-acts", "module", false, false, null),
        new("person-acts", "owner person without the edge's decision", true, false, StandingOnlyFromDecide),
        new("person-acts", "owner relayed inside without a neuron", true, false, StandingOnlyFromDecide),

        // PostureInterruptByOwner.IsOwner (Stop Ino and Resume): old surfaces app.settings, settings.general and app.ino.
        new("posture-interrupt", "owner direct", true, true, null),
        new("posture-interrupt", "owner via app.settings", true, true, null),
        new("posture-interrupt", "owner via settings.general", true, true, null),
        new("posture-interrupt", "owner via app.ino", true, true, null),
        new("posture-interrupt", "owner via app.files", false, true, UnionOfSurfaces),
        new("posture-interrupt", "owner via a plain neuron", false, false, null),
        new("posture-interrupt", "member direct", false, false, null),
        new("posture-interrupt", "agent for the owner", false, false, null),
        new("posture-interrupt", "agent for the owner via app.ino", false, false, null),
        new("posture-interrupt", "app for the owner", false, false, null),
        new("posture-interrupt", "foreign person", false, false, null),
        new("posture-interrupt", "delegated engineer flow", false, false, null),
        new("posture-interrupt", "delegated connected engineering", false, false, null),
        new("posture-interrupt", "delegated code block", false, false, null),
        new("posture-interrupt", "cli, owner's live session", false, true, CliIsAnOwnerSurface),
        new("posture-interrupt", "cli, member's session", false, false, null),
        new("posture-interrupt", "script app, owner's session", false, false, null),
        new("posture-interrupt", "owner person without the edge's decision", true, false, StandingOnlyFromDecide),
        new("posture-interrupt", "owner relayed inside without a neuron", true, false, StandingOnlyFromDecide),

        // FriendRelay.Require, owner part (a person's relay neuron calling another brain's door for its owner).
        new("friend-relay", "owner via app.files then the shared-with-me relay", true, true, null),
        new("friend-relay", "owner direct", false, false, null),
        new("friend-relay", "member direct", false, false, null),
        new("friend-relay", "agent for the owner", false, false, null),
        new("friend-relay", "foreign person", false, false, null),
        new("friend-relay", "delegated engineer flow", false, false, null),
        new("friend-relay", "owner relayed through the shared-with-me relay", true, false, StandingOnlyFromDecide),
        new("friend-relay", "remote verified owner through the relay", true, false, RemoteRelayUnproven),

        // BrainDirectory.OwnedBy (members and grants): old rule is a Direct person whose principal is the Owner member's.
        new("directory", "owner direct", true, true, null),
        new("directory", "owner via app.settings", false, true, SurfaceIsPresence),
        new("directory", "owner via settings.general", false, true, SurfaceIsPresence),
        new("directory", "owner via app.ino", false, true, SurfaceIsPresence),
        new("directory", "owner via app.files", false, true, SurfaceIsPresence),
        new("directory", "owner via a plain neuron", false, false, null),
        new("directory", "member direct", false, false, null),
        new("directory", "agent for the owner", false, false, null),
        new("directory", "app for the owner", false, false, null),
        new("directory", "foreign person", false, false, null),
        new("directory", "delegated engineer flow", false, false, null),
        new("directory", "delegated code block", false, false, null),
        new("directory", "cli, owner's live session", false, true, CliIsAnOwnerSurface),
        new("directory", "cli, member's session", false, false, null),
        new("directory", "unattended run (scheduler)", false, false, null),
        new("directory", "owner person without the edge's decision", true, false, StandingOnlyFromDecide),
    ];

    public static TheoryData<Row> Rows => new(Table);

    [Theory]
    [MemberData(nameof(Rows))]
    public async Task EveryCallerGetsTheStatedDecisionFromBothTheOldCheckAndThePredicate(Row row)
    {
        var caller = Callers(EdgeAuthority_Of())[row.Caller];

        var (old, shadow) = await Decide(row.Site, caller);

        Assert.Equal(row.Old, old);
        Assert.Equal(row.New, shadow);
        // A disagreement needs a reason and an agreement needs none.
        Assert.Equal(row.Reason is null, old == shadow);
    }

    [Fact]
    public void TheKnownDisagreementsAreExactlyTheListedReasons()
    {
        var reasons = Table.Select(r => r.Reason).OfType<string>().Distinct().Order(StringComparer.Ordinal).ToArray();
        Assert.Equal(
            new[] { UnionOfSurfaces, CliIsAnOwnerSurface, SurfaceIsPresence, StandingOnlyFromDecide, RemoteRelayUnproven }.Order(StringComparer.Ordinal),
            reasons);
    }

    private static async Task<(bool Old, bool Shadow)> Decide(string site, Caller caller)
    {
        var owners = new Owners();
        switch (site)
        {
            case "person-acts":
                return (await PersonActs.Admits(caller, owners) is not null, caller.IsOwnerAct(OwnerActs.Share));
            case "posture-interrupt":
                return (await PostureInterruptByOwner.IsOwner(caller, Brain, owners), PostureInterruptByOwner.Shadow(caller, Brain));
            case "friend-relay":
                bool admitted;
                try
                {
                    await FriendRelay.Require(caller, SharedWithMeDefaults.TypeName, owners, resolvePeerAccount: null, allowVerifiedRemoteHandshake: true);
                    admitted = true;
                }
                catch (UnauthorizedAccessException) { admitted = false; }
                return (admitted, FriendRelay.OwnerThroughRelay(caller, SharedWithMeDefaults.TypeName));
            case "directory":
                return (Directory.OwnedBy(caller), caller.Brain.Value == Directory.BrainId && caller.IsOwnerPresent);
            default:
                throw new ArgumentOutOfRangeException(nameof(site), site, null);
        }
    }

    // ---- Audits: the three OnBehalfOf sites and the cli ----

    [Theory]
    [InlineData(typeof(EngineerFlow))]
    [InlineData(typeof(LocalConnectedEngineeringExecutor))]
    [InlineData(typeof(CodeBlockDelegate))]
    public void EachFlowActingForTheOwnerIsADeclaredDelegateThatDeclaresNoOwnerActYet(Type flow)
    {
        // Owner decision (a): flows acting for the owner keep today's owner-only abilities as declared delegates, never as a bare
        // person. None of the shadowed owner checks admits their caller today (the rows above), so none declares an act; the code
        // block, sandboxed code, is the narrowest of all.
        var declared = (OwnerDelegateAttribute?)Attribute.GetCustomAttribute(flow, typeof(OwnerDelegateAttribute));
        Assert.NotNull(declared);
        Assert.Empty(declared.Acts);
    }

    [Fact]
    public void OnlyTheShippedCliFromTheSessionsOwnPersonIsAPresentEdgeApp()
    {
        var edge = EdgeAuthority_Of();
        Assert.True(BrainCall.IsPresentEdgeApp(edge.App(ShippedGrants.CliApp, Ada, Brain), ShippedGrants.CliApp));
        Assert.False(BrainCall.IsPresentEdgeApp(edge.App("script.backup", Ada, Brain), "script.backup"));
        Assert.False(BrainCall.IsPresentEdgeApp(edge.App(ShippedGrants.CliApp, Ada, Brain), asApp: null));
        Assert.False(BrainCall.IsPresentEdgeApp(edge.Agent(Ada, Brain), ShippedGrants.CliApp));
        Assert.False(BrainCall.IsPresentEdgeApp(edge.Person(Ada.Principal, Ada.Account, Brain), ShippedGrants.CliApp));
    }

    [Fact]
    public void AnUnattendedRunIsNeverPresentAndActsAsTheOwnerOnlyThroughADeclaredDelegate()
    {
        var edge = EdgeAuthority_Of();
        var scheduler = edge.Scheduler(Brain);
        Assert.IsType<Agency.Platform>(scheduler.Agency);
        Assert.False(scheduler.IsOwnerAct(OwnerActs.PostureInterrupt));
        // The cli's own run, resumed later, is not the cli the owner was present on: it reaches a neuron as a hop, delegated.
        var cli = Stood(edge, edge.App(ShippedGrants.CliApp, Ada, Brain), Membership(Ada, MemberRole.Owner), presentEdgeApp: true);
        var resumed = TestCallers.Hop(cli, At("flow.code-orchestration", "run-1"), typeof(PlainNeuron));
        Assert.False(resumed.IsOwnerPresent);
        Assert.False(resumed.IsOwnerAct(OwnerActs.PostureInterrupt));
    }

    // ---- Standing never comes from outside: sandbox and relay ----

    [Fact]
    public void ASandboxOrRelaySuppliedStandingIsIgnored()
    {
        // Neither wire has anywhere to carry a standing or an agency, and a payload that names one binds to nothing.
        foreach (var wire in new[] { typeof(SandboxInvokeRequest), typeof(RemoteInvocationRequest) })
        {
            var names = wire.GetProperties().Select(p => p.Name).ToArray();
            Assert.DoesNotContain(names, n => n.Contains("Standing", StringComparison.OrdinalIgnoreCase) || n.Contains("Agency", StringComparison.OrdinalIgnoreCase));
        }

        var request = JsonSerializer.Deserialize<SandboxInvokeRequest>("""{"Contract":"IAgentContext","Method":"Set","ArgsJson":"[]","Standing":"Owner","Agency":"Direct"}""");
        Assert.NotNull(request);

        // What each edge mints from them stands at None: the sandbox's app, its code block's delegate, and the relay's remote person.
        var edge = EdgeAuthority_Of();
        Assert.Equal(Standing.None, edge.App("app.unit", new Actor.Person("app:unit", "ada"), Brain).Standing);
        Assert.Equal(Standing.None, edge.OnBehalfOf(Ada, Brain, typeof(CodeBlockDelegate), via: At("flow.code-orchestration", "block-1")).Standing);
        var remote = edge.VerifiedRemotePerson(Ada.Principal, Ada.Account, Brain);
        Assert.Equal(Standing.None, remote.Standing);
        Assert.False(remote.IsOwnerPresent);
    }

    private static EdgeAuthority EdgeAuthority_Of() => IntoChat.OS.Tests.TestEdge.Authority;
}
