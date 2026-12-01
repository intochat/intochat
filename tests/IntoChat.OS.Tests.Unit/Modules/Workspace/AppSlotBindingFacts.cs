using DigitalBrain;
using DigitalBrain.Access;
using DigitalBrain.Components;
using DigitalBrain.Confirmation;
using DigitalBrain.Testing;
using DigitalBrain.Units;
using IntoChat.OS.Host.Primitives;
using IntoChat.OS.Modules.Apps;
using Microsoft.Extensions.DependencyInjection;

namespace IntoChat.OS.Tests.Unit.Modules.Catalog;

public sealed class AppSlotBindingFacts
{
    private static readonly BrainId Brain = new("owner");

    private static AppManifest AgentManifest() => new(
        Title: "Treg",
        Description: "Monitors treg",
        Operations: [],
        Settings: [],
        Slots: [new AppSlot("treg", Connector: "mcp", Required: true)],
        Agent: new AppAgent("You help with treg.", Starters: ["List issues"], Tools: ["treg"]));

    private static TestOS CreateOs()
    {
        var services = new ServiceCollection();
        services.AddOptions<AppsOptions>();
        services.AddSingleton(TimeProvider.System);
        var os = TestOS.Local(o => o.Services = services.BuildServiceProvider());
        os.Register<AppNeuron>();
        os.Register<ConfirmationsNeuron>();
        return os;
    }

    private static IApp GetApp(TestOS os, string name)
        => os.Get<IApp>(new NeuronId(Brain, AppGrainType.Name, $"apps/{name}"));

    [Fact]
    public async Task PureDataAgentAppTransitionsDirectlyToLiveOnCreateWhilePlainAppStaysDraft()
    {
        await using var os = CreateOs();
        using var person = os.Edge.Enter(TestCallers.Stand(os.Edge.Person("owner", "owner", Brain), Standing.Owner));

        var agentSnap = await GetApp(os, "treg").Create(AgentManifest(), "");
        Assert.Equal(AppStatus.Live, agentSnap.Status);
        Assert.NotNull(agentSnap.Manifest.Agent);

        var plainSnap = await GetApp(os, "notes").Create(
            new AppManifest("Notes", "Plain app", [], [], []),
            "spec");
        Assert.Equal(AppStatus.Drafted, plainSnap.Status);
    }

    [Fact]
    public async Task DirectPersonBindSlotsImmediatelyPersistsCanonicalConnectionKey()
    {
        await using var os = CreateOs();
        using var person = os.Edge.Enter(TestCallers.Stand(os.Edge.Person("owner", "owner", Brain), Standing.Owner));

        var app = GetApp(os, "treg");
        await app.Create(AgentManifest(), "");

        const string canonicalKey = "owner/connection/mcp/treg-main";
        var outcome = await app.BindSlots(
            new Dictionary<string, string>(StringComparer.Ordinal) { ["treg"] = canonicalKey },
            TestContext.Current.CancellationToken);

        Assert.Equal(SlotBindingStatus.Ok, outcome.Status);
        Assert.NotNull(outcome.App);
        Assert.Equal(canonicalKey, outcome.App.Connections["treg"]);

        var read = await app.Read();
        Assert.Equal(canonicalKey, read.Connections["treg"]);
    }

    private static IInstalls Installs(TestOS os) => os.Get<IInstalls>(new NeuronId(Brain, "synapse.installs", "default"));

    [Fact]
    public async Task BindingIsRecordedInTheInstallsLedgerTheRuntimeResolvesSlotsFrom()
    {
        await using var os = CreateOs();
        using var person = os.Edge.Enter(TestCallers.Stand(os.Edge.Person("owner", "owner", Brain), Standing.Owner));
        var ct = TestContext.Current.CancellationToken;

        var app = GetApp(os, "treg");
        await app.Create(AgentManifest(), "");
        await app.BindSlots(new Dictionary<string, string>(StringComparer.Ordinal) { ["treg"] = "owner/connection/mcp/treg-main" }, ct);

        var record = await Installs(os).Describe("app.treg", ct);
        var binding = Assert.Single(record!.Typed ?? []);
        Assert.Equal("treg", binding.Slot);
        Assert.Equal(new BindingTarget.Connection("owner/connection/mcp/treg-main"), binding.Target);
        Assert.Equal("owner/connection/mcp/treg-main", (await app.Read()).Connections["treg"]);
    }

