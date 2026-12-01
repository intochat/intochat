using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using System.Text.Json;
using DigitalBrain;
using DigitalBrain.Capabilities.Http;
using DigitalBrain.Testing;
using DigitalBrain.Units;

namespace IntoChat.OS.Modules.Apps.Tests.Unit.Authoring;

// A unit build is stored as PE bytes and binds to contract assemblies by name. StoredBuild/btcalert.build.json is such a build:
// apps/btcalert/BtcAlert.cs compiled by SynapseCompiler(ReferenceSet.FromDefaultContext()) at commit 0aca5ca4a, when unit authoring
// was still part of the catalog assembly. The file holds the image (assembly and symbols), its hash and the source it was
// compiled from. It is never recompiled here: these facts say that what a brain stored before the authoring module left the
// catalog still loads, passes the deploy gate and runs after it. Do not regenerate the file; a new build proves nothing about old ones.
public sealed class StoredUnitBuildFacts
{
    private static readonly BrainId Owner = new("owner");

    // Compiled at 0aca5ca4a against IntoChat.OS.Modules.Catalog.Contracts (before #464).
    private const string PreMerge = "btcalert.build.json";

    // The same source compiled at 98de34fd1 against IntoChat.OS.Contracts, before that assembly split into one Contracts
    // assembly per context (#642 stage 2): it binds to IntoChat.OS.Contracts, which now forwards every type it names.
    private const string PreSplit = "btcalert.contracts.build.json";

    // btcalert with one more helper, compiled on master (fbd5488b3), before the contracts split: its alert body names an AI
    // contract (ModelRole) and a Plugins contract (ToolDescriptor) through IntoChat.OS.Contracts. Master's load gate refuses it,
    // because a unit may name a contract only as a [Capability] slot interface, and the one such contract is the Workspace
    // context's INotifications (TheOnlyContractAUnitCanNameIsTheNotificationsSlot). So no stored build can name an AI or
    // Plugins contract; the PreMerge and PreSplit builds above cover every contract type a stored build can name.
    private const string MasterProbe = "btcalert.master.build.json";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private sealed record Stored(string SourceKey, string Hash, string AssemblyName, byte[] Assembly, byte[] Symbols, string Source);

    // The first scenario of apps/btcalert as it was when the build was stored: the price falls under the threshold on the first tick.
    private const string ScenarioJson = """
        {
          "name": "alerts-once-on-threshold-drop",
          "given": {
            "http": { "market": { "api.coinbase.com": { "data": { "amount": "84250.00", "currency": "USD" } } } },
            "notifications": { "notify": { "*": { "id": "notif-1", "deduplicated": false } } }
          },
          "when": ["tick 1m"],
          "then": ["signal btcalert.pricedropped", "state btcalert Armed = false", "state btcalert AlertsSent = 1"]
        }
        """;

    private static Stored Read(string file = PreMerge)
    {
        var path = Path.Combine(AppContext.BaseDirectory, "StoredBuild", file);
        return JsonSerializer.Deserialize<Stored>(File.ReadAllText(path), JsonSerializerOptions.Web)!;
    }

    private static BuildImage Image(Stored stored)
        => new(new BuildRef(stored.SourceKey, stored.Hash), stored.AssemblyName, stored.Assembly, stored.Symbols);

    [Theory]
    [InlineData(PreMerge, "IntoChat.OS.Modules.Catalog.Contracts")]
    [InlineData(PreSplit, "IntoChat.OS.Contracts")]
    [InlineData(MasterProbe, "IntoChat.OS.Contracts")]
    public void TheStoredBuildBindsToTheCatalogContractsByAssemblyNameAndToNoImplementation(string file, string contracts)
    {
        var stored = Read(file);
        using var pe = new PEReader(new MemoryStream(stored.Assembly, writable: false));
        var metadata = pe.GetMetadataReader();
        var references = metadata.AssemblyReferences.Select(handle => metadata.GetString(metadata.GetAssemblyReference(handle).Name)).ToArray();

        Assert.Contains(contracts, references);
        Assert.DoesNotContain("IntoChat.OS.Modules.Catalog", references);
        Assert.DoesNotContain("IntoChat.OS.Modules.Authoring", references);
        // The contract the build names now lives in the Workspace context's Contracts assembly and resolves via DigitalBrain.ReplacesAssembly.
        Assert.Equal("IntoChat.OS.Modules.Workspace.Contracts", typeof(Notifications.INotifications).Assembly.GetName().Name);
        Assert.Equal("IntoChat.OS.Modules.Apps.Notifications.INotifications", typeof(Notifications.INotifications).FullName);
    }

