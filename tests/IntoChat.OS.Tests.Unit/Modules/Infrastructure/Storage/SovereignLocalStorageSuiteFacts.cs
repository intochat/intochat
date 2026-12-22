using System.Text;
using DigitalBrain;
using DigitalBrain.Runtime.Orleans.Persistence;
using IntoChat.OS.Host.Custody;
using IntoChat.OS.Host.Persistence;
using IntoChat.OS.State;
using IntoChat.OS.Host.Storage;
using IntoChat.OS.Host.Strategies;
using IntoChat.OS.Modules.Infrastructure.Qdrant;
using IntoChat.OS.Modules.Infrastructure.Storage;
using IntoChat.OS.Modules.Postgres;
using IntoChat.OS.Modules.Postgres.Tables;
using IntoChat.OS.Modules.RelateDb;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace IntoChat.OS.Tests.Unit.Modules.Infrastructure.Storage;

public sealed class SovereignLocalStorageSuiteFacts : IDisposable
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;
    private readonly string _tempRoot = Path.Combine(Path.GetTempPath(), "ic-m1-storage-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        if (Directory.Exists(_tempRoot))
        {
            Directory.Delete(_tempRoot, recursive: true);
        }
    }

    private SovereignHome CreateDiskHome()
        => new(SovereignPersistenceMode.InstalledMainOs, _tempRoot, IsInMemory: false, MasterKeyCustodyKind.Tpm);

    private static ConfiguredMasterKeyCustody CreateTestCustody()
        => new([.. Enumerable.Range(1, 32).Select(static i => (byte)i)]);

    [Fact]
    public void SovereignLocalStorageSuite_RegistersAllZeroContainerPorts()
    {
        var services = new ServiceCollection();
        var suite = SovereignLocalStorageSuite.Embedded(CreateDiskHome());
        suite.Register(services);
        using var provider = services.BuildServiceProvider();

        Assert.Equal("SovereignLocal", suite.Name);
        Assert.False(suite.IsVolatile);
        _ = Assert.IsType<SqliteBrainStateStore>(provider.GetRequiredService<IBrainStateStore>());
        _ = Assert.IsType<SlabBrainVectorStore>(provider.GetRequiredService<IBrainVectorStore>());
        _ = Assert.IsType<SealedCasBlobStore>(provider.GetRequiredService<IBrainCasStore>());
        _ = Assert.IsType<SqliteBrainGraphStore>(provider.GetRequiredService<IBrainGraphStore>());
        _ = Assert.IsType<SqliteBrainPersistenceStore>(provider.GetRequiredService<IBrainPersistenceStore>());
        _ = Assert.IsType<SqliteTableStore>(provider.GetRequiredService<SqliteTableStore>());
        _ = Assert.IsType<StorageMigrationDetector>(provider.GetRequiredService<StorageMigrationDetector>());
    }

    [Fact]
    public async Task SqliteBrainPersistenceStore_PersistsNeuronsSynapsesAndMonotonicCursorsAcrossReopen()
    {
        var home = CreateDiskHome();
        var brain = new BrainId("owner");
        var neuronId = new NeuronId(brain, "motor", "m1");
        var synapseId = new SynapseId("plastic-1");
        var payload = Encoding.UTF8.GetBytes("{\"personalDelta\":0.25}");

        using (var store1 = new SqliteBrainPersistenceStore(home))
        {
            await store1.UpsertNeuronAsync(brain, new PersistedNeuronRecord(neuronId, 0.42f), Ct);
            await store1.UpsertSynapseAsync(brain, new PersistedSynapseRecord(synapseId, "WeightedSynapse", payload), Ct);
            await store1.CommitStreamCursorAsync("brain:owner", "sub-1", 10, Ct);
            await store1.CommitStreamCursorAsync("brain:owner", "sub-1", 4, Ct);
        }

        using var store2 = new SqliteBrainPersistenceStore(home);
        var neuron = Assert.Single(await store2.LoadNeuronsAsync(brain, Ct));
        Assert.Equal(neuronId, neuron.Id);
        Assert.Equal(0.42f, neuron.ThresholdOverride);
        var synapse = Assert.Single(await store2.LoadSynapsesAsync(brain, Ct));
        Assert.Equal(synapseId, synapse.Id);
        Assert.Equal(payload, synapse.SynapseUtf8);
        Assert.Equal(10L, await store2.GetStreamCursorAsync("brain:owner", "sub-1", Ct));
    }

    [Fact]
    public async Task SqliteBrainGraphStore_PersistsEdgesAndExecutesKHopAcrossReopen()
    {
        var home = CreateDiskHome();
        var brain = new BrainId("owner");
        using (var store1 = new SqliteBrainGraphStore(home))
        {
            await store1.UpsertGraphBatchAsync(
                brain,
                [new GraphNodeRecord("n1", ["Concept"], new Dictionary<string, object?> { ["name"] = "Alpha" })],
                [
                    new GraphEdgeRecord("n1", "n2", "LINKS", 0.9f, 100),
                    new GraphEdgeRecord("n2", "n3", "LINKS", 0.8f, 200),
                    new GraphEdgeRecord("n3", "n4", "LINKS", 0.7f, 300),
                ],
                Ct);
        }

        using var store2 = new SqliteBrainGraphStore(home);
        var working = await store2.LoadWorkingEdgesAsync(brain, 10, Ct);
        Assert.Equal(3, working.Count);

        var twoHop = await store2.TraverseKHopAsync(brain, "n1", maxHops: 2, maxRows: 10, Ct);
        Assert.Equal(2, twoHop.Count);
        Assert.DoesNotContain(twoHop, static e => e.ToNodeId == "n4");
    }

    [Fact]
    public async Task RelateDbBrainGraphStore_FallsBackToSqliteWhenUnavailableAndSealsCheckpoint()
    {
        var home = CreateDiskHome();
        var custody = CreateTestCustody();
        var brain = new BrainId("owner");
        using var sqlite = new SqliteBrainGraphStore(home);
        var store = new RelateDbBrainGraphStore(new UnavailableRelateGraphs(), sqlite, home, custody);

        await store.UpsertGraphBatchAsync(brain, [], [new GraphEdgeRecord("a", "b", "RELATES", 0.75f, 500)], Ct);
        var reloaded = await store.LoadWorkingEdgesAsync(brain, 5, Ct);
        Assert.Single(reloaded);

        await store.SealCheckpointIfConfiguredAsync(brain, Ct);
        Assert.True(File.Exists(home.BrainRelatePath("owner") + ".sealed"));
    }

    [Fact]
    public async Task SqliteTableStore_DefinesUpsertsPagesAndRejectsIncompatibleSchema()
    {
        using var store = new SqliteTableStore(CreateDiskHome());
        var placement = TablePlacement.BrainDatabase("owner");
        var def = new TableDefinition([new("id", "text"), new("count", "number"), new("active", "boolean")], ["id"]);
        await store.DefineAsync(placement, "items", def, Ct);

        Assert.True(await store.UpsertAsync(placement, "items", def, [new("id", "\"k1\"")], [new("count", "42"), new("active", "true")], Ct));
        var row = await store.ReadAsync(placement, "items", def, [new("id", "\"k1\"")], Ct);
        Assert.NotNull(row);
        Assert.Equal("42", row.Single(static v => v.Column == "count").Json);

        var page = await store.PageAsync(placement, "items", def, 0, 10, Ct);
        Assert.Single(page);

        var incompatible = new TableDefinition([new("id", "text"), new("count", "text")], ["id"]);
        _ = await Assert.ThrowsAsync<PostgresQueryException>(() => store.DefineAsync(placement, "items", incompatible, Ct));
    }

    [Fact]
    public async Task BrainSlabArenaV2_IndexesFts5QuantizesWarmTierAndRotatesWalWithoutRewritingBaseSlab()
    {
        var home = CreateDiskHome();
        var custody = CreateTestCustody();
        var brain = new BrainId("owner");
        var vectors = new SlabBrainVectorStore(home, custody, warmTierThreshold: 4);

        var batch = Enumerable.Range(0, 260)
            .Select(i => new VectorCompassEntry($"e{i}", "note", $"Title {i}", i == 258 ? "quantum orchard telemetry" : $"Body {i}", [1f, i * 0.001f, 0f, 0f], 1000 + i))
            .ToArray();
        await vectors.UpsertBatchAsync(brain, "episodic", batch, Ct);

        Assert.True(vectors.GetQuantizedEntryCount(brain) > 0);
        Assert.False(File.Exists(home.BrainVectorSlabPath("owner")));
        Assert.True(File.Exists(home.BrainVectorWalPath("owner") + ".000001"));

        var reloaded = new SlabBrainVectorStore(home, custody, warmTierThreshold: 4);
        var hits = await reloaded.SearchTopKAsync(brain, "episodic", new float[] { 1f, 0.258f, 0f, 0f }, "quantum orchard", null, 5, Ct);
        Assert.NotEmpty(hits);
        Assert.Contains(hits, static h => h.EntryId == "e258");
    }

    [Fact]
    public async Task StorageMigrationDetector_MigratesQdrantAzuriteAndRelateIdempotently()
    {
        var home = CreateDiskHome();
        var custody = CreateTestCustody();
        var brain = new BrainId("owner");
        var relatePath = home.BrainRelatePath("owner");
        _ = Directory.CreateDirectory(Path.GetDirectoryName(relatePath)!);
        await File.WriteAllBytesAsync(relatePath, Encoding.UTF8.GetBytes("legacy-relate-bytes"), Ct);

        var fakeQdrant = new FakeQdrantSource([new QdrantPoint(Guid.NewGuid(), [1f, 0f], new Dictionary<string, string> { ["entryId"] = "q1", ["title"] = "Migrated", ["text"] = "From Qdrant" })]);
        var fakeBlobs = new FakeBlobSource([new LegacyGrainStateBlob("platform", "neuron/owner/s1", "state", Encoding.UTF8.GetBytes("{\"ok\":true}"), "TestState")]);
        using var stateStore = new SqliteBrainStateStore(home, custody);
        var vectorStore = new SlabBrainVectorStore(home, custody);
        var detector = new StorageMigrationDetector(home, stateStore, vectorStore, fakeQdrant, custody, fakeBlobs);

        var report = detector.Detect(new ConfigurationBuilder().Build());
        Assert.True(report.HasLegacyQdrant && report.HasLegacyAzurite && report.HasUnsealedRelateFiles);

        var first = await detector.MigrateIdempotentlyAsync(brain, null, ["gi_zettels"], Ct);
        Assert.Equal(1, first.MigratedQdrantPoints);
        Assert.Equal(1, first.MigratedAzuriteBlobs);
        Assert.Equal(1, first.SealedRelateCheckpoints);

        var second = await detector.MigrateIdempotentlyAsync(brain, null, ["gi_zettels"], Ct);
        Assert.Equal(0, second.MigratedQdrantPoints);
        Assert.Equal(0, second.MigratedAzuriteBlobs);
        Assert.Equal(0, second.SealedRelateCheckpoints);
        Assert.NotNull(await stateStore.ReadRecordAsync(brain, "platform", "neuron/owner/s1", "state", Ct));
    }

    private sealed class UnavailableRelateGraphs : IRelateGraphs
    {
        public IRelateGraphStore For(BrainId brain) => new UnavailableRelateStore();
        private sealed class UnavailableRelateStore : IRelateGraphStore
        {
            public bool IsAvailable => false;
            public string UnavailableReason => "Native library unavailable in test.";
            public Task<RelateQueryResult> QueryAsync(string cypher, IReadOnlyDictionary<string, object?>? parameters = null, CancellationToken ct = default) => throw new NotSupportedException();
            public Task<RelateQueryResult> QueryBoundedAsync(string cypher, IReadOnlyDictionary<string, object?>? parameters, RelateQueryBounds bounds, CancellationToken ct = default) => throw new NotSupportedException();
            public Task<RelateQueryResult> UpsertNodeAsync(string label, string keyProperty, object keyValue, IReadOnlyDictionary<string, object?>? properties = null, CancellationToken ct = default) => throw new NotSupportedException();
            public Task<RelateQueryResult> UpsertRelationshipAsync(string fromLabel, string fromKeyProperty, object fromKeyValue, string relationshipType, string toLabel, string toKeyProperty, object toKeyValue, IReadOnlyDictionary<string, object?>? properties = null, CancellationToken ct = default) => throw new NotSupportedException();
            public Task<RelateGraphSnapshot> SnapshotAsync(int maxNodes = 250, int maxRelationships = 500, CancellationToken ct = default) => throw new NotSupportedException();
            public void Dispose() { }
        }
    }

    private sealed class FakeQdrantSource(QdrantPoint[] points) : IQdrant
    {
        public bool IsRemoteConfigured => true;
        public Task EnsureCollectionAsync(string collection, int vectorSize, CancellationToken ct = default) => Task.CompletedTask;
        public Task UpsertAsync(string collection, QdrantPoint[] p, CancellationToken ct = default) => Task.CompletedTask;
        public Task<QdrantHit[]> SearchAsync(string collection, float[] vector, QdrantFilter? filter = null, int limit = 10, CancellationToken ct = default) => Task.FromResult<QdrantHit[]>([]);
        public Task<QdrantPoint[]> ScrollAsync(string collection, int limit = 256, CancellationToken ct = default, QdrantFilter? filter = null) => Task.FromResult(points);
        public Task DeleteAsync(string collection, QdrantFilter filter, CancellationToken ct = default) => Task.CompletedTask;
    }

    private sealed class FakeBlobSource(LegacyGrainStateBlob[] blobs) : ILegacyBlobMigrationSource
    {
        public async IAsyncEnumerable<LegacyGrainStateBlob> StreamGrainBlobsAsync([System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken ct = default)
        {
            await Task.CompletedTask;
            foreach (var b in blobs) { yield return b; }
        }
    }
}