    [Fact]
    public async Task DeletedAppLeavesNoBindingsForAnAppRecreatedUnderItsName()
    {
        await using var os = CreateOs();
        using var person = os.Edge.Enter(TestCallers.Stand(os.Edge.Person("owner", "owner", Brain), Standing.Owner));
        var ct = TestContext.Current.CancellationToken;

        var app = GetApp(os, "treg");
        await app.Create(AgentManifest(), "");
        await app.BindSlots(new Dictionary<string, string>(StringComparer.Ordinal) { ["treg"] = "owner/connection/mcp/treg-old" }, ct);
        await app.Delete();

        var recreated = await app.Create(AgentManifest(), "");

        Assert.Empty(recreated.Connections);
        Assert.Empty((await Installs(os).Describe("app.treg", ct))?.Typed ?? []);
    }

    [Fact]
    public async Task ATakenNameDropsStaleConnectionsAndBindingKeepsTheAppsOtherTypedBindings()
    {
        await using var os = CreateOs();
        using var person = os.Edge.Enter(TestCallers.Stand(os.Edge.Person("owner", "owner", Brain), Standing.Owner));
        var ct = TestContext.Current.CancellationToken;
        var offered = new Binding("customers", new BindingTarget.Offered(new BrainId("friend"), new NeuronId(new BrainId("friend"), "postgres.table", "customers")));
        // A record left by an app deleted before Delete cleared its bindings, plus a binding the app's own screen wrote.
        await Installs(os).BindComponent(new ComponentId("app.treg"), [new Binding("treg", new BindingTarget.Connection("owner/connection/mcp/stale")), offered], ct);

        var app = GetApp(os, "treg");
        var created = await app.Create(AgentManifest(), "");
        Assert.Empty(created.Connections);
        Assert.Equal([offered], (await Installs(os).Describe("app.treg", ct))!.Typed ?? []);

        await app.BindSlots(new Dictionary<string, string>(StringComparer.Ordinal) { ["treg"] = "owner/connection/mcp/treg-main" }, ct);

        var typed = (await Installs(os).Describe("app.treg", ct))!.Typed ?? [];
        Assert.Equal(2, typed.Length);
        Assert.Contains(offered, typed);
        Assert.Contains(new Binding("treg", new BindingTarget.Connection("owner/connection/mcp/treg-main")), typed);
    }

    [Fact]
    public async Task ALegacyRecordsConnectionsAreImportedOnceBesideTheAppsOtherTypedBindings()
    {
        await using var os = CreateOs();
        using var person = os.Edge.Enter(TestCallers.Stand(os.Edge.Person("owner", "owner", Brain), Standing.Owner));
        var ct = TestContext.Current.CancellationToken;
        var offered = new Binding("customers", new BindingTarget.Offered(new BrainId("friend"), new NeuronId(new BrainId("friend"), "postgres.table", "customers")));
        await Installs(os).BindComponent(new ComponentId("app.treg"), [offered], ct);
        var legacy = new AppState
        {
            Manifest = AgentManifest(),
            Version = "0.1.0",
            Status = AppStatus.Live,
            BrainScopeId = Brain.Value,
            ConnectionEntries = [new StringEntry("treg", "treg-main")],
        };
        os.SeedStoredState(
            new NeuronId(Brain, AppGrainType.Name, "apps/treg"),
            System.Text.Json.JsonSerializer.Serialize(legacy, DigitalBrain.Invocation.RuntimeProtocol.OptionsFor(typeof(AppState))));

        var read = await GetApp(os, "treg").Read();

        Assert.Equal("owner/connection/mcp/treg-main", read.Connections["treg"]);
        var typed = (await Installs(os).Describe("app.treg", ct))!.Typed ?? [];
        Assert.Equal(2, typed.Length);
        Assert.Contains(offered, typed);
    }

