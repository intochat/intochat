using System.Security.Cryptography;
using DigitalBrain;
using DigitalBrain.Contracts;
using DigitalBrain.Identity.Local.Custody;
using DigitalBrain.Neurons;
using DigitalBrain.State;
using DigitalBrain.Testing;
using IntoChat.OS.Host.Storage;
using IntoChat.OS.Host.Strategies;
using IntoChat.OS.Modules.Apps.Agents;
using IntoChat.OS.Modules.AI;
using IntoChat.OS.Modules.AI.Agents;
using IntoChat.OS.Modules.AI.Memory;
using IntoChat.OS.Modules.Apps;
using IntoChat.OS.Modules.RelateDb;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace IntoChat.OS.Tests.Unit.Modules.AI;

public sealed class PersonalMemoryFacts
{
    private static readonly BrainId OwnerBrain = new("owner-personal-memory");
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task LocalHybridVectorMemoryIndexPersistsAcrossRestartsAndSupportsBilingualSearch()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), "intochat-vec-test-" + Guid.NewGuid().ToString("N"));
        try
        {
            var home = new SovereignHome(SovereignPersistenceMode.InstalledMainOs, tempDir, IsInMemory: false, MasterKeyCustodyKind.Configured);
            var custody = new ConfiguredMasterKeyCustody(RandomNumberGenerator.GetBytes(32));
            var writer = new LocalHybridVectorMemoryIndex(tempDir, embedder: null, vectorStore: new SlabBrainVectorStore(home, custody));
            await writer.UpsertAsync(OwnerBrain.Value, IVectorMemoryIndex.EpisodicSummariesCollection, new VectorMemoryDocument(
                Id: "rec-ru-1",
                Kind: "recording",
                Title: "Встреча по релизу IntoChat",
                Text: "Обсудили архитектуру DigitalBrain и план запуска в Европе.",
                OccurredAt: new DateTimeOffset(2026, 2, 15, 10, 0, 0, TimeSpan.Zero),
                RecordingFileId: "plaud-001",
                Participants: ["Alexey Petrov"],
                Language: "ru"), Ct);

            // Simulate OS restart: brand-new index instance pointing to the same disk root.
            var reader = new LocalHybridVectorMemoryIndex(tempDir, embedder: null, vectorStore: new SlabBrainVectorStore(home, custody));
            var hits = await reader.SearchAsync(OwnerBrain.Value, new PersonalMemorySearchRequest(
                Query: "архитектуру DigitalBrain",
                Limit: 5), Ct);

            Assert.Single(hits);
            Assert.Equal("plaud-001", hits[0].RecordingFileId);
        }
        finally
        {
            if (Directory.Exists(tempDir)) { Directory.Delete(tempDir, recursive: true); }
        }
    }

    [Fact]
    public async Task PersonalMemoryNeuronEnrichesPersonBriefAndRecordingFromRelateGraph()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), "intochat-pm-test-" + Guid.NewGuid().ToString("N"));
        try
        {
            var index = new LocalHybridVectorMemoryIndex(tempDir);
            await index.UpsertAsync(OwnerBrain.Value, IVectorMemoryIndex.EpisodicSummariesCollection, new VectorMemoryDocument(
                Id: "rec-1",
                Kind: "recording",
                Title: "Q1 Architecture Sync",
                Text: "Reviewed Qdrant and RelateDB integration.",
                OccurredAt: DateTimeOffset.UtcNow,
                RecordingFileId: "file-99",
                Participants: ["Elena Rostova"]), Ct);

            var services = new ServiceCollection()
                .AddSingleton<IVectorMemoryIndex>(index)
                .AddSingleton<IBrainGraphStore>(new FakeBrainGraphStore())
                .BuildServiceProvider();

            await using var os = TestOS.Local(o =>
            {
                o.DefaultBrain = OwnerBrain;
                o.Services = services;
            });
            os.Register<PersonalMemoryNeuron>();

            using var person = os.Edge.Enter(os.Edge.Person("owner", "owner", OwnerBrain));

            var pm = os.Brain.Get<IPersonalMemory>();
            var brief = await pm.PersonBrief("Elena", Ct);
            Assert.NotNull(brief);
            Assert.Equal("Elena Rostova", brief!.Name);
            Assert.Equal("elena@acme.io", brief.Email);
            Assert.Equal("Acme Labs", brief.Organization);
            Assert.Contains("Ship Qdrant integration", brief.OpenCommitments);

            var rec = await pm.ReadRecording("file-99", ct: Ct);
            Assert.NotNull(rec);
            Assert.Equal("Q1 Architecture Sync", rec!.Title);
            Assert.Contains("Adopt Cypher 25", rec.Decisions);
            Assert.Contains("Wire PersonalMemoryNeuron", rec.ActionItems);
        }
        finally
        {
            if (Directory.Exists(tempDir)) { Directory.Delete(tempDir, recursive: true); }
        }
    }

    [Fact]
    public void InoContextsKeepPersonalStandingAndTheDefinitionStoresNoContractTable()
    {
        Assert.Contains("context/personal.standing", UniversalAgentCapabilities.InoContexts);
        Assert.Null(typeof(IntoChat.OS.Modules.AI.Agents.AgentDefinition).GetProperty("Contracts"));
        Assert.Contains(ToolSchemas.Of(typeof(IBrainMemory)), static s => s.Name == "ai_brain_memory_search_memory");
    }

    [Fact]
    public async Task PerMemoryGrainsPersistSourceOfTruthProjectPointersPurgeOnForgetAndRebuildIndexes()
    {
        var index = new LocalHybridVectorMemoryIndex();
        var services = new ServiceCollection()
            .AddSingleton<IVectorMemoryIndex>(index)
            .BuildServiceProvider();

        await using var os = TestOS.Local(o =>
        {
            o.DefaultBrain = OwnerBrain;
            o.Services = services;
        });
        os.Register<MemoryEntryNeuron>();
        os.Register<PersonalMemoryNeuron>();
        os.Register<FakeRelateGraphNeuron>();

        using var person = os.Edge.Enter(os.Edge.Person("owner", "owner", OwnerBrain));
        var pm = os.Brain.Get<IPersonalMemory>();

        // 1. Save an episode -> writes authoritative MemoryEntryNeuron grain + Qdrant pointer
        await pm.RecordEpisode(new MemoryEpisodeInput(
            EpisodeId: "call-room-77",
            ConversationId: "conversations/team",
            Kind: MemorySourceKind.VoiceVideoCall,
            Trust: MemoryTrustLevel.SharedParticipant,
            Title: "Group Architecture Call",
            StartedAt: new DateTimeOffset(2026, 5, 1, 14, 0, 0, TimeSpan.Zero),
            EndedAt: new DateTimeOffset(2026, 5, 1, 14, 30, 0, TimeSpan.Zero),
            Participants: ["Vlad", "Alex"],
            Chunks:
            [
                new MemoryTurnChunkInput("t-1", "vlad", "Vlad", IsOwner: true, "We decided to store each memory as its own Orleans grain blob.", new DateTimeOffset(2026, 5, 1, 14, 5, 0, TimeSpan.Zero)),
                new MemoryTurnChunkInput("t-2", "alex", "Alex", IsOwner: false, "I will benchmark Qdrant pointer search latency.", new DateTimeOffset(2026, 5, 1, 14, 6, 0, TimeSpan.Zero)),
            ]), Ct);

        var entry = await pm.ReadEntry("ep:call-room-77", Ct);
        Assert.NotNull(entry);
        Assert.Equal(MemoryEntryKind.CallEpisode, entry!.Kind);
        Assert.Equal(2, entry.Transcript.Length);
        Assert.Contains(entry.Decisions, static d => d.Contains("Orleans grain blob", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(entry.ActionItems, static a => a.Contains("Qdrant pointer search", StringComparison.OrdinalIgnoreCase));

        var hits = await pm.Search(new PersonalMemorySearchRequest("Orleans grain blob"), Ct);
        Assert.Contains(hits, static h => h.MemoryId == "ep:call-room-77");

        // 2. Wipe vector index in memory and rebuild strictly from authoritative per-memory Grain Blobs!
        await index.DeleteByMemoryIdAsync(OwnerBrain.Value, "ep:call-room-77", Ct);
        Assert.Empty(await pm.Search(new PersonalMemorySearchRequest("Orleans grain blob"), Ct));

        var rebuilt = await pm.RebuildIndexes(Ct);
        Assert.Equal(1, rebuilt);
        Assert.Contains(await pm.Search(new PersonalMemorySearchRequest("Orleans grain blob"), Ct), static h => h.MemoryId == "ep:call-room-77");

        // 3. ForgetEntry tombstones the MemoryEntryNeuron grain AND purges Qdrant index pointers!
        Assert.True(await pm.ForgetEntry("ep:call-room-77", Ct));
        Assert.Null(await pm.ReadEntry("ep:call-room-77", Ct));
        Assert.Empty(await pm.Search(new PersonalMemorySearchRequest("Orleans grain blob"), Ct));
        Assert.Empty(await pm.ListEntries(ct: Ct));
    }

    [Neuron(IRelateGraph.TypeName)]
    private sealed class FakeRelateGraphNeuron : Neuron, IRelateGraph
    {
        public Task<RelateQueryResult> QueryRead(string cypher, IReadOnlyDictionary<string, object?>? parameters = null, int maxRows = 1000, CancellationToken ct = default)
        {
            if (cypher.Contains("MATCH (p:Person)", StringComparison.Ordinal))
            {
                var row = new Dictionary<string, object?>
                {
                    ["name"] = "Elena Rostova",
                    ["email"] = "elena@acme.io",
                    ["org"] = "Acme Labs",
                    ["commitments"] = new object?[] { "Ship Qdrant integration" },
                };
                return Task.FromResult(new RelateQueryResult(["name", "email", "org", "commitments"], [row], 1.0));
            }

            if (cypher.Contains("MATCH (r:Recording", StringComparison.Ordinal))
            {
                var row = new Dictionary<string, object?>
                {
                    ["title"] = "Q1 Architecture Sync",
                    ["summary"] = "Reviewed Qdrant and RelateDB integration.",
                    ["decisions"] = new object?[] { "Adopt Cypher 25" },
                    ["actions"] = new object?[] { "Wire PersonalMemoryNeuron" },
                };
                return Task.FromResult(new RelateQueryResult(["title", "summary", "decisions", "actions"], [row], 1.0));
            }

            return Task.FromResult(new RelateQueryResult([], [], 0.5));
        }

        public Task<RelateQueryResult> Mutate(string cypher, IReadOnlyDictionary<string, object?>? parameters = null, CancellationToken ct = default)
            => Task.FromResult(new RelateQueryResult([], [], 0.1));

        public Task<RelateQueryResult> QueryBoundedAsync(string cypher, IReadOnlyDictionary<string, object?>? parameters, RelateQueryBounds bounds, CancellationToken ct = default)
            => QueryRead(cypher, parameters, bounds.MaxRows, ct);

        public Task<RelateQueryResult> UpsertNodeAsync(string label, string keyProperty, object keyValue, IReadOnlyDictionary<string, object?>? properties = null, CancellationToken ct = default)
            => Task.FromResult(new RelateQueryResult([], [], 0.1));

        public Task<RelateQueryResult> UpsertRelationshipAsync(string fromLabel, string fromKeyProperty, object fromKeyValue, string relationshipType, string toLabel, string toKeyProperty, object toKeyValue, IReadOnlyDictionary<string, object?>? properties = null, CancellationToken ct = default)
            => Task.FromResult(new RelateQueryResult([], [], 0.1));

        public Task<RelateGraphSnapshot> SnapshotAsync(int maxNodes = 250, int maxRelationships = 500, CancellationToken ct = default)
            => Task.FromResult(new RelateGraphSnapshot([], [], new Dictionary<string, int>(), true));
    }

    private sealed class FakeBrainGraphStore : IBrainGraphStore
    {
        public ValueTask UpsertGraphBatchAsync(
            BrainId brain,
            IReadOnlyList<GraphNodeRecord> nodes,
            IReadOnlyList<GraphEdgeRecord> edges,
            CancellationToken ct = default)
            => ValueTask.CompletedTask;

        public ValueTask<GraphQueryRows> QueryAsync(
            BrainId brain,
            string query,
            IReadOnlyDictionary<string, object?>? parameters,
            GraphQueryLimits limits,
            CancellationToken ct = default)
        {
            if (query.Contains("MATCH (p:Person)", StringComparison.Ordinal))
            {
                var row = new Dictionary<string, object?>
                {
                    ["name"] = "Elena Rostova",
                    ["email"] = "elena@acme.io",
                    ["org"] = "Acme Labs",
                    ["commitments"] = new object?[] { "Ship Qdrant integration" },
                };
                return ValueTask.FromResult(new GraphQueryRows(["name", "email", "org", "commitments"], [row], 1.0));
            }

            if (query.Contains("MATCH (r:Recording", StringComparison.Ordinal))
            {
                var row = new Dictionary<string, object?>
                {
                    ["title"] = "Q1 Architecture Sync",
                    ["summary"] = "Reviewed Qdrant and RelateDB integration.",
                    ["decisions"] = new object?[] { "Adopt Cypher 25" },
                    ["actions"] = new object?[] { "Wire PersonalMemoryNeuron" },
                };
                return ValueTask.FromResult(new GraphQueryRows(["title", "summary", "decisions", "actions"], [row], 1.0));
            }

            return ValueTask.FromResult(new GraphQueryRows([], [], 0.5));
        }

        public ValueTask<IReadOnlyList<GraphEdgeRecord>> LoadWorkingEdgesAsync(BrainId brain, int maxEdges, CancellationToken ct = default)
            => ValueTask.FromResult<IReadOnlyList<GraphEdgeRecord>>([]);
    }
}
