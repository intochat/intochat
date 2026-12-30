using IntoChat.Sdk.Data;
using IntoChat.Testing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Orleans;
using Orleans.Storage;
using RelateDb.Software.Relate.Contracts;
using RelateDb.Software.Relate.Internal;
using Reqnroll;
using Xunit;

namespace RelateDb.Software.Relate.Specs;

[Binding]
public sealed class GraphDurabilityAndStorageBackupSteps : IAsyncDisposable
{
    private string? _tempDir;
    private BrainId _brain = new("alice");
    private SoftwareTestHarness<RelateSoftware>? _harness;
    private long _expectedMutationCount;
    private PostgresGraphFallbackStore? _fallbackStore;
    private string[]? _expandedNeighbors;

    [Given(@"RelateNativeStore opens a fresh \.rl database for brain ""(.*)""")]
    public async Task GivenRelateNativeStoreOpens(string brain)
    {
        _brain = new BrainId(brain);
        _tempDir = Path.Combine(Path.GetTempPath(), "intochat-relate-bdd-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(_tempDir);
        _expectedMutationCount = 0;

        var storageDir = _tempDir;
        _harness = await SoftwareTestHarness<RelateSoftware>.StartAsync(
            SoftwareRuntimeMode.OrleansTestCluster,
            defaultBrain: brain,
            configureFakes: services =>
            {
                services.PostConfigure<RelateOptions>(options =>
                {
                    options.StorageDirectory = storageDir;
                    options.Backend = RelateOptions.BackendRelateRl;
                });
            });
    }

    [When(@"(\d+) nodes and (\d+) relationships are upserted into RelateNativeStore")]
    public async Task WhenNodesAndRelationshipsAreUpserted(int nodeCount, int relCount)
    {
        Assert.NotNull(_harness);
        var graph = _harness!.Get<IGraphDatabase>("default", _brain.Value);

        // Use Cypher UNWIND for fast batched creation of 1000 nodes + 2500 relationships through RelateGraph -> Ambystech.Relate .rl
        _ = await graph.MutateAsync(
            $"UNWIND range(1, {nodeCount}) AS i CREATE (:Entity {{ __id: 'Entity:' + toString(i), __label: 'Entity', __props: '{{}}', id: toString(i) }})",
            null);
        _expectedMutationCount++;

        // Create 2500 relationships across the 1000 nodes (2.5 edges per node)
        var edgesPerBatch = 500;
        var created = 0;
        var offset = 1;
        while (created < relCount)
        {
            var batch = Math.Min(edgesPerBatch, relCount - created);
            _ = await graph.MutateAsync(
                $"UNWIND range(1, {batch}) AS i MATCH (a:Entity {{ __id: 'Entity:' + toString(((i + {offset}) % {nodeCount}) + 1) }}), (b:Entity {{ __id: 'Entity:' + toString(((i + {offset} + 7) % {nodeCount}) + 1) }}) CREATE (a)-[:LINKS {{ __id: 'e:' + toString(i + {created}) }}]->(b)",
                null);
            _expectedMutationCount++;
            created += batch;
            offset += 13;
        }

        await graph.FlushCheckpointAsync();
    }

    [Then(@"Orleans RelateGraphHeaderState payload stays under (\d+) bytes")]
    public async Task ThenHeaderStateUnderLimit(int maxBytes)
    {
        Assert.NotNull(_harness);

        var grainStorage = _harness!.Services.GetRequiredKeyedService<IGrainStorage>(BrainStorage.Store);
        var grainSerializer = _harness.Services.GetRequiredService<IGrainStorageSerializer>();
        var graph = _harness.Get<IGraphDatabase>("default", _brain.Value);
        var grainId = graph.GetGrainId();
        var grainState = new GrainState<RelateGraphHeaderState>();

        await grainStorage.ReadStateAsync("state", grainId, grainState);

        Assert.True(grainState.RecordExists, "Expected persisted RelateGraphHeaderState record in Orleans grain storage.");
        Assert.NotNull(grainState.State);
        Assert.Equal(_expectedMutationCount, grainState.State.MutationCount);
        Assert.Equal(RelateOptions.BackendRelateRl, grainState.State.ActiveBackend);
        Assert.NotEqual(default, grainState.State.LastUpdatedUtc);

        var serialized = grainSerializer.Serialize(grainState.State);
        var payloadBytes = serialized.ToMemory().Length;
        Assert.True(payloadBytes > 0, "Expected non-empty serialized RelateGraphHeaderState payload.");
        Assert.True(payloadBytes < maxBytes, $"Expected persisted RelateGraphHeaderState < {maxBytes} bytes, got {payloadBytes}.");
    }

    [Then(@"reloading RelateNativeStore on the same \.rl file returns (\d+) nodes via Cypher")]
    public async Task ThenReloadingReturnsNodes(int expectedCount)
    {
        Assert.NotNull(_tempDir);
        if (_harness is not null)
        {
            await _harness.DisposeAsync();
            _harness = null;
        }

        await using var reopened = CreateNativeStore(_tempDir!);
        var rlPath = reopened.ResolveDatabaseFilePath(_brain);
        Assert.True(File.Exists(rlPath) || Directory.Exists(rlPath), $"Expected .rl store at {rlPath}");

        var res = await reopened.QueryReadAsync(_brain, "MATCH (n:Entity) RETURN count(n) AS total", null, 10);
        Assert.Single(res.Rows);
        Assert.Equal(expectedCount.ToString(System.Globalization.CultureInfo.InvariantCulture), res.Rows[0]["total"]);
    }

    [Given(@"PostgresGraphFallbackStore is initialized for brain ""(.*)""")]
    public void GivenFallbackStoreInitialized(string brain)
    {
        _brain = new BrainId(brain);
        var config = new ConfigurationBuilder().AddInMemoryCollection([]).Build();
        _fallbackStore = new PostgresGraphFallbackStore(config);
    }

    [When(@"Zettel nodes ""(.*)"", ""(.*)"", and ""(.*)"" are linked with SUPERSEDES edges")]
    public async Task WhenZettelNodesAreLinked(string m1, string m2, string m3)
    {
        Assert.NotNull(_fallbackStore);
        await _fallbackStore!.UpsertNodeAsync(_brain, "Zettel", "id", m1, null);
        await _fallbackStore.UpsertNodeAsync(_brain, "Zettel", "id", m2, null);
        await _fallbackStore.UpsertNodeAsync(_brain, "Zettel", "id", m3, null);
        await _fallbackStore.UpsertRelationshipAsync(_brain, "Zettel", "id", m1, "SUPERSEDES", "Zettel", "id", m2, null);
        await _fallbackStore.UpsertRelationshipAsync(_brain, "Zettel", "id", m2, "SUPERSEDES", "Zettel", "id", m3, null);
    }

    [Then(@"ExpandNeighborIdsAsync from ""(.*)"" with (\d+) hops returns ""(.*)"" and ""(.*)""")]
    public async Task ThenExpandNeighborsReturnsExpected(string startId, int hops, string expected1, string expected2)
    {
        Assert.NotNull(_fallbackStore);
        _expandedNeighbors = await _fallbackStore!.ExpandNeighborIdsAsync(_brain, startId, hops);
        Assert.Contains(expected1, _expandedNeighbors);
        Assert.Contains(expected2, _expandedNeighbors);
    }

    public async ValueTask DisposeAsync()
    {
        if (_harness is not null)
        {
            await _harness.DisposeAsync();
            _harness = null;
        }

        if (_fallbackStore is not null)
        {
            await _fallbackStore.DisposeAsync();
        }

        if (!string.IsNullOrWhiteSpace(_tempDir) && Directory.Exists(_tempDir))
        {
            try
            {
                Directory.Delete(_tempDir, recursive: true);
            }
            catch (IOException)
            {
                // Best-effort cleanup.
            }
        }
    }

    private static RelateNativeStore CreateNativeStore(string dir)
    {
        var opts = Options.Create(new RelateOptions { StorageDirectory = dir });
        var config = new ConfigurationBuilder().AddInMemoryCollection([]).Build();
        return new RelateNativeStore(opts, config);
    }
}