    [Fact]
    public async Task NonPersonBindSlotsRequiresHumanConfirmationAndBindsUponHumanApproval()
    {
        await using var os = CreateOs();
        var app = GetApp(os, "treg");
        using (os.Edge.Enter(TestCallers.Stand(os.Edge.Person("owner", "owner", Brain), Standing.Owner)))
        {
            await app.Create(AgentManifest(), "");
        }

        const string canonicalKey = "owner/connection/mcp/treg-prod";
        SlotBindingOutcome outcome;
        using (os.Edge.Enter(os.Edge.App("owner/apps/ino", new Actor.Person("owner", "owner"), Brain)))
        {
            outcome = await app.BindSlots(
                new Dictionary<string, string>(StringComparer.Ordinal) { ["treg"] = canonicalKey },
                TestContext.Current.CancellationToken);
        }

        Assert.Equal(SlotBindingStatus.PendingConfirmation, outcome.Status);
        Assert.False(string.IsNullOrWhiteSpace(outcome.ConfirmationId));

        // Slot must NOT be bound before human approval.
        using (os.Edge.Enter(TestCallers.Stand(os.Edge.Person("owner", "owner", Brain), Standing.Owner)))
        {
            var before = await app.Read();
            Assert.False(before.Connections.ContainsKey("treg"));

            var inbox = os.Get<IConfirmationInbox>(IConfirmationRequests.Of(Brain));
            await inbox.Resolve(outcome.ConfirmationId!, approve: true);
            await os.Idle();

            var after = await app.Read();
            Assert.Equal(canonicalKey, after.Connections["treg"]);
        }
    }

    [Fact]
    public async Task NonPersonBindSlotsDeniedLeavesSlotUnbound()
    {
        await using var os = CreateOs();
        var app = GetApp(os, "treg");
        using (os.Edge.Enter(TestCallers.Stand(os.Edge.Person("owner", "owner", Brain), Standing.Owner)))
        {
            await app.Create(AgentManifest(), "");
        }

        SlotBindingOutcome outcome;
        using (os.Edge.Enter(os.Edge.App("owner/apps/ino", new Actor.Person("owner", "owner"), Brain)))
        {
            outcome = await app.BindSlots(
                new Dictionary<string, string>(StringComparer.Ordinal) { ["treg"] = "owner/connection/mcp/treg-prod" },
                TestContext.Current.CancellationToken);
        }

        Assert.Equal(SlotBindingStatus.PendingConfirmation, outcome.Status);

        using (os.Edge.Enter(TestCallers.Stand(os.Edge.Person("owner", "owner", Brain), Standing.Owner)))
        {
            var inbox = os.Get<IConfirmationInbox>(IConfirmationRequests.Of(Brain));
            await inbox.Resolve(outcome.ConfirmationId!, approve: false);
            await os.Idle();

            var after = await app.Read();
            Assert.False(after.Connections.ContainsKey("treg"));
        }
    }

    [Fact]
    public async Task NonPersonConfigureCannotModifyConnections()
    {
        await using var os = CreateOs();
        var app = GetApp(os, "treg");
        using (os.Edge.Enter(TestCallers.Stand(os.Edge.Person("owner", "owner", Brain), Standing.Owner)))
        {
            await app.Create(AgentManifest(), "");
        }

        using (os.Edge.Enter(os.Edge.App("owner/apps/ino", new Actor.Person("owner", "owner"), Brain)))
        {
            await Assert.ThrowsAsync<UnauthorizedAccessException>(() => app.Configure(
                new Dictionary<string, string>(),
                new Dictionary<string, string> { ["treg"] = "owner/connection/mcp/treg-prod" }));
        }
    }

    // Owner ruling (item 906): rebinding an app's connections is the brain's owner's act, in person. A member the brain was shared
    // with, a delegated person, an agent acting for the owner and another brain's person cannot change them directly (Configure
    // refuses; BindSlots only asks the owner); the owner in person binds at once.
    [Fact]
    public async Task OnlyTheOwnerInPersonRebindsAnAppsConnections()
    {
        await using var os = CreateOs();
        var app = GetApp(os, "treg");
        var owner = TestCallers.Stand(os.Edge.Person("owner", "owner", Brain), Standing.Owner);
        using (os.Edge.Enter(owner)) { await app.Create(AgentManifest(), ""); }

        const string key = "owner/connection/mcp/treg-prod";
        Caller[] notTheOwner =
        [
            TestCallers.Stand(os.Edge.Person("bob", "bob", Brain), Standing.Member),
            TestCallers.With(os.Edge.Person("owner", "owner", Brain), Standing.Owner, Agency.Delegated.Undeclared("flow")),
            os.Edge.Agent(new Actor.Person("owner", "owner"), Brain),
            TestCallers.Stand(os.Edge.Person("owner", "owner", new BrainId("elsewhere")), Standing.Owner),
            os.Edge.VerifiedRemotePerson("owner", "owner", Brain),
        ];
        foreach (var caller in notTheOwner)
        {
            using (os.Edge.Enter(caller))
            {
                await Assert.ThrowsAsync<UnauthorizedAccessException>(() => app.Configure(
                    new Dictionary<string, string>(),
                    new Dictionary<string, string> { ["treg"] = key }));
                var asked = await Record.ExceptionAsync(async () =>
                    Assert.NotEqual(SlotBindingStatus.Ok, (await app.BindSlots(
                        new Dictionary<string, string>(StringComparer.Ordinal) { ["treg"] = key },
                        TestContext.Current.CancellationToken)).Status));
                Assert.True(asked is null or UnauthorizedAccessException);
            }
            using (os.Edge.Enter(owner)) { Assert.False((await app.Read()).Connections.ContainsKey("treg")); }
        }

        using (os.Edge.Enter(owner))
        {
            var bound = await app.BindSlots(new Dictionary<string, string>(StringComparer.Ordinal) { ["treg"] = key }, TestContext.Current.CancellationToken);
            Assert.Equal(SlotBindingStatus.Ok, bound.Status);
            Assert.Equal(key, (await app.Read()).Connections["treg"]);
        }
    }

