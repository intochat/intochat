using DigitalBrain;
using IntoChat.OS.Modules.AI.Attachments;
using IntoChat.OS.Modules.AI.Memory;
using IntoChat.OS.Modules.Infrastructure.Qdrant;
using IntoChat.OS.Modules.RelateDb;
using Microsoft.Data.Sqlite;
using Xunit;

namespace IntoChat.OS.Tests.Unit.Memory;

public sealed class SqliteImportOrchestrationFacts
{
    [Fact]
    public async Task AttachingCalendarAndPlaudSqliteFiles_AutoDetectsSchemasCrossMatchesAndIsolatesPerBrainInQdrantAndRelate()
    {
        var ct = TestContext.Current.CancellationToken;
        var tempRoot = Path.Combine(Path.GetTempPath(), $"intochat-sqlite-import-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempRoot);
        var calendarPath = Path.Combine(tempRoot, "calendar.sqlite");
        var plaudPath = Path.Combine(tempRoot, "plaud.sqlite");
        var threeMonthsAgo = DateTimeOffset.UtcNow.AddMonths(-3);

        try
        {
            await CreateCalendarSqliteAsync(calendarPath, threeMonthsAgo, ct);
            await CreatePlaudSqliteAsync(plaudPath, threeMonthsAgo, ct);
            SqliteConnection.ClearAllPools();

            // 1. AttachmentValidator accepts .sqlite binary archives with SQLite magic bytes up to 512 MiB
            var calBytes = await File.ReadAllBytesAsync(calendarPath, ct);
            var plaudBytes = await File.ReadAllBytesAsync(plaudPath, ct);
            var validatedCal = AttachmentValidator.ValidateUpload("calendar.sqlite", "application/octet-stream", calBytes);
            var validatedPlaud = AttachmentValidator.ValidateUpload("plaud.sqlite", AttachmentValidator.SqliteMediaType, plaudBytes);
            Assert.Equal(AttachmentValidator.SqliteMediaType, validatedCal.MediaType);
            Assert.Equal(AttachmentValidator.SqliteMediaType, validatedPlaud.MediaType);

            var store = new FileAttachmentStore(Path.Combine(tempRoot, "attachments"));
            var ownerBrain = new BrainId("brain-vadym");
            var otherBrain = new BrainId("brain-other");
            var savedCal = await store.SaveAsync(ownerBrain, null, validatedCal, calBytes, null, ct);
            var savedPlaud = await store.SaveAsync(ownerBrain, null, validatedPlaud, plaudBytes, null, ct);

            // Cross-brain attachment lookup returns null
            Assert.Null(await store.TryResolveBlobPathAsync(otherBrain, savedCal.Id, ct));

            var qdrant = new QdrantStore();
            var localIndex = new LocalHybridVectorMemoryIndex();
            var hybridIndex = new QdrantHybridVectorMemoryIndex(
                localIndex,
                new HybridMemoryEmbedder(),
                qdrant,
                isRemoteConfigured: true);
            var relate = new RecordingRelateGraph();
            var importer = new PersonalExportsImporter(hybridIndex);

            // 2. Auto-detect both attached SQLite databases in one call and cross-match meeting <-> recording
            var report = await importer.ImportDetectedSqliteFilesAsync(
                ownerBrain.Value,
                [
                    (await store.TryResolveBlobPathAsync(ownerBrain, savedCal.Id, ct))!,
                    (await store.TryResolveBlobPathAsync(ownerBrain, savedPlaud.Id, ct))!,
                ],
                relate,
                ct: ct);

            Assert.Equal(1, report.MeetingsProcessed);
            Assert.Equal(1, report.RecordingsProcessed);
            Assert.Equal(1, report.MatchedRecordings);
            Assert.True(report.SummaryVectorsUpserted >= 1);
            Assert.True(report.TranscriptChunksUpserted >= 1);
            Assert.True(report.GraphBatchesExecuted >= 1);

            // 3. Recall 3-month-old memory for brain-vadym (zero 14-day decay + occurredAtMs range filter)
            var ownerHits = await hybridIndex.SearchAsync(
                ownerBrain.Value,
                new PersonalMemorySearchRequest(
                    Query: "What did Elena say about Qdrant and RelateDB?",
                    FromIso: threeMonthsAgo.AddDays(-2).ToString("O"),
                    ToIso: threeMonthsAgo.AddDays(2).ToString("O"),
                    Limit: 5),
                ct);
            Assert.NotEmpty(ownerHits);
            Assert.Contains(ownerHits, h => h.Snippet.Contains("Elena", StringComparison.OrdinalIgnoreCase));

            // 4. Hard multi-tenant Qdrant isolation: brain-other sees ZERO hits and ZERO scrolled points!
            var leakedHits = await hybridIndex.SearchAsync(
                otherBrain.Value,
                new PersonalMemorySearchRequest(Query: "Elena Qdrant RelateDB", Limit: 10),
                ct);
            Assert.Empty(leakedHits);

            var ownerScrolled = await qdrant.ScrollAsync(
                IVectorMemoryIndex.TranscriptChunksCollection,
                limit: 50,
                ct: ct,
                filter: new QdrantFilter(BrainId: ownerBrain.Value));
            Assert.NotEmpty(ownerScrolled);

            var otherScrolled = await qdrant.ScrollAsync(
                IVectorMemoryIndex.TranscriptChunksCollection,
                limit: 50,
                ct: ct,
                filter: new QdrantFilter(BrainId: otherBrain.Value));
            Assert.Empty(otherScrolled);
        }
        finally
        {
            SqliteConnection.ClearAllPools();
            if (Directory.Exists(tempRoot)) { Directory.Delete(tempRoot, recursive: true); }
        }
    }

    private static async Task CreateCalendarSqliteAsync(string path, DateTimeOffset startAt, CancellationToken ct)
    {
        await using var conn = new SqliteConnection($"Data Source={path};Pooling=False");
        await conn.OpenAsync(ct);
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            CREATE TABLE events (
                event_id TEXT PRIMARY KEY,
                calendar_id TEXT,
                title TEXT,
                description TEXT,
                start_iso TEXT,
                end_iso TEXT
            );
            CREATE TABLE event_attendees (
                event_id TEXT,
                email TEXT,
                display_name TEXT
            );
            INSERT INTO events VALUES (
                'evt-q3-arch',
                'primary',
                'Q3 Architecture Sync',
                'Migrate personal memory to Qdrant and RelateDB',
                $startIso,
                $endIso
            );
            INSERT INTO event_attendees VALUES ('evt-q3-arch', 'elena@intochat.io', 'Elena');
            """;
        cmd.Parameters.AddWithValue("$startIso", startAt.ToString("O"));
        cmd.Parameters.AddWithValue("$endIso", startAt.AddMinutes(45).ToString("O"));
        await cmd.ExecuteNonQueryAsync(ct);
    }

    private static async Task CreatePlaudSqliteAsync(string path, DateTimeOffset startAt, CancellationToken ct)
    {
        await using var conn = new SqliteConnection($"Data Source={path};Pooling=False");
        await conn.OpenAsync(ct);
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            CREATE TABLE recordings (
                file_id TEXT PRIMARY KEY,
                name TEXT,
                start_at_ms INTEGER,
                created_at_ms INTEGER,
                language TEXT,
                primary_summary_md TEXT
            );
            CREATE TABLE transcript_segments (
                file_id TEXT,
                content_type TEXT,
                speaker TEXT,
                text TEXT,
                start_ms INTEGER,
                end_ms INTEGER
            );
            INSERT INTO recordings VALUES (
                'plaud-rec-90d',
                'Architecture Call with Elena',
                $startMs,
                $startMs,
                'en',
                '### Summary\nAgreed on tenant-isolated Qdrant and RelateDB.\n### Action Items\n- Ship SQLite attachment importer'
            );
            INSERT INTO transcript_segments VALUES (
                'plaud-rec-90d',
                'POLISHED_TRANSCRIPT',
                'Elena',
                'Elena confirmed Qdrant brainId tenant isolation and RelateDB graph queries keep 3-month-old memories instant.',
                0,
                15000
            );
            """;
        cmd.Parameters.AddWithValue("$startMs", startAt.ToUnixTimeMilliseconds());
        await cmd.ExecuteNonQueryAsync(ct);
    }

    private sealed class RecordingRelateGraph : IRelateGraph
    {
        private static readonly RelateQueryResult EmptyResult = new([], [], 0, 0, 0, 0, 0, 0, null, false);
        public List<string> Mutations { get; } = [];

        public Task<RelateQueryResult> QueryRead(string cypher, IReadOnlyDictionary<string, object?>? parameters = null, int maxRows = 1000, CancellationToken ct = default)
            => Task.FromResult(EmptyResult);

        public Task<RelateQueryResult> Mutate(string cypher, IReadOnlyDictionary<string, object?>? parameters = null, CancellationToken ct = default)
        {
            Mutations.Add(cypher);
            return Task.FromResult(EmptyResult);
        }

        public Task<RelateQueryResult> QueryBoundedAsync(string cypher, IReadOnlyDictionary<string, object?>? parameters, RelateQueryBounds bounds, CancellationToken ct = default)
            => Task.FromResult(EmptyResult);

        public Task<RelateQueryResult> UpsertNodeAsync(string label, string keyProperty, object keyValue, IReadOnlyDictionary<string, object?>? properties = null, CancellationToken ct = default)
            => Task.FromResult(EmptyResult);

        public Task<RelateQueryResult> UpsertRelationshipAsync(string fromLabel, string fromKeyProperty, object fromKeyValue, string relationshipType, string toLabel, string toKeyProperty, object toKeyValue, IReadOnlyDictionary<string, object?>? properties = null, CancellationToken ct = default)
            => Task.FromResult(EmptyResult);

        public Task<RelateGraphSnapshot> SnapshotAsync(int maxNodes = 250, int maxEdges = 500, CancellationToken ct = default)
            => Task.FromResult(new RelateGraphSnapshot([], [], new Dictionary<string, int>(), false, null));
    }
}
