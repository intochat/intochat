using IntoChat.OS.Modules.AI.Memory;

namespace IntoChat.OS.Tests.Unit.Modules.AI.Memory;

public sealed class PersonalMemoryFacts
{
    [Fact]
    public async Task HybridVectorIndexRecallsBilingualEnglishAndRussianWithExactDateWindow()
    {
        var ct = TestContext.Current.CancellationToken;
        var index = new LocalHybridVectorMemoryIndex();
        await index.UpsertAsync("brain-1", IVectorMemoryIndex.EpisodicSummariesCollection, new VectorMemoryDocument(
            Id: "rec-1",
            Kind: "meeting_summary",
            Title: "Q2 Roadmap Sync with Jeff",
            Text: "Discussed Q2 architecture milestones and Plaud voice transcript ingestion.",
            OccurredAt: DateTimeOffset.Parse("2026-05-14T10:00:00Z"),
            RecordingFileId: "plaud-001",
            Participants: ["Jeff", "Vlad"],
            Language: "en"), ct);

        await index.UpsertAsync("brain-1", IVectorMemoryIndex.TranscriptChunksCollection, new VectorMemoryDocument(
            Id: "rec-2",
            Kind: "transcript_chunk",
            Title: "Созвон по архитектуре",
            Text: "Обсудили интеграцию Qdrant и гибридный поиск памяти для Влада.",
            OccurredAt: DateTimeOffset.Parse("2026-09-20T15:30:00Z"),
            RecordingFileId: "plaud-002",
            Participants: ["Влад", "Petra"],
            Language: "ru"), ct);

        // Historical May query (zero 14-day decay penalty)
        var enHits = await index.SearchAsync("brain-1", new PersonalMemorySearchRequest(
            Query: "Plaud voice architecture",
            FromIso: "2026-05-01T00:00:00Z",
            ToIso: "2026-05-31T23:59:59Z"), ct);
        Assert.Single(enHits);
        Assert.Equal("rec-1", enHits[0].Id);

        // Russian Cyrillic query
        var ruHits = await index.SearchAsync("brain-1", new PersonalMemorySearchRequest(
            Query: "гибридный поиск Qdrant",
            Person: "Влад"), ct);
        Assert.Single(ruHits);
        Assert.Equal("rec-2", ruHits[0].Id);
    }
}
