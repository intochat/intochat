using DigitalBrain;
using IntoChat.Capabilities.Cas;
using IntoChat.Memory;
using IntoChat.Modules.AI.Memory;
using IntoChat.Modules.RelateDb;
using Microsoft.Extensions.Options;
using Xunit;

namespace IntoChat.Memory.Tests.Unit;

public sealed class RelateZettelkastenGraphFacts
{
    private readonly ITestOutputHelper _output;

    public RelateZettelkastenGraphFacts(ITestOutputHelper output) => _output = output;

    [Fact]
    public async Task Benchmark50Memories_MultiHop_Superseding_Grounding_Isolation_AndRestartRetention()
    {
        var ct = TestContext.Current.CancellationToken;
        var tempDir = Path.Combine(Path.GetTempPath(), $"intochat-mem-bench-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        try
        {
            var opts = Options.Create(new MemoryOptions { StorageDirectory = tempDir });
            var cas = new InMemoryFastCdcInformationStore();
            var relate = new RecordingRelateGraphs();
            var embedder = new SemanticProcrustesEmbedder(opts);
            var store = new HybridVectorMemoryStore(relate, embedder, opts);
            var neuron = new BrainMemoryNeuron(
                new NeuronId(new BrainId("bench-brain"), IBrainMemory.NeuronType, IBrainMemory.DefaultKey),
                store, embedder, new LatticeMemoryScopeAuthorizer(), opts, TimeProvider.System, cas);

            // 1. Seed 50 memories: 30 general facts, 10 linked 2-hop chains (5 pairs), 5 superseded pairs (10 items -> 5 active).
            var generalIds = new List<(string Id, string Query)>();
            for (var i = 0; i < 30; i++)
            {
                var id = await neuron.RememberFactOrRule(
                    $"Topic-{i:D2}",
                    $"Detailed architectural note {i:D2} about subsystem-{i:D2} owned by @engineer{i % 5}",
                    "fact", "owner", 7, ct);
                generalIds.Add((id, $"subsystem-{i:D2} Topic-{i:D2}"));
            }

            var hopChains = new List<(string RootId, string Hop2Id)>();
            for (var c = 0; c < 5; c++)
            {
                var hop2Id = await neuron.RememberFactOrRule(
                    $"TargetNode-{c}",
                    $"Root cause resolution delta-{c} for @architect{c}",
                    "decision", "owner", 9, ct);
                var hop1Id = await neuron.RememberFactOrRule(
                    $"BridgeNode-{c}",
                    $"Intermediate analysis linking to [[TargetNode-{c}]]",
                    "fact", "owner", 8, ct);
                var rootId = await neuron.RememberFactOrRule(
                    $"EntryNode-{c}",
                    $"Incident report referencing [[BridgeNode-{c}]]",
                    "episode", "owner", 8, ct);
                hopChains.Add((rootId, hop2Id));
            }

            var supersededPairs = new List<(string OldId, string NewId, string Title)>();
            for (var s = 0; s < 5; s++)
            {
                var title = $"Policy-{s}";
                var oldId = await neuron.RememberFactOrRule(title, $"Deprecated legacy rule {s} use XML", "rule", "owner", 8, ct);
                var newId = await neuron.RememberFactOrRule(title, $"Updated modern rule {s} use AOT JSON", "rule", "owner", 9, ct);
                supersededPairs.Add((oldId, newId, title));
            }

            // Cross-scope private item in different scope
            _ = await neuron.RememberFactOrRule("SquadSecret", "Top secret alpha-squad-only launch code", "fact", "squad:alpha", 9, ct);

            // 2. Measure Recall@5 and MRR@10 over 30 general queries
            var recall5Hits = 0;
            var mrrSum = 0.0;
            foreach (var (id, query) in generalIds)
            {
                var hits = await neuron.SearchMemory(query, limit: 10, ct: ct);
                var rank = Array.FindIndex(hits, h => string.Equals(h.Id, id, StringComparison.Ordinal));
                if (rank >= 0 && rank < 5) { recall5Hits++; }
                if (rank >= 0) { mrrSum += 1.0 / (rank + 1); }
            }

            var recallAt5 = (double)recall5Hits / generalIds.Count;
            var mrrAt10 = mrrSum / generalIds.Count;

            // 3. Measure MultiHop2HopRecall
            var hop2Hits = 0;
            foreach (var (rootId, hop2Id) in hopChains)
            {
                var neighbors = await neuron.ExpandMemoryNeighbors(rootId, limit: 8, ct: ct);
                if (neighbors.Any(n => string.Equals(n.Id, hop2Id, StringComparison.Ordinal))) { hop2Hits++; }
            }

            var multiHop2HopRecall = (double)hop2Hits / hopChains.Count;

            // 4. Measure SupersedeAccuracy
            var supersedeOk = 0;
            foreach (var (oldId, newId, title) in supersededPairs)
            {
                var hits = await neuron.SearchMemory(title, limit: 5, ct: ct);
                var hasNew = hits.Any(h => string.Equals(h.Id, newId, StringComparison.Ordinal));
                var hasOld = hits.Any(h => string.Equals(h.Id, oldId, StringComparison.Ordinal));
                if (hasNew && !hasOld) { supersedeOk++; }
            }

            var supersedeAccuracy = (double)supersedeOk / supersededPairs.Count;

            // 5. Measure VerbatimGroundingRate
            var grounded = 0;
            foreach (var (id, _) in generalIds)
            {
                var transcript = await neuron.ReadMemoryTranscript(id, ct);
                if (!string.IsNullOrWhiteSpace(transcript)) { grounded++; }
            }

            var verbatimGroundingRate = (double)grounded / generalIds.Count;

            // 6. Measure CrossScopeLeakRate (squad:beta scope searching for squad:alpha secret)
            var betaNeuron = new BrainMemoryNeuron(
                new NeuronId(new BrainId("bench-brain"), IBrainMemory.NeuronType, "squad:beta"),
                store, embedder, new LatticeMemoryScopeAuthorizer(), opts, TimeProvider.System, cas);
            var leakHits = await betaNeuron.SearchMemory("alpha-squad-only launch code", limit: 5, ct: ct);
            var crossScopeLeakRate = leakHits.Any(h => h.Title.Contains("SquadSecret", StringComparison.Ordinal)) ? 1.0 : 0.0;

            // 7. Measure RestartRetention (cold reload from disk)
            var reloadedStore = new HybridVectorMemoryStore(relate, embedder, opts);
            var reloadedNeuron = new BrainMemoryNeuron(
                new NeuronId(new BrainId("bench-brain"), IBrainMemory.NeuronType, IBrainMemory.DefaultKey),
                reloadedStore, embedder, new LatticeMemoryScopeAuthorizer(), opts, TimeProvider.System, cas);

            var retained = 0;
            foreach (var (id, _) in generalIds)
            {
                if (await reloadedNeuron.ReadMemoryDetail(id, ct) is not null) { retained++; }
            }

            var restartRetention = (double)retained / generalIds.Count;

            _output.WriteLine($"Recall@5={recallAt5:F4}");
            _output.WriteLine($"MRR@10={mrrAt10:F4}");
            _output.WriteLine($"MultiHop2HopRecall={multiHop2HopRecall:F4}");
            _output.WriteLine($"SupersedeAccuracy={supersedeAccuracy:F4}");
            _output.WriteLine($"VerbatimGroundingRate={verbatimGroundingRate:F4}");
            _output.WriteLine($"CrossScopeLeakRate={crossScopeLeakRate:F4}");
            _output.WriteLine($"RestartRetention={restartRetention:F4}");

            Assert.True(recallAt5 >= 0.95);
            Assert.True(mrrAt10 >= 0.90);
            Assert.Equal(1.0, multiHop2HopRecall);
            Assert.Equal(1.0, supersedeAccuracy);
            Assert.Equal(1.0, verbatimGroundingRate);
            Assert.Equal(0.0, crossScopeLeakRate);
            Assert.Equal(1.0, restartRetention);
            Assert.Contains("SUPERSEDES", relate.Store.Relationships);
            Assert.Contains("TIED_TO", relate.Store.Relationships);
            Assert.Contains("MENTIONS", relate.Store.Relationships);
            Assert.Contains("INDEXES", relate.Store.Relationships);
        }
        finally
        {
            if (Directory.Exists(tempDir)) { Directory.Delete(tempDir, recursive: true); }
        }
    }

    private sealed class RecordingRelateGraphs : IRelateGraphs
    {
        public RecordingRelateStore Store { get; } = new();
        public IRelateGraphStore For(BrainId brain) => Store;
    }

    private sealed class RecordingRelateStore : IRelateGraphStore
    {
        public HashSet<string> Relationships { get; } = new(StringComparer.Ordinal);
        public bool IsAvailable => true;
        public string? UnavailableReason => null;
        public void Dispose() { }

        public Task<RelateQueryResult> QueryAsync(string cypher, IReadOnlyDictionary<string, object?>? parameters = null, CancellationToken ct = default)
            => Task.FromResult(new RelateQueryResult([], [], 0));

        public Task<RelateQueryResult> QueryBoundedAsync(string cypher, IReadOnlyDictionary<string, object?>? parameters, RelateQueryBounds bounds, CancellationToken ct = default)
            => Task.FromResult(new RelateQueryResult([], [], 0));

        public Task<RelateQueryResult> UpsertNodeAsync(string label, string keyProperty, object keyValue, IReadOnlyDictionary<string, object?>? properties = null, CancellationToken ct = default)
            => Task.FromResult(new RelateQueryResult([], [], 0, NodesCreated: 1));

        public Task<RelateQueryResult> UpsertRelationshipAsync(string fromLabel, string fromKeyProperty, object fromKeyValue, string relationshipType, string toLabel, string toKeyProperty, object toKeyValue, IReadOnlyDictionary<string, object?>? properties = null, CancellationToken ct = default)
        {
            Relationships.Add(relationshipType);
            return Task.FromResult(new RelateQueryResult([], [], 0, RelationshipsCreated: 1));
        }

        public Task<RelateGraphSnapshot> SnapshotAsync(int maxNodes = 250, int maxRelationships = 500, CancellationToken ct = default)
            => Task.FromResult(new RelateGraphSnapshot([], [], new Dictionary<string, int>(), true));
    }
}
