using DigitalBrain;
using DigitalBrain.Testing;
using IntoChat.OS.Modules.AI;
using IntoChat.OS.Modules.AI.Memory;
using Microsoft.Extensions.DependencyInjection;

namespace IntoChat.OS.Tests.Unit.Modules.AI;

// A memory scope used to keep its facts and entity links in its own state and copy them into its knowledge store. The store is now
// their one home. A scope stored by the earlier version is imported into its store once when it activates, adding only what the store
// lacks, and keeps its old members: nothing is wiped. The JSON is that stored shape, as the runtime wrote it.
public sealed class MemoryGraphImportFacts
{
    private static readonly BrainId Brain = new("graph-import");
    private const string DeployFact = "0a1b2c3d4e5f60718293a4b5c6d7e8f9";
    private const string LedgerFact = "1a1b2c3d4e5f60718293a4b5c6d7e8f9";
    private const string OwnerNote = "4c4b2c3d4e5f60718293a4b5c6d7e8f9";

    private static TestOS Os()
    {
        var services = new ServiceCollection()
            .AddSingleton<IMemoryEmbedder>(new HybridMemoryEmbedder())
            .BuildServiceProvider();
        return TestOS.Local(options => options.Services = services).Register(typeof(AIModule).Assembly);
    }

    private static NeuronId MemoryId(string scope) => new(Brain, "ai.memory", scope);

    private static IKnowledgeStore Store(TestOS os, string key) => os.Get<IKnowledgeStore>(new NeuronId(Brain, "ai.knowledge-store", key));

    private static string Stored(bool synced) => $$"""
        {"revision":7,"episodes":[],
         "facts":[
           {"id":"{{DeployFact}}","subject":"deploy","text":"Deploys go out on Tuesdays.","importance":7,"recordedAt":"2026-10-01T09:00:00+00:00"},
           {"id":"{{LedgerFact}}","subject":"ledger-db","text":"ledger-db requires TLS client certificates.","importance":8,"recordedAt":"2026-10-02T09:00:00+00:00"}],
         "synced":{{(synced ? "true" : "false")}},
         "notes":[
           {"id":"{{OwnerNote}}","kind":"preference","scope":"owner","trust":1,"subject":"tone","body":"Answer briefly.","importance":9,"recordedAt":"2026-10-03T09:00:00+00:00"}],
         "edges":[
           {"sourceEntity":"invoice-worker","targetEntity":"billing-pipeline","relation":"feeds","weight":1.0},
           {"sourceEntity":"billing-pipeline","targetEntity":"ledger-db","relation":"writes_to","weight":1.0}]}
        """;

    [Fact]
    public async Task AScopeStoredBeforeTheStoreOwnedItsFactsIsImportedOnceAndRecalledThroughTheStore()
    {
        await using var os = Os();
        var id = MemoryId("memory/bots/alpha");
        os.SeedStoredState(id, Stored(synced: false));
        using var person = os.Edge.Enter(os.Edge.Person("owner", "owner", Brain));
        var memory = os.Get<IMemory>(id);
        var store = Store(os, "memory/bots/alpha");
        var ct = TestContext.Current.CancellationToken;

        var read = await memory.Read();

        Assert.Equal(8, read.Revision);
        Assert.Equal([DeployFact, LedgerFact], read.Facts.Select(static f => f.Id));
        var deploy = read.Facts[0];
        Assert.Equal(("deploy", "Deploys go out on Tuesdays.", 7), (deploy.Subject, deploy.Text, deploy.Importance));
        Assert.Equal(DateTimeOffset.Parse("2026-10-01T09:00:00+00:00", System.Globalization.CultureInfo.InvariantCulture), deploy.RecordedAt);
        Assert.Contains(read.Edges, static e => e is { SourceEntity: "invoice-worker", TargetEntity: "billing-pipeline", Relation: "feeds" });
        Assert.Contains(read.Edges, static e => e is { SourceEntity: "billing-pipeline", TargetEntity: "ledger-db", Relation: "writes_to" });
        Assert.Equal(OwnerNote, Assert.Single(read.Notes).Id);
        Assert.Null(await store.GetAsync(OwnerNote, ct));
        Assert.Equal("entity", (await store.GetAsync("billing-pipeline", ct))?.Type);

        Assert.Equal(DeployFact, (await memory.Recall("when do deploys go out", 3))[0].Id);
        // Two imported relations away from what the query names, the entity is reached by the store's graph recall.
        Assert.Contains(await memory.Recall("Why did invoice-worker fail?", 8), static hit => hit.Text.Contains("ledger-db", StringComparison.Ordinal));
        Assert.Contains((await memory.RecallPack("anything")).OwnerRules, static rule => rule.Id == OwnerNote);

        // Once: a later activation imports nothing, and a fact deleted from the store since does not come back.
        await store.DeleteNodeAsync(DeployFact, ct);
        await os.Deactivate(id);
        var again = await memory.Read();
        Assert.Equal(8, again.Revision);
        Assert.Equal([LedgerFact], again.Facts.Select(static f => f.Id));
    }