    [Theory]
    [InlineData(PreMerge)]
    [InlineData(PreSplit)]
    public async Task TheStoredBuildLoadsDeploysWithoutACompileAndReactsToATick(string file)
    {
        var stored = Read(file);
        var notifications = new CountingNotifications();
        string[] slots = ["market", "notify"];

        await using var os = TestOS.Local();
        using var person = os.Edge.Enter(os.Edge.Person(Owner.Value, Owner.Value, Owner));
        os.With<IHttpRead>("market", new FixedPrice());
        os.With<Notifications.INotifications>("notify", notifications);
        os.Confirmations.ApproveAll();

        // Load: the loader checks the image against the allowed references before it loads it, then scans its synapses.
        var image = Image(stored);
        string[] aliases;
        Dictionary<string, string> needs;
        using (var handle = os.Loader.Acquire(image))
        {
            aliases = [.. handle.Catalog.States.Keys];
            needs = aliases.ToDictionary(alias => alias, alias => handle.Catalog.NeedsOf(alias).Hash(), StringComparer.Ordinal);
        }
        Assert.Equal(["btcalert"], aliases);

        // Deploy: the stored build goes to the deployment neuron as the deployer hands it over, with no compiler in between.
        var build = new StoredBuild(image, new Dictionary<string, string>(StringComparer.Ordinal) { ["BtcAlert.cs"] = stored.Source }, null, aliases, needs);
        var bindings = aliases.ToDictionary(
            alias => alias,
            alias => (IReadOnlyDictionary<string, string>)slots.ToDictionary(slot => slot, slot => slot, StringComparer.Ordinal),
            StringComparer.Ordinal);
        var outcome = await os.Get<IUnitDeployment>(new NeuronId(Owner, "synapse.deployment", stored.SourceKey)).Propose(build, bindings, Ct);
        await os.Idle();
        Assert.Equal(DeployStatus.Deployed, outcome.Status);
        Assert.DoesNotContain(outcome.Installs.Values, install => install.Status is InstallStatus.Refused or InstallStatus.Denied);

        // Run: one minute on, the unit read the price through its http slot, sent one alert through the catalog's notifications
        // contract and disarmed itself.
        os.Clock.Advance(TimeSpan.FromMinutes(1));
        await os.Idle();
        var state = await os.Get<IStateReader>(new NeuronId(Owner, "btcalert", "default")).Read("btcalert");
        Assert.Equal(JsonValueKind.Object, state.ValueKind);
        Assert.False(Property(state, "Armed").GetBoolean());
        Assert.Equal(1, Property(state, "AlertsSent").GetInt32());
        Assert.Equal(1, notifications.Sent);
        Assert.Empty(os.Failures);
    }

    // The split changes nothing about what a unit may name: the master build that names AI and Plugins contracts is refused at
    // the load gate now exactly as master refused it.
    [Fact]
    public async Task ABuildNamingAiAndPluginsContractsIsRefusedAsOnMaster()
    {
        var stored = Read(MasterProbe);
        await using var os = TestOS.Local();

        var refused = Assert.Throws<UnitRefusedException>(() => { using var handle = os.Loader.Acquire(Image(stored)); });

        Assert.Equal($"Build 'btcalert' ({stored.Hash}) was refused: 'IntoChat.OS.Modules.AI.Models.ModelRole' is not allowed.", refused.Message);
    }

    // A unit names a contract only as a [Capability] slot interface; INotifications is the one such contract in the context
    // assemblies. A new capability contract needs a stored-build fixture of its own, which this fact asks for.
    [Fact]
    public void TheOnlyContractAUnitCanNameIsTheNotificationsSlot()
    {
        string[] contracts = ["IntoChat.OS.Contracts", "IntoChat.OS.Modules.AI.Contracts", "IntoChat.OS.Modules.Workspace.Contracts", "IntoChat.OS.Modules.Roslyn.Contracts", "IntoChat.OS.Modules.Plugins.Contracts", "IntoChat.OS.Modules.Identity.Contracts"];
        var capabilities = contracts.Select(System.Reflection.Assembly.Load)
            .SelectMany(assembly => assembly.GetExportedTypes())
            .Where(type => type.IsInterface && type.IsDefined(typeof(DigitalBrain.CapabilityAttribute), inherit: false))
            .Select(type => type.FullName)
            .ToArray();

        Assert.Equal([typeof(Notifications.INotifications).FullName], capabilities);
    }
    [Fact]
    public async Task TheSourceOfTheStoredBuildPassesTheDeployGateOfTheAuthoringModule()
    {
        var stored = Read();
        var scenario = JsonSerializer.Deserialize<Scenario>(ScenarioJson, JsonSerializerOptions.Web)!;
        var files = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["BtcAlert.cs"] = stored.Source,
            [UnitFiles.Scenarios] = JsonSerializer.Serialize(new[] { scenario }, JsonSerializerOptions.Web),
        };
        IUnitVerifier verifier = new UnitVerifier();
        Assert.Equal("IntoChat.OS.Modules.Workspace", verifier.GetType().Assembly.GetName().Name);

        var check = await verifier.Verify(stored.SourceKey, files, [scenario], Ct);
        Assert.True(check.Passed, string.Join("\n", check.Diagnostics.Select(d => $"{d.File}({d.Line}) {d.Id}: {d.Message}").Concat(check.Failures)));

        var transcript = await verifier.Transcript(stored.SourceKey, files, null, Ct);
        Assert.Contains("✓ alerts-once-on-threshold-drop", transcript, StringComparison.Ordinal);
        Assert.Contains("btcalert.pricedropped by ", transcript, StringComparison.Ordinal);
    }

    private sealed class FixedPrice : IHttpRead
    {
        private const string Body = """{"data":{"amount":"84250.00","currency":"USD"}}""";

        public Task<JsonElement> GetJson(string url, CancellationToken ct) => Task.FromResult(JsonElement.Parse(Body));

        public Task<string> GetText(string url, CancellationToken ct) => Task.FromResult(Body);
    }

    private sealed class CountingNotifications : Notifications.INotifications
    {
        private int _sent;

        public int Sent => _sent;


        public Task<JsonElement> Notify(string title, string body, string priority, CancellationToken ct)
        {
            Interlocked.Increment(ref _sent);
            return Task.FromResult(JsonElement.Parse("""{"id":"notif-1","deduplicated":false}"""));
        }
    }

    private static JsonElement Property(JsonElement record, string name)
        => record.EnumerateObject().First(property => string.Equals(property.Name, name, StringComparison.OrdinalIgnoreCase)).Value;
}
