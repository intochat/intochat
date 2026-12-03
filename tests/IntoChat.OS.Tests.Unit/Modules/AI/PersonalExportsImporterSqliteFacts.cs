using IntoChat.OS.Modules.AI.Memory;
using Microsoft.Data.Sqlite;
using Xunit;

namespace IntoChat.OS.Tests.Unit.Modules.AI;

public sealed class PersonalExportsImporterSqliteFacts
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task ImportSqliteAsyncReadsRealCalendarAndPlaudDatabasesAndChunksIdempotently()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), "intochat-sqlite-import-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDir);
        var calPath = Path.Combine(tempDir, "calendar.sqlite");
        var plaudPath = Path.Combine(tempDir, "plaud.sqlite");
        var vecDir = Path.Combine(tempDir, "vectors");

        try
        {
            await CreateSampleCalendarDbAsync(calPath);
            await CreateSamplePlaudDbAsync(plaudPath);

            var index = new LocalHybridVectorMemoryIndex(vecDir);
            var importer = new PersonalExportsImporter(index);

            var report1 = await importer.ImportSqliteAsync("owner", calPath, plaudPath, ct: Ct);
            Assert.Equal(1, report1.MeetingsProcessed);
            Assert.Equal(1, report1.RecordingsProcessed);
            Assert.Equal(1, report1.MatchedRecordings);
            Assert.Equal(1, report1.SummaryVectorsUpserted);
            Assert.True(report1.TranscriptChunksUpserted >= 2, "Long transcript should split into multiple chunks.");
            Assert.Single(report1.ActionItems);
            Assert.Equal("@Jeff", report1.ActionItems[0].Owner);

            // Second run must be idempotent (same deterministic IDs, no duplicate search hits).
            var report2 = await importer.ImportSqliteAsync("owner", calPath, plaudPath, ct: Ct);
            Assert.Equal(report1.TranscriptChunksUpserted, report2.TranscriptChunksUpserted);

            var hits = await index.SearchAsync("owner", new PersonalMemorySearchRequest("RelateDB Cypher", Limit: 10), Ct);
            Assert.NotEmpty(hits);
        }
        finally
        {
            SqliteConnection.ClearAllPools();
            if (Directory.Exists(tempDir)) { Directory.Delete(tempDir, recursive: true); }
        }
    }

    private static async Task CreateSampleCalendarDbAsync(string path)
    {
        await using var conn = new SqliteConnection($"Data Source={path}");
        await conn.OpenAsync(Ct);
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            CREATE TABLE events (event_id TEXT, calendar_id TEXT, title TEXT, description TEXT, start_at TEXT, end_at TEXT);
            CREATE TABLE event_attendees (event_id TEXT, display_name TEXT, email TEXT);
            INSERT INTO events VALUES ('ev-1_20260301T100000Z', 'work', 'Architecture Sync', 'Discuss RelateDB', '2026-03-01T10:00:00Z', '2026-03-01T11:00:00Z');
            INSERT INTO event_attendees VALUES ('ev-1_20260301T100000Z', 'Jeff', 'jeff@muncly.com');
            """;
        await cmd.ExecuteNonQueryAsync(Ct);
    }

    private static async Task CreateSamplePlaudDbAsync(string path)
    {
        var startMs = new DateTimeOffset(2026, 3, 1, 10, 2, 0, TimeSpan.Zero).ToUnixTimeMilliseconds();
        await using var conn = new SqliteConnection($"Data Source={path}");
        await conn.OpenAsync(Ct);
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = $"""
            CREATE TABLE recordings (file_id TEXT, title TEXT, start_at_ms INTEGER, created_at_ms INTEGER, language TEXT);
            CREATE TABLE content_objects (file_id TEXT, content_text TEXT);
            CREATE TABLE transcript_segments (file_id TEXT, segment_type TEXT, speaker TEXT, text TEXT, start_ms INTEGER, end_ms INTEGER);
            INSERT INTO recordings VALUES ('plaud-1', 'Architecture Sync', {startMs}, {startMs + 60000}, 'en');
            INSERT INTO content_objects VALUES ('plaud-1', '## Action Items' || char(10) || '### @Jeff' || char(10) || '- Ship RelateDB Cypher 25 importer');
            """;
        await cmd.ExecuteNonQueryAsync(Ct);

        for (var i = 0; i < 30; i++)
        {
            await using var segCmd = conn.CreateCommand();
            segCmd.CommandText = "INSERT INTO transcript_segments VALUES ('plaud-1', 'POLISHED_TRANSCRIPT', 'Jeff', $txt, $s, $e)";
            segCmd.Parameters.AddWithValue("$txt", $"Segment {i}: Discussing RelateDB Cypher 25 graph batching and Qdrant vector indexing in detail for IntoChat OS.");
            segCmd.Parameters.AddWithValue("$s", i * 1000L);
            segCmd.Parameters.AddWithValue("$e", (i + 1) * 1000L);
            await segCmd.ExecuteNonQueryAsync(Ct);
        }
    }
}