    [Fact]
    public async Task ASyncedScopeStillGetsTheFactsItsStoreNoLongerHolds()
    {
        await using var os = Os();
        var id = MemoryId("memory/bots/beta");
        // The earlier store held at most 1024 nodes, so a synced scope's store may have lost facts the scope itself still kept.
        os.SeedStoredState(id, Stored(synced: true));
        using var person = os.Edge.Enter(os.Edge.Person("owner", "owner", Brain));

        var read = await os.Get<IMemory>(id).Read();

        Assert.Equal([DeployFact, LedgerFact], read.Facts.Select(static f => f.Id));
        Assert.NotNull(await Store(os, "memory/bots/beta").GetAsync(LedgerFact, TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task TheImportKeepsWhatTheStoreAlreadyHolds()
    {
        await using var os = Os();
        var id = MemoryId("memory/bots/gamma");
        os.SeedStoredState(id, Stored(synced: true));
        using var person = os.Edge.Enter(os.Edge.Person("owner", "owner", Brain));
        var store = Store(os, "memory/bots/gamma");
        var ct = TestContext.Current.CancellationToken;
        await store.RecordNodeAsync(new KnowledgeNode(DeployFact, "deploy: Deploys go out on Wednesdays now.", "fact", new Dictionary<string, string> { ["subject"] = "deploy" }, Importance: 9), ct);

        var read = await os.Get<IMemory>(id).Read();

        Assert.Equal("Deploys go out on Wednesdays now.", read.Facts.Single(static f => f.Id == DeployFact).Text);
        Assert.Equal(9, read.Facts.Single(static f => f.Id == DeployFact).Importance);
    }

    [Fact]
    public async Task ACopyOfANoteTheEarlierVersionPutInTheStoreIsNeitherAFactNorASecondHit()
    {
        await using var os = Os();
        var id = MemoryId("memory/bots/delta");
        os.SeedStoredState(id, Stored(synced: true));
        using var person = os.Edge.Enter(os.Edge.Person("owner", "owner", Brain));
        var store = Store(os, "memory/bots/delta");
        var ct = TestContext.Current.CancellationToken;
        Dictionary<string, string> copied = new() { ["subject"] = "tone", ["scope"] = "owner", ["trust"] = "Owner" };
        await store.RecordNodeAsync(new KnowledgeNode(OwnerNote, "[owner] tone: Answer briefly.", "fact", copied, Importance: 9), ct);
        await store.RecordNodeAsync(new KnowledgeNode("superseded", "[owner] tone: Answer at length.", "fact", copied, Importance: 9), ct);
        var memory = os.Get<IMemory>(id);

        var hits = await memory.Recall("tone answer", 8);

        Assert.Single(hits, static hit => hit.Id == OwnerNote);
        Assert.DoesNotContain(hits, static hit => hit.Id == "superseded");
        Assert.DoesNotContain((await memory.Read()).Facts, static f => f.Id is OwnerNote or "superseded");
    }

    [Fact]
    public async Task AFactAndALinkWrittenNowLiveOnlyInTheStore()
    {
        await using var os = Os();
        var id = MemoryId("memory/bots/epsilon");
        using var person = os.Edge.Enter(os.Edge.Person("owner", "owner", Brain));
        var memory = os.Get<IMemory>(id);
        var store = Store(os, "memory/bots/epsilon");
        var ct = TestContext.Current.CancellationToken;
        var before = (await memory.Read()).Revision;

        var fact = await memory.RememberFact("deploy", "Deploys go out on Tuesdays.", 7);
        await memory.LinkEntities("service:checkout", "reads_from", "db:orders");

        Assert.Equal(before + 2, (await memory.Read()).Revision);
        Assert.Equal("deploy: Deploys go out on Tuesdays.", (await store.GetAsync(fact.Id, ct))?.Label);
        Assert.Single(await store.QueryEdgesAsync("service:checkout", EdgeDirection.Outgoing, ct));
        var read = await memory.Read();
        Assert.Equal(fact, Assert.Single(read.Facts));
        Assert.Single(read.Edges);
    }
}
