using IntoChat.OS.Modules.AI.Memory;

namespace IntoChat.OS.Tests.Unit.Modules.AI.Memory;

public sealed class PersonalExportsImporterFacts
{
    [Fact]
    public async Task ImporterIsIdempotentDeduplicatesTranscriptsLinksStartAtMsAndExtractsBilingualActions()
    {
        var ct = TestContext.Current.CancellationToken;
        var index = new LocalHybridVectorMemoryIndex();
        var importer = new PersonalExportsImporter(index);

        var meetingStart = DateTimeOffset.Parse("2026-06-10T14:00:00Z");
        var events = new[]
        {
            new CalendarEventExport(
                EventId: "evt_weekly_20260610T140000Z",
                CalendarId: "primary",
                Title: "Weekly Architecture Sync",
                Description: "Sync with Jeff and Vlad",
                StartAt: meetingStart,
                EndAt: meetingStart.AddHours(1),
                Attendees: ["jeff@muncly.com", "vlad@intochat.com"]),
        };

        var recordings = new[]
        {
            new PlaudRecordingExport(
                FileId: "plaud-rec-42",
                Title: "Weekly Sync Recording",
                StartAtMs: meetingStart.AddMinutes(3).ToUnixTimeMilliseconds(),
                CreatedAtMs: meetingStart.AddHours(5).ToUnixTimeMilliseconds(),
                SummaryMarkdown: """
                    ## Следующие шаги
                    ### @Влад
                    - Подключить Qdrant для поиска памяти
                    ### @Jeff
                    - Review M4 milestones
                    """,
                Language: "ru",
                Segments:
                [
                    new PlaudSegmentExport("TRANSCRIPT", "S1", "Raw noisy text", 0, 1000),
                    new PlaudSegmentExport("POLISHED_TRANSCRIPT", "Влад", "Чистый текст про Qdrant", 0, 1000),
                ]),
        };

        var first = await importer.ImportAsync("brain-1", events, recordings, ct);
        var second = await importer.ImportAsync("brain-1", events, recordings, ct);

        Assert.Equal(1, first.MatchedRecordings);
        Assert.Equal(1, second.MatchedRecordings);
        Assert.Equal("evt_weekly", PersonalExportsImporter.RecoverSeriesKey("evt_weekly_20260610T140000Z"));
        Assert.Equal(2, first.ActionItems.Length);
        Assert.Contains(first.ActionItems, a => a.Owner == "@Влад" && a.Text.Contains("Qdrant"));
        Assert.Contains(first.ActionItems, a => a.Owner == "@Jeff" && a.Text.Contains("M4"));

        // Verify POLISHED_TRANSCRIPT was preferred over raw TRANSCRIPT and zero duplicates exist after 2 runs
        var hits = await index.SearchAsync("brain-1", new PersonalMemorySearchRequest("Qdrant"), ct);
        Assert.Equal(2, hits.Length); // 1 summary + 1 polished transcript chunk
        Assert.DoesNotContain(hits, h => h.Snippet.Contains("Raw noisy text"));
    }
}
