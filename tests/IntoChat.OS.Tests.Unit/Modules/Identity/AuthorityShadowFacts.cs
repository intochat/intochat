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
    private static readonly BrainId Other = new("eve-brain");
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
    private static Caller Stood(Caller caller, Member? member, bool presentEdgeApp = false)
        => TestCallers.Stand(caller, BrainRouteGroups.StandingOf(caller, member), presentEdgeApp);

    private sealed class Owners : IBrainOwners
    {
        public Task<string?> OwnerAccount(BrainId brain, CancellationToken cancellationToken = default)
            => Task.FromResult<string?>(brain == Brain ? Ada.Account : brain == Other ? Eve.Account : null);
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
    private const string InsideWithoutSender =
        "a call that reached the check inside the cluster without a kernel hop from the neuron it names (a resolver proxy, a direct grain call) is not the person in person; the old checks read a missing or earlier Via as direct";
    private const string ConnectionsPageNotDeclared =
        "the tunnel switch lives on settings.connections, which the old check lists as an owner screen; it is not a declared [OwnerSurface] yet, so the predicate sees a delegated hop";
    private const string RemoteRelayUnproven =
        "the cross-cloud relay edge does not prove standing yet (VerifiedRemotePerson stands at None); the old check trusts the verified handshake";

    public sealed record Row(string Site, string Caller, bool Old, bool New, string? Reason)
    {
        public override string ToString() => $"{Site} / {Caller}";
    }

    private static Dictionary<string, Caller> Callers(EdgeAuthority edge)
    {
        var owner = Stood(edge.Person(Ada.Principal, Ada.Account, Brain), Membership(Ada, MemberRole.Owner));
        var throughFiles = TestCallers.Hop(owner, At("app.files"), typeof(FilesWorkspaceScreen));
        return new()
        {
            ["owner direct"] = owner,
            ["owner via app.settings"] = TestCallers.Hop(owner, At("app.settings"), typeof(SettingsApp)),
            ["owner via settings.connections"] = TestCallers.Hop(owner, At("settings.connections"), typeof(ConnectionsSettings)),
            ["owner via settings.general"] = TestCallers.Hop(owner, At("settings.general"), typeof(GeneralAppearanceSettings)),
            ["owner via app.ino"] = TestCallers.Hop(owner, At("app.ino"), typeof(InoApp)),
            ["owner via app.files"] = throughFiles,
            ["owner via a plain neuron"] = TestCallers.Hop(owner, At("notes.store"), typeof(PlainNeuron)),
            ["owner via app.files then the shared-with-me relay"] = TestCallers.Hop(throughFiles, At(SharedWithMeDefaults.TypeName, SharedWithMeDefaults.KeyPart), typeof(SharedWithMeNeuron)),
            ["member direct"] = Stood(edge.Person(Bob.Principal, Bob.Account, Brain), Membership(Bob, MemberRole.Member)),
            ["agent for the owner"] = Stood(edge.Agent(Ada, Brain), Membership(Ada, MemberRole.Owner)),
            ["agent for the owner via app.ino"] = TestCallers.Hop(Stood(edge.Agent(Ada, Brain), Membership(Ada, MemberRole.Owner)), At("app.ino"), typeof(InoApp)),
            ["app for the owner"] = Stood(edge.App("app.notes", Ada, Brain), Membership(Ada, MemberRole.Owner)),
            ["foreign person"] = Stood(edge.Person(Eve.Principal, Eve.Account, Brain), null),
            ["delegated engineer flow"] = edge.OnBehalfOf(Ada, Brain, typeof(EngineerFlow), via: At(EngineerFlow.Alias, "run-1")),
            ["delegated connected engineering"] = edge.OnBehalfOf(Ada, Brain, typeof(LocalConnectedEngineeringExecutor), via: At("devices.link", "device-link")),
            ["delegated code block"] = edge.OnBehalfOf(Ada, Brain, typeof(CodeBlockDelegate), via: At("flow.code-orchestration", "block-1")),
            ["cli, owner's live session"] = Stood(edge.App(ShippedGrants.CliApp, Ada, Brain), Membership(Ada, MemberRole.Owner), presentEdgeApp: true),
            ["cli, member's session"] = Stood(edge.App(ShippedGrants.CliApp, Bob, Brain), Membership(Bob, MemberRole.Member), presentEdgeApp: true),
            ["script app, owner's session"] = Stood(edge.App("script.backup", Ada, Brain), Membership(Ada, MemberRole.Owner)),
            ["unattended run (scheduler)"] = edge.Scheduler(Brain),
            ["module"] = edge.Module("apps.files", Brain),
            ["owner person without the edge's decision"] = edge.Person(Ada.Principal, Ada.Account, Brain),
            // The shape of the host mints of the owner: OAuthCallback, SecretRedactor, McpServersBootstrap, LocalWindowsDeviceBootstrap.
            ["owner relayed inside without a neuron"] = edge.RelayedPerson(Ada.Principal, Ada.Account, Brain, via: null, inside: true),
            ["owner direct, sent on inside without a hop"] = TestCallers.Hop(owner, from: null, fromClass: null, inside: true),
            // Review R1: app.settings -> X by a kernel hop, then X sends on without one; the edge filter delegates it to X.
            ["owner via app.settings, then sent on by another neuron without a hop"] = TestCallers.With(
                TestCallers.Hop(owner, At("app.settings"), typeof(SettingsApp)), Standing.Owner, Agency.Delegated.Undeclared("notes.store")),
            ["guest on its own brain"] = Stood(edge.Guest("try-1", "try-1", new BrainId("try-1")), Membership(new Actor.Person("try-1", "try-1"), MemberRole.Owner)),
            ["member via app.settings"] = TestCallers.Hop(Stood(edge.Person(Bob.Principal, Bob.Account, Brain), Membership(Bob, MemberRole.Member)), At("app.settings"), typeof(SettingsApp)),
            ["owner of another brain, in it"] = Stood(edge.Person(Eve.Principal, Eve.Account, Other), Membership(Eve, MemberRole.Owner)),
            ["owner acting in another brain"] = Stood(edge.Person(Ada.Principal, Ada.Account, Other), null),
            ["owner via app.files then another brain's relay"] = TestCallers.Hop(throughFiles, new NeuronId(Other, SharedWithMeDefaults.TypeName, SharedWithMeDefaults.KeyPart), typeof(SharedWithMeNeuron)),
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
        new("person-acts", "owner direct, sent on inside without a hop", true, false, InsideWithoutSender),
        new("person-acts", "owner via app.settings, then sent on by another neuron without a hop", true, false, InsideWithoutSender),
        new("person-acts", "guest on its own brain", false, false, null),
        new("person-acts", "member via app.settings", false, false, null),
        new("person-acts", "owner of another brain, in it", true, true, null),

        // InterruptByOwner.IsOwner (Stop Ino and Resume): old surfaces app.settings, settings.general and app.ino.
        new("interrupt", "owner direct", true, true, null),
        new("interrupt", "owner via app.settings", true, true, null),
        new("interrupt", "owner via settings.general", true, true, null),
        new("interrupt", "owner via app.ino", true, true, null),
        new("interrupt", "owner via app.files", false, true, UnionOfSurfaces),
        new("interrupt", "owner via a plain neuron", false, false, null),
        new("interrupt", "member direct", false, false, null),
        new("interrupt", "agent for the owner", false, false, null),
        new("interrupt", "agent for the owner via app.ino", false, false, null),
        new("interrupt", "app for the owner", false, false, null),
        new("interrupt", "foreign person", false, false, null),
        new("interrupt", "delegated engineer flow", false, false, null),
        new("interrupt", "delegated connected engineering", false, false, null),
        new("interrupt", "delegated code block", false, false, null),
        new("interrupt", "cli, owner's live session", false, true, CliIsAnOwnerSurface),
        new("interrupt", "cli, member's session", false, false, null),
        new("interrupt", "script app, owner's session", false, false, null),
        new("interrupt", "owner person without the edge's decision", true, false, StandingOnlyFromDecide),
        new("interrupt", "owner relayed inside without a neuron", true, false, StandingOnlyFromDecide),
        new("interrupt", "owner direct, sent on inside without a hop", true, false, InsideWithoutSender),
        new("interrupt", "owner via app.settings, then sent on by another neuron without a hop", true, false, InsideWithoutSender),
        new("interrupt", "guest on its own brain", false, false, null),
        new("interrupt", "member via app.settings", false, false, null),
        new("interrupt", "owner of another brain, in it", false, false, null),
        new("interrupt", "unattended run (scheduler)", false, false, null),
        new("interrupt", "module", false, false, null),

        // FriendRelay.Require, owner part (a person's relay neuron calling another brain's door for its owner).
        new("friend-relay", "owner via app.files then the shared-with-me relay", true, true, null),
        new("friend-relay", "owner direct", false, false, null),
        new("friend-relay", "member direct", false, false, null),
        new("friend-relay", "agent for the owner", false, false, null),
        new("friend-relay", "foreign person", false, false, null),
        new("friend-relay", "delegated engineer flow", false, false, null),
        new("friend-relay", "owner relayed through the shared-with-me relay", true, false, StandingOnlyFromDecide),
        new("friend-relay", "remote verified owner through the relay", true, false, RemoteRelayUnproven),
        new("friend-relay", "owner via app.files then another brain's relay", false, false, null),
        new("friend-relay", "owner direct, sent on inside without a hop", false, false, null),
        new("friend-relay", "owner via app.settings, then sent on by another neuron without a hop", false, false, null),
        new("friend-relay", "cli, owner's live session", false, false, null),
        new("friend-relay", "unattended run (scheduler)", false, false, null),

        // WebhooksTunnelOwner.IsOwner (the machine-wide tunnel switch): a person whose account owns the install's home brain, directly
        // or through an owner screen; an agent or app acting for the owner is refused.
        new("webhooks-tunnel", "owner direct", true, true, null),
        new("webhooks-tunnel", "owner via app.settings", true, true, null),
        new("webhooks-tunnel", "owner via settings.connections", true, false, ConnectionsPageNotDeclared),
        new("webhooks-tunnel", "owner via settings.general", true, true, null),
        new("webhooks-tunnel", "owner via app.ino", true, true, null),
        new("webhooks-tunnel", "owner via app.files", true, true, null),
        new("webhooks-tunnel", "owner via a plain neuron", false, false, null),
        new("webhooks-tunnel", "member direct", false, false, null),
        new("webhooks-tunnel", "member via app.settings", false, false, null),
        new("webhooks-tunnel", "agent for the owner", false, false, null),
        new("webhooks-tunnel", "agent for the owner via app.ino", false, false, null),
        new("webhooks-tunnel", "app for the owner", false, false, null),
        new("webhooks-tunnel", "foreign person", false, false, null),
        new("webhooks-tunnel", "delegated engineer flow", false, false, null),
        new("webhooks-tunnel", "delegated connected engineering", false, false, null),
        new("webhooks-tunnel", "delegated code block", false, false, null),
        new("webhooks-tunnel", "cli, owner's live session", false, true, CliIsAnOwnerSurface),
        new("webhooks-tunnel", "cli, member's session", false, false, null),
        new("webhooks-tunnel", "script app, owner's session", false, false, null),
        new("webhooks-tunnel", "unattended run (scheduler)", false, false, null),
        new("webhooks-tunnel", "module", false, false, null),
        new("webhooks-tunnel", "owner person without the edge's decision", true, false, StandingOnlyFromDecide),
        new("webhooks-tunnel", "owner relayed inside without a neuron", true, false, StandingOnlyFromDecide),
        new("webhooks-tunnel", "owner direct, sent on inside without a hop", true, false, InsideWithoutSender),
        new("webhooks-tunnel", "owner via app.settings, then sent on by another neuron without a hop", true, false, InsideWithoutSender),
        new("webhooks-tunnel", "guest on its own brain", false, false, null),
        new("webhooks-tunnel", "owner of another brain, in it", false, false, null),
        new("webhooks-tunnel", "owner acting in another brain", false, false, null),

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
        new("directory", "owner direct, sent on inside without a hop", false, false, null),
        new("directory", "owner via app.settings, then sent on by another neuron without a hop", false, false, null),
        new("directory", "guest on its own brain", false, false, null),
        new("directory", "member via app.settings", false, false, null),
        new("directory", "owner of another brain, in it", false, false, null),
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
            new[] { UnionOfSurfaces, CliIsAnOwnerSurface, SurfaceIsPresence, StandingOnlyFromDecide, InsideWithoutSender, RemoteRelayUnproven, ConnectionsPageNotDeclared }.Order(StringComparer.Ordinal),
            reasons);
    }

    private static async Task<(bool Old, bool Shadow)> Decide(string site, Caller caller)
    {
        var owners = new Owners();
        switch (site)
        {
            case "person-acts":
                return (await PersonActs.Admits(caller, owners) is not null, caller.IsOwnerAct(OwnerActs.Share));
            case "interrupt":
                return (await InterruptByOwner.IsOwner(caller, Brain, owners), InterruptByOwner.Shadow(caller, Brain));
            case "webhooks-tunnel":
                return (await WebhooksTunnelOwner.IsOwner(caller, Brain, owners), WebhooksTunnelOwner.Shadow(caller, Brain));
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
    public void OnlyTheShippedCliOnThisMachineWithALiveSessionIsAPresentEdgeApp()
    {
        var edge = EdgeAuthority_Of();
        var cli = edge.App(ShippedGrants.CliApp, Ada, Brain);
        Assert.True(BrainCall.IsPresentEdgeApp(cli, ShippedGrants.CliApp, Request(System.Net.IPAddress.Loopback)));
        Assert.True(BrainCall.IsPresentEdgeApp(cli, ShippedGrants.CliApp, Request(System.Net.IPAddress.IPv6Loopback)));
        Assert.False(BrainCall.IsPresentEdgeApp(edge.App("script.backup", Ada, Brain), "script.backup", Request(System.Net.IPAddress.Loopback)));
        Assert.False(BrainCall.IsPresentEdgeApp(cli, asApp: null, Request(System.Net.IPAddress.Loopback)));
        Assert.False(BrainCall.IsPresentEdgeApp(edge.Agent(Ada, Brain), ShippedGrants.CliApp, Request(System.Net.IPAddress.Loopback)));
        Assert.False(BrainCall.IsPresentEdgeApp(edge.Person(Ada.Principal, Ada.Account, Brain), ShippedGrants.CliApp, Request(System.Net.IPAddress.Loopback)));
        // Security & QA: never from another machine (or an unknown one), never on a Basic credential.
        Assert.False(BrainCall.IsPresentEdgeApp(cli, ShippedGrants.CliApp, Request(System.Net.IPAddress.Parse("203.0.113.7"))));
        Assert.False(BrainCall.IsPresentEdgeApp(cli, ShippedGrants.CliApp, Request(remote: null)));
        Assert.False(BrainCall.IsPresentEdgeApp(cli, ShippedGrants.CliApp, Request(System.Net.IPAddress.Loopback, basic: true)));
        Assert.False(BrainCall.IsPresentEdgeApp(cli, ShippedGrants.CliApp, Request(System.Net.IPAddress.Loopback, authorization: "Bearer cli-token")));
        // IPv4-mapped loopback is this machine too.
        Assert.True(BrainCall.IsPresentEdgeApp(cli, ShippedGrants.CliApp, Request(System.Net.IPAddress.Loopback.MapToIPv6())));
        // Only the socket's own address counts: a forwarded request is never this machine, even from a known network.
        foreach (var header in new[] { "X-Forwarded-For", "Forwarded", "X-Original-For" })
        {
            var forwarded = Request(System.Net.IPAddress.Loopback);
            forwarded.Request.Headers[header] = "127.0.0.1";
            Assert.False(BrainCall.IsPresentEdgeApp(cli, ShippedGrants.CliApp, forwarded), header);
        }
    }

    private static Microsoft.AspNetCore.Http.DefaultHttpContext Request(System.Net.IPAddress? remote, bool basic = false, string? authorization = null)
    {
        var http = new Microsoft.AspNetCore.Http.DefaultHttpContext();
        http.Connection.RemoteIpAddress = remote;
        if (basic) { http.Request.Headers.Authorization = "Basic b3duZXI6c2VjcmV0"; }
        if (authorization is not null) { http.Request.Headers.Authorization = authorization; }
        return http;
    }

    [Fact]
    public void AnUnattendedRunIsNeverPresentAndActsAsTheOwnerOnlyThroughADeclaredDelegate()
    {
        var edge = EdgeAuthority_Of();
        var scheduler = edge.Scheduler(Brain);
        Assert.IsType<Agency.Platform>(scheduler.Agency);
        Assert.False(scheduler.IsOwnerAct(OwnerActs.Interrupt));
        // The cli's own run, resumed later, is not the cli the owner was present on: it reaches a neuron as a hop, delegated.
        var cli = Stood(edge.App(ShippedGrants.CliApp, Ada, Brain), Membership(Ada, MemberRole.Owner), presentEdgeApp: true);
        var resumed = TestCallers.Hop(cli, At("flow.code-orchestration", "run-1"), typeof(PlainNeuron));
        Assert.False(resumed.IsOwnerPresent);
        Assert.False(resumed.IsOwnerAct(OwnerActs.Interrupt));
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