    // #698 delta review B-1: an app in an @-scope (system) brain reads that brain as its own id, never re-parsed (which throws):
    // its owner in person creates and deletes it (the app-principal checks run on both); a member's connection change is refused
    // with an authority error, not a parse error.
    [Fact]
    public async Task AnAtScopeBrainsOwnerKeepsItsAppAndAMemberCannotRebindIt()
    {
        await using var os = CreateOs();
        var ops = BrainId.System("ops");
        var app = os.Get<IApp>(new NeuronId(ops, AppGrainType.Name, "apps/treg"));
        var owner = TestCallers.Stand(os.Edge.Person("owner", "owner", ops), Standing.Owner);
        var member = TestCallers.Stand(os.Edge.Person("bob", "bob", ops), Standing.Member);
        const string key = "@ops/connection/mcp/treg-prod";

        using (os.Edge.Enter(owner)) { await app.Create(AgentManifest(), ""); }
        using (os.Edge.Enter(member))
        {
            await Assert.ThrowsAsync<UnauthorizedAccessException>(() => app.Configure(
                new Dictionary<string, string>(),
                new Dictionary<string, string> { ["treg"] = key }));
        }
        using (os.Edge.Enter(owner)) { await app.Delete(); }
    }

    [Fact]
    public async Task ShortIdCanonicalizesForConnectorSlotAndRefusesInvalidOrUnresolvedCapabilityKeys()
    {
        await using var os = CreateOs();
        using var person = os.Edge.Enter(TestCallers.Stand(os.Edge.Person("owner", "owner", Brain), Standing.Owner));
        var ct = TestContext.Current.CancellationToken;

        var app = GetApp(os, "treg");
        await app.Create(
            new AppManifest(
                Title: "Treg",
                Description: "Monitors treg",
                Operations: [],
                Settings: [],
                Slots:
                [
                    new AppSlot("treg", Connector: "mcp", Required: true),
                    new AppSlot("files", Capability: "storage@1", Required: false),
                ],
                Agent: new AppAgent("You help with treg.", Tools: ["treg"])),
            "");

        // Short id for explicit connector slot canonicalizes to owner/connection/mcp/<id>.
        var shortConnector = await app.BindSlots(new Dictionary<string, string>(StringComparer.Ordinal) { ["treg"] = "treg-short" }, ct);
        Assert.Equal(SlotBindingStatus.Ok, shortConnector.Status);
        Assert.Equal("owner/connection/mcp/treg-short", shortConnector.App!.Connections["treg"]);

        // Short id for capability slot without catalog match is refused.
        var unresolvedCap = await app.BindSlots(new Dictionary<string, string>(StringComparer.Ordinal) { ["files"] = "not-a-canonical-key" }, ct);
        Assert.Equal(SlotBindingStatus.Refused, unresolvedCap.Status);

        // Wrong brain canonical key is refused.
        var wrongBrain = await app.BindSlots(new Dictionary<string, string>(StringComparer.Ordinal) { ["treg"] = "other/connection/mcp/treg-short" }, ct);
        Assert.Equal(SlotBindingStatus.Refused, wrongBrain.Status);

        // Wrong connector canonical key is refused.
        var wrongConnector = await app.BindSlots(new Dictionary<string, string>(StringComparer.Ordinal) { ["treg"] = "owner/connection/github/repo" }, ct);
        Assert.Equal(SlotBindingStatus.Refused, wrongConnector.Status);
    }
}
