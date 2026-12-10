using DigitalBrain;
using DigitalBrain.Neurons;
using DigitalBrain.Testing;
using IntoChat.OS.Modules.Apps.Agents;
using IntoChat.OS.Modules.AI;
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
            var writer = new LocalHybridVectorMemoryIndex(tempDir);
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
            var reader = new LocalHybridVectorMemoryIndex(tempDir);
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
                .BuildServiceProvider();

            await using var os = TestOS.Local(o =>
            {
                o.DefaultBrain = OwnerBrain;
                o.Services = services;
            });
            os.Register<PersonalMemoryNeuron>();
            os.Register<FakeRelateGraphNeuron>();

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
    public void PersonalMemoryIsInCuratedContractsAndInoContexts()
    {
        Assert.True(AppAgentContractPolicy.IsAllowedContract(typeof(IPersonalMemory).FullName));
        Assert.Contains("context/personal.standing", UniversalAgentCapabilities.InoContexts);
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
}
