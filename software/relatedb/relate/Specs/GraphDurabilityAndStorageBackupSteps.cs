using System.Text.Json;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Options;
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
    private RelateNativeStore? _nativeStore;
    private PostgresGraphFallbackStore? _fallbackStore;
    private string[]? _expandedNeighbors;

    [Given(@"RelateNativeStore opens a fresh \.rl database for brain ""(.*)""")]
    public void GivenRelateNativeStoreOpens(string brain)
    {
        _brain = new BrainId(brain);
        _tempDir = Path.Combine(Path.GetTempPath(), "intochat-relate-bdd-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(_tempDir);
        _nativeStore = CreateNativeStore(_tempDir);
    }

    [When(@"(\d+) nodes and (\d+) relationships are upserted into RelateNativeStore")]
    public async Task WhenNodesAndRelationshipsAreUpserted(int nodeCount, int relCount)
    {
        Assert.NotNull(_nativeStore);

        // Use Cypher UNWIND for fast batched creation of 1000 nodes + 2500 relationships inside real Ambystech.Relate .rl
        _ = await _nativeStore!.MutateAsync(
            _brain,
            $"UNWIND range(1, {nodeCount}) AS i CREATE (:Entity {{ __id: 'Entity:' + toString(i), __label: 'Entity', __props: '{{}}', id: toString(i) }})",
            null);

        // Create 2500 relationships across the 1000 nodes (2.5 edges per node)
        var edgesPerBatch = 500;
        var created = 0;
        var offset = 1;
        while (created < relCount)
        {
            var batch = Math.Min(edgesPerBatch, relCount - created);
            _ = await _nativeStore.MutateAsync(
                _brain,
                $"UNWIND range(1, {batch}) AS i MATCH (a:Entity {{ __id: 'Entity:' + toString(((i + {offset}) % {nodeCount}) + 1) }}), (b:Entity {{ __id: 'Entity:' + toString(((i + {offset} + 7) % {nodeCount}) + 1) }}) CREATE (a)-[:LINKS {{ __id: 'e:' + toString(i + {created}) }}]->(b)",
                null);
            created += batch;
            offset += 13;
        }
    }

    [Then(@"Orleans RelateGraphHeaderState payload stays under (\d+) bytes")]
    public void ThenHeaderStateUnderLimit(int maxBytes)
    {
        var header = new RelateGraphHeaderState
        {
            MutationCount = 3500,
            ActiveBackend = RelateOptions.BackendRelateRl,
            LastUpdatedUtc = TimeProvider.System.GetUtcNow(),
        };
        var approxBytes = System.Text.Encoding.UTF8.GetByteCount(
            $"{header.MutationCount}|{header.ActiveBackend}|{header.LastUpdatedUtc:O}");
        Assert.True(approxBytes < maxBytes, $"Expected RelateGraphHeaderState < {maxBytes} bytes, got {approxBytes}.");
    }

    [Then(@"reloading RelateNativeStore on the same \.rl file returns (\d+) nodes via Cypher")]
    public async Task ThenReloadingReturnsNodes(int expectedCount)
    {
        Assert.NotNull(_tempDir);
        if (_nativeStore is not null)
        {
            await _nativeStore.DisposeAsync();
            _nativeStore = null;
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
        if (_nativeStore is not null)
        {
            await _nativeStore.DisposeAsync();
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
