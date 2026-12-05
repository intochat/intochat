using System.Text.Json;
using DigitalBrain;
using DigitalBrain.Access;
using DigitalBrain.Contracts;
using DigitalBrain.Testing;
using IntoChat.OS.Modules.AI.Memory;
using IntoChat.OS.Modules.Apps;
using IntoChat.OS.Modules.Behaviors;
using IntoChat.OS.Modules.RelateDb;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace IntoChat.OS.Tests.Unit.Modules.Infrastructure.RelateDb;

public sealed class RelateGraphReadFacts
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task RelateGraphReadNeuron_AllowsReadOnlyCypher_ClampsBounds_AndRejectsWritesAndDdl()
    {
        var brain = new BrainId("owner");
        var store = new RecordingRelateGraphStore();
        var services = new ServiceCollection()
            .AddSingleton<IRelateGraphs>(new SingleStoreRelateGraphs(store))
            .BuildServiceProvider();

        await using var os = TestOS.Local(o =>
        {
            o.DefaultBrain = brain;
            o.Services = services;
        });
        os.Register<RelateGraphNeuron>();
        os.Register<RelateGraphReadNeuron>();

        using var owner = os.Edge.Enter(TestCallers.Stand(os.Edge.Person("owner", "owner", brain), Standing.Owner));
        var reader = os.Get<IRelateGraphRead>(new NeuronId(brain, IRelateGraphRead.TypeName, IRelateGraphRead.DefaultKey));

        // 0. RelateGraphReadNeuron does not inject IRelateGraphs directly — it delegates through the single IRelateGraph grain.
        Assert.DoesNotContain(
            typeof(RelateGraphReadNeuron).GetConstructors().SelectMany(static c => c.GetParameters()),
            static p => p.ParameterType == typeof(IRelateGraphs));

        // 1. Valid read-only Cypher runs with AllowWrites = false and clamped maxRows (<= 500).
        var res = await reader.QueryRead("MATCH (p:Person) RETURN p.name LIMIT 10", maxRows: 9999, ct: Ct);
        Assert.True(res.Succeeded);
        Assert.NotNull(store.LastBounds);
        Assert.False(store.LastBounds!.AllowWrites);
        Assert.Equal(500, store.LastBounds.MaxRows);

        // 2. Snapshot clamps maxNodes (<= 500) and maxRelationships (<= 1000).
        var snap = await reader.Snapshot(maxNodes: 2000, maxRelationships: 9000, ct: Ct);
        Assert.True(snap.IsAvailable);
        Assert.Equal(500, store.LastSnapshotNodes);
        Assert.Equal(1_000, store.LastSnapshotRels);

        // 3. Write / mutation / DDL statements are strictly rejected.
        var disallowed = new[]
        {
            "CREATE (n:Person {name: 'Mallory'}) RETURN n",
            "MERGE (n:Person {name: 'Mallory'}) RETURN n",
            "MATCH (n) DELETE n",
            "MATCH (n) DETACH DELETE n",
            "MATCH (n:Person) SET n.role = 'admin' RETURN n",
            "MATCH (n:Person) REMOVE n.email RETURN n",
            "DROP INDEX person_idx",
        };

        foreach (var cypher in disallowed)
        {
            await Assert.ThrowsAsync<InvalidOperationException>(() => reader.QueryRead(cypher, ct: Ct));
        }

        // 4. Cross-brain access is refused.
        using (os.Edge.Enter(TestCallers.Stand(os.Edge.Person("peer", "peer", new BrainId("peer")), Standing.Owner)))
        {
            await Assert.ThrowsAsync<UnauthorizedAccessException>(() => reader.QueryRead("MATCH (n) RETURN n", ct: Ct));
        }
    }

    [Fact]
    public void ChatAssistantDefinition_IncludesRelateGraphReadAndMemoryIngestor_WhileUniversalBaselineExcludesThem()
    {
        var ino = ChatAssistantDefinition.For(settings: null);
        Assert.Contains(typeof(IRelateGraphRead).FullName!, ino.Contracts);
        Assert.Contains(typeof(IMemoryIngestor).FullName!, ino.Contracts);

        // Specialists on the universal baseline must NOT gain RelateDB or SQLite import privileges.
        Assert.DoesNotContain(typeof(IRelateGraphRead).FullName!, AppAgentContractPolicy.UniversalBaselineContracts);
        Assert.DoesNotContain(typeof(IMemoryIngestor).FullName!, AppAgentContractPolicy.UniversalBaselineContracts);

        // PersonaTemplate documents all three memory layers.
        Assert.Contains("ai_memory_search", ino.Instructions, StringComparison.Ordinal);
        Assert.Contains("ai_personal_memory_search", ino.Instructions, StringComparison.Ordinal);
        Assert.Contains("ai_memory_ingestor_import_sqlite_exports", ino.Instructions, StringComparison.Ordinal);
        Assert.Contains("relate_graph_read_query_read", ino.Instructions, StringComparison.Ordinal);
        Assert.Contains("relate_graph_read_snapshot", ino.Instructions, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(typeof(IPersonalMemory), "main")]
    [InlineData(typeof(IMemoryIngestor), "default")]
    [InlineData(typeof(IBehaviorAuthoring), "main")]
    [InlineData(typeof(ILiveChartWriter), "default")]
    [InlineData(typeof(IRelateGraphRead), "default")]
    public void MemoryAndReactiveContracts_ExposeNonNullDefaultKey_WithoutRequiringKeyArgument(Type contract, string expectedKey)
    {
        var schemas = ToolSchemas.Of(contract);
        Assert.NotEmpty(schemas);
        foreach (var schema in schemas)
        {
            Assert.Equal(expectedKey, schema.DefaultKey);
            using var doc = JsonDocument.Parse(schema.ParametersJson);
            var props = doc.RootElement.GetProperty("properties");
            Assert.False(props.TryGetProperty("key", out _), $"Tool '{schema.Name}' should not require a manual 'key' argument.");
        }
    }

    private sealed class SingleStoreRelateGraphs(IRelateGraphStore store) : IRelateGraphs
    {
        public IRelateGraphStore For(BrainId brain) => store;
    }

    private sealed class RecordingRelateGraphStore : IRelateGraphStore
    {
        public bool IsAvailable => true;
        public string? UnavailableReason => null;
        public RelateQueryBounds? LastBounds { get; private set; }
        public int LastSnapshotNodes { get; private set; }
        public int LastSnapshotRels { get; private set; }

        public Task<RelateQueryResult> QueryAsync(string cypher, IReadOnlyDictionary<string, object?>? parameters = null, CancellationToken ct = default)
            => Task.FromResult(new RelateQueryResult(["p.name"], [new Dictionary<string, object?> { ["p.name"] = "Elena" }], 1.0));

        public Task<RelateQueryResult> QueryBoundedAsync(string cypher, IReadOnlyDictionary<string, object?>? parameters, RelateQueryBounds bounds, CancellationToken ct = default)
        {
            LastBounds = bounds;
            return Task.FromResult(new RelateQueryResult(["p.name"], [new Dictionary<string, object?> { ["p.name"] = "Elena" }], 1.0));
        }

        public Task<RelateQueryResult> UpsertNodeAsync(string label, string keyProperty, object keyValue, IReadOnlyDictionary<string, object?>? properties = null, CancellationToken ct = default)
            => throw new NotSupportedException();

        public Task<RelateQueryResult> UpsertRelationshipAsync(string fromLabel, string fromKeyProperty, object fromKeyValue, string relationshipType, string toLabel, string toKeyProperty, object toKeyValue, IReadOnlyDictionary<string, object?>? properties = null, CancellationToken ct = default)
            => throw new NotSupportedException();

        public Task<RelateGraphSnapshot> SnapshotAsync(int maxNodes = 250, int maxRelationships = 500, CancellationToken ct = default)
        {
            LastSnapshotNodes = maxNodes;
            LastSnapshotRels = maxRelationships;
            return Task.FromResult(new RelateGraphSnapshot([], [], new Dictionary<string, int>(), IsAvailable: true));
        }

        public void Dispose() { }
    }
}
