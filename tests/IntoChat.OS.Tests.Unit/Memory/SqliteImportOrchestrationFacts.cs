using IntoChat.OS.Modules.AI.Memory;
using IntoChat.OS.Modules.Infrastructure.Qdrant;
using IntoChat.OS.Modules.RelateDb;
using Microsoft.Data.Sqlite;
using Xunit;

namespace IntoChat.OS.Tests.Unit.Memory;

public sealed class SqliteImportOrchestrationFacts
{
    [Fact]
    public async Task AskingInoToImportSqliteWritesToRelateAndQdrantAndRecallsThreeMonthOldMemory()
    {
        var ct = TestContext.Current.CancellationToken;
        var dbPath = Path.Combine(Path.GetTempPath(), $"intochat-import-{Guid.NewGuid():N}.sqlite");
        var threeMonthsAgo = DateTimeOffset.UtcNow.AddMonths(-3);
        var threeMonthsAgoIso = threeMonthsAgo.ToString("O");

        try
        {
            await CreateFixtureSqliteAsync(dbPath, threeMonthsAgoIso, ct);

            var relate = new RecordingRelateGraph();
            var qdrant = new QdrantNeuron();
            var request = new SqliteImportRequested("brain-test", "personal", dbPath, "brain_memory");

            // 1. Import via the universal orchestrator used by sqlite-importer.cs
            var report = await SqliteImportOrchestrator.ImportAsync(relate, qdrant, request, ct: ct);

            Assert.Equal(2, report.VectorPointsUpserted);
            Assert.True(report.GraphNodesWritten >= 4);
            Assert.Contains(relate.Nodes, n => n.Label == "Meeting" && n.KeyValue.Equals("evt-q3-arch"));
            Assert.Contains(relate.Nodes, n => n.Label == "Recording" && n.KeyValue.Equals("rec-plaud-90d"));
            Assert.Contains(relate.Relationships, r => r.RelationshipType == "ATTENDED" && r.FromKeyValue.Equals("Elena"));
            Assert.Contains(relate.Relationships, r => r.RelationshipType == "SPOKE_IN" && r.FromKeyValue.Equals("Elena"));

            // 2. Ask a question about data from 3 months ago (proving zero 14-day recency decay)
            var hits = await SqliteImportOrchestrator.RecallAsync(
                qdrant,
                brainId: "brain-test",
                question: "What did Elena say about Qdrant and RelateDB 3 months ago?",
                collection: "brain_memory",
                from: threeMonthsAgo.AddDays(-7),
                to: threeMonthsAgo.AddDays(7),
                limit: 5,
                ct: ct);

            Assert.NotEmpty(hits);
            Assert.Contains(hits, h => h.Payload["text"].Contains("Elena", StringComparison.OrdinalIgnoreCase)
                && h.Payload["text"].Contains("Qdrant", StringComparison.OrdinalIgnoreCase));

            // 3. Idempotency: re-importing the same SQLite file does not duplicate points in Qdrant
            await SqliteImportOrchestrator.ImportAsync(relate, qdrant, request, ct: ct);
            var scrolled = await qdrant.ScrollAsync("brain_memory", ct: ct);
            Assert.Equal(2, scrolled.Length);
        }
        finally
        {
            SqliteConnection.ClearAllPools();
            if (File.Exists(dbPath)) { File.Delete(dbPath); }
        }
    }

    private static async Task CreateFixtureSqliteAsync(string path, string occurredAtIso, CancellationToken ct)
    {
        await using var conn = new SqliteConnection($"Data Source={path}");
        await conn.OpenAsync(ct);
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            CREATE TABLE events (id TEXT, title TEXT, description TEXT, start_at TEXT, attendees TEXT);
            CREATE TABLE recordings (id TEXT, title TEXT, transcript TEXT, recorded_at TEXT, speaker TEXT);
            INSERT INTO events VALUES (
                'evt-q3-arch',
                'Q3 Architecture Review',
                'Discussed migrating vector memory to Qdrant and RelateDB with zero recency decay.',
                $ts,
                'Elena, Vlad'
            );
            INSERT INTO recordings VALUES (
                'rec-plaud-90d',
                'Plaud Sync with Elena',
                'Elena confirmed we will ship IQdrant neuron and keep 3 month old memories searchable.',
                $ts,
                'Elena'
            );
            """;
        cmd.Parameters.AddWithValue("$ts", occurredAtIso);
        await cmd.ExecuteNonQueryAsync(ct);
    }

    private sealed class RecordingRelateGraph : IRelateGraph
    {
        private static readonly RelateQueryResult EmptyResult = new([], [], 0, 0, 0, 0, 0, 0, null, false);

        public List<(string Label, string KeyProperty, object KeyValue)> Nodes { get; } = [];
        public List<(string FromLabel, object FromKeyValue, string RelationshipType, string ToLabel, object ToKeyValue)> Relationships { get; } = [];

        public Task<RelateQueryResult> QueryRead(string cypher, IReadOnlyDictionary<string, object?>? parameters = null, int maxRows = 1000, CancellationToken ct = default)
            => Task.FromResult(EmptyResult);

        public Task<RelateQueryResult> Mutate(string cypher, IReadOnlyDictionary<string, object?>? parameters = null, CancellationToken ct = default)
            => Task.FromResult(EmptyResult);

        public Task<RelateQueryResult> QueryBoundedAsync(string cypher, IReadOnlyDictionary<string, object?>? parameters, RelateQueryBounds bounds, CancellationToken ct = default)
            => Task.FromResult(EmptyResult);

        public Task<RelateQueryResult> UpsertNodeAsync(string label, string keyProperty, object keyValue, IReadOnlyDictionary<string, object?>? properties = null, CancellationToken ct = default)
        {
            Nodes.Add((label, keyProperty, keyValue));
            return Task.FromResult(EmptyResult);
        }

        public Task<RelateQueryResult> UpsertRelationshipAsync(string fromLabel, string fromKeyProperty, object fromKeyValue, string relationshipType, string toLabel, string toKeyProperty, object toKeyValue, IReadOnlyDictionary<string, object?>? properties = null, CancellationToken ct = default)
        {
            Relationships.Add((fromLabel, fromKeyValue, relationshipType, toLabel, toKeyValue));
            return Task.FromResult(EmptyResult);
        }

        public Task<RelateGraphSnapshot> SnapshotAsync(int maxNodes = 250, int maxEdges = 500, CancellationToken ct = default)
            => Task.FromResult(new RelateGraphSnapshot([], [], new Dictionary<string, int>(), false, null));
    }
}
