using System.Globalization;
using IntoChat.OS.Modules.RelateDb;

namespace IntoChat.OS.Modules.AI.Memory;

internal readonly record struct PlaudRecordingRow(long RowId, string? FileId, string? Name, long StartMs, string? SummaryMd, string? Transcript, string? OutlineJson);
internal readonly record struct PlaudSegmentRow(string? FileId, string Type, int Index, string? Speaker, string? Text);
internal readonly record struct PlaudContentRow(string? FileId, string Type, string? Tab, string? Body, string? ItemsJson);

internal sealed class PlaudArchiveSource : IMemoryArchiveSource
{
    public const int DefaultPageSize = 32;
    private const long MatchWindowMs = 10 * 60 * 1000;

    public string Id => ISqliteImporters.PlaudId;
    public string Noun => "recordings";
    public string DefaultOwnerId => "ino/ino-memory-import";
    public int PageSize => DefaultPageSize;

    public bool CanImport(SqliteSchema schema) => schema.HasTable("recordings")
        && schema.ColumnsOf("recordings") is var c
        && (c.Contains("file_id") || c.Contains("id"))
        && (c.Contains("transcript_text") || c.Contains("polished_transcript_text") || c.Contains("primary_summary_md") || c.Contains("summary"));

    public async Task<int> CountAsync(SqliteArchive sql, SqliteSchema schema, CancellationToken ct)
        => (await sql.QueryAsync("SELECT COUNT(*) FROM recordings", static r => (int)r.Int64(0), maxRows: 1, ct: ct).ConfigureAwait(true)).FirstOrDefault();

    public async Task<MemoryArchivePage> ReadPageAsync(SqliteArchive sql, SqliteSchema schema, IRelateGraph? graph, long afterCursor, CancellationToken ct)
    {
        var fetched = await FetchRecordingsAsync(sql, schema, afterCursor, ct).ConfigureAwait(true);
        if (fetched.Length == 0) { return new MemoryArchivePage(afterCursor, 0, false, [], [], []); }
        var (hasMore, rows) = fetched.Length > DefaultPageSize ? (true, fetched[..DefaultPageSize]) : (false, fetched);

        var ids = rows.Select(static r => r.FileId).Where(static id => id is not null).ToArray();
        var ph = string.Join(",", Enumerable.Range(0, ids.Length).Select(static i => $"@p{i}"));
        var segs = schema.HasTable("transcript_segments") && ids.Length > 0
            ? await sql.QueryAsync($"SELECT file_id, content_type, segment_index, speaker, text FROM transcript_segments WHERE file_id IN ({ph}) ORDER BY file_id, segment_index", static r => new PlaudSegmentRow(r.Text(0), r.Text(1) ?? "TRANSCRIPT", (int)r.Int64(2), r.Text(3), r.Text(4)), ids, 100_000, ct).ConfigureAwait(true) : [];
        var contents = schema.HasTable("content_objects") && ids.Length > 0
            ? await sql.QueryAsync($"SELECT file_id, content_type, note_tab_name, text_content, items_json FROM content_objects WHERE file_id IN ({ph}) AND (text_content IS NOT NULL OR items_json IS NOT NULL)", static r => new PlaudContentRow(r.Text(0), r.Text(1) ?? string.Empty, r.Text(2), r.Raw(3), r.Raw(4)), ids, 4_096, ct).ConfigureAwait(true) : [];
        var meetings = await QueryCandidateMeetingsAsync(graph, rows, ct).ConfigureAwait(true);

        var (items, entities, links) = ProjectPage(rows, segs, contents, meetings);
        return new MemoryArchivePage(rows[^1].RowId, rows.Length, hasMore, items, entities, links);
    }

    private static Task<PlaudRecordingRow[]> FetchRecordingsAsync(SqliteArchive sql, SqliteSchema schema, long afterCursor, CancellationToken ct)
    {
        var recCols = schema.ColumnsOf("recordings");
        var transcriptExpr = recCols.Contains("polished_transcript_text") && recCols.Contains("transcript_text")
            ? "COALESCE(NULLIF(polished_transcript_text, ''), transcript_text)"
            : schema.SelectOrNull("recordings", "polished_transcript_text", "transcript_text", "transcript");
        var cols = string.Join(", ", "rowid", schema.SelectOrNull("recordings", "file_id", "id"), schema.SelectOrEmpty("recordings", "name", "title"),
            schema.SelectOrNull("recordings", "start_at_ms", "start_ms", "created_at_ms"), schema.SelectOrNull("recordings", "primary_summary_md", "summary"),
            transcriptExpr, schema.SelectOrNull("recordings", "outline_json"));

        return sql.QueryAsync($"SELECT {cols} FROM recordings WHERE rowid > @p0 ORDER BY rowid LIMIT @p1",
            static r => new PlaudRecordingRow(r.Int64(0), r.Text(1), r.Text(2), r.Int64(3), r.Raw(4), r.Raw(5), r.Raw(6)),
            [afterCursor.ToString(CultureInfo.InvariantCulture), (DefaultPageSize + 1).ToString(CultureInfo.InvariantCulture)], DefaultPageSize + 1, ct);
    }

    private static async Task<(long AtMs, string? EventId, string? Title)[]> QueryCandidateMeetingsAsync(IRelateGraph? graph, PlaudRecordingRow[] rows, CancellationToken ct)
    {
        if (graph is null) { return []; }
        try
        {
            var starts = rows.Select(static r => r.StartMs).ToArray();
            var res = await graph.QueryRead("MATCH (m:Meeting) WHERE m.startAtMs >= $lo AND m.startAtMs <= $hi RETURN m.eventId AS id, m.title AS title, m.startAtMs AS at",
                new Dictionary<string, object?> { ["lo"] = starts.Min() - MatchWindowMs, ["hi"] = starts.Max() + MatchWindowMs }, 500, ct).ConfigureAwait(true);
            return res.Succeeded ? [.. res.Rows.Select(static m => (MemoryArchiveProjections.ParseLong(m["at"]?.ToString()), m["id"]?.ToString(), m["title"]?.ToString()))] : [];
        }
        catch (Exception ex) when (ex is not OperationCanceledException) { return []; }
    }

    private static (MemoryBatchItem[] Items, MemoryEntity[] Entities, MemoryLink[] Links) ProjectPage(
        PlaudRecordingRow[] rows, PlaudSegmentRow[] segs, PlaudContentRow[] contents, (long AtMs, string? EventId, string? Title)[] meetings)
    {
        var segLookup = segs.Where(static s => s.FileId is not null && s.Text is not null).ToLookup(static s => s.FileId!, StringComparer.Ordinal);
        var contentLookup = contents.Where(static c => c.FileId is not null).ToLookup(static c => c.FileId!, StringComparer.Ordinal);
        var (items, entities, links) = (new List<MemoryBatchItem>(rows.Length), new Dictionary<string, MemoryEntity>(StringComparer.Ordinal), new HashSet<MemoryLink>());
        foreach (var rec in rows.Where(static r => r.FileId is not null))
        {
            ProjectRecording(rec, segLookup[rec.FileId!], contentLookup[rec.FileId!], meetings, items, entities, links);
        }
        return ([.. items], [.. entities.Values], [.. links]);
    }

    private static void ProjectRecording(
        PlaudRecordingRow rec, IEnumerable<PlaudSegmentRow> segs, IEnumerable<PlaudContentRow> contents, (long AtMs, string? EventId, string? Title)[] meetings,
        List<MemoryBatchItem> items, Dictionary<string, MemoryEntity> entities, HashSet<MemoryLink> links)
    {
        var (fileId, at) = (rec.FileId!, DateTimeOffset.FromUnixTimeMilliseconds(rec.StartMs));
        var matched = meetings.Where(m => !string.IsNullOrWhiteSpace(m.EventId) && Math.Abs(m.AtMs - rec.StartMs) <= MatchWindowMs).OrderBy(m => Math.Abs(m.AtMs - rec.StartMs)).FirstOrDefault();
        var title = rec.Name ?? matched.Title ?? "(recording)";
        var (summaryMd, topics, highlights) = MemoryArchiveProjections.ExtractPlaudContent(rec.SummaryMd, rec.OutlineJson, contents.Select(static c => (c.Type, c.Tab, c.Body, c.ItemsJson)));
        var (utterances, speakers) = MemoryArchiveProjections.CoalesceBoundedTranscript(SelectSegments(segs), rec.Transcript, at);
        var names = speakers.Select(static s => s.Name).ToArray();
        var header = names.Length > 0 ? $"[{at:yyyy-MM-dd HH:mm}Z | {matched.Title ?? title} | {string.Join(", ", names)}]" : $"[{at:yyyy-MM-dd HH:mm}Z | {matched.Title ?? title}]";
        var summaryText = !string.IsNullOrWhiteSpace(summaryMd) ? $"{header}\n{summaryMd}" : (utterances.Length > 0 ? $"{header}\n{utterances[0].Text}" : title);
        var tasks = MemoryArchiveProjections.ExtractMarkdownOwnerAndTaskItems(summaryMd);

        items.Add(new($"plaud:{fileId}", new(MemoryEntryKind.PlaudRecording, MemoryTrustLevel.ImportedHistory, title, summaryText, at,
            SourceRef: fileId, MeetingEventRef: matched.EventId, RecordingFileId: fileId, Participants: names.Length > 0 ? names : null,
            ActionItems: [.. tasks.Select(static a => string.IsNullOrWhiteSpace(a.Assignee) ? a.Text : $"{a.Assignee}: {a.Text}")], Topics: topics, Transcript: utterances)));
        ProjectRecordingGraph(fileId, title, rec.StartMs, at, summaryMd, matched.EventId, speakers, topics, tasks, highlights, entities, links);
    }

    private static void ProjectRecordingGraph(
        string fileId, string title, long startMs, DateTimeOffset at, string summaryMd, string? matchedEventId,
        MemoryParticipantRef[] speakers, string[] topics, (string? Assignee, string Text)[] tasks, string[] highlights,
        Dictionary<string, MemoryEntity> entities, HashSet<MemoryLink> links)
    {
        entities[$"Recording:{fileId}"] = new("Recording", "fileId", fileId, new Dictionary<string, object?> { ["title"] = title, ["startAtMs"] = startMs, ["startAt"] = at.ToString("O"), ["summary"] = summaryMd.Length > 1200 ? summaryMd[..1200] : summaryMd });
        if (!string.IsNullOrWhiteSpace(matchedEventId)) { links.Add(new("Recording", "fileId", fileId, "RECORDING_OF", "Meeting", "eventId", matchedEventId!)); }
        foreach (var sp in speakers) { IMemoryArchiveSource.UpsertPerson(entities, sp); links.Add(new("Person", "key", sp.Key, "SPOKE_IN", "Recording", "fileId", fileId)); }
        foreach (var t in topics) { entities[$"Topic:{t}"] = new("Topic", "name", t); links.Add(new("Recording", "fileId", fileId, "COVERS_TOPIC", "Topic", "name", t)); }
        foreach (var (assignee, text) in tasks)
        {
            var aid = MemoryArchiveProjections.HashId("action", fileId, assignee ?? string.Empty, text);
            entities[$"ActionItem:{aid}"] = new("ActionItem", "id", aid, new Dictionary<string, object?> { ["text"] = text, ["status"] = "open", ["owner"] = assignee });
            links.Add(new("Recording", "fileId", fileId, "PRODUCED_ACTION", "ActionItem", "id", aid));
            if (MemoryArchiveProjections.TryParseParticipant(assignee) is { } ap) { IMemoryArchiveSource.UpsertPerson(entities, ap); links.Add(new("ActionItem", "id", aid, "ASSIGNED_TO", "Person", "key", ap.Key)); }
        }
        foreach (var hl in highlights) { var hid = MemoryArchiveProjections.HashId("highlight", fileId, hl); entities[$"Highlight:{hid}"] = new("Highlight", "id", hid, new Dictionary<string, object?> { ["text"] = hl }); links.Add(new("Recording", "fileId", fileId, "HAS_HIGHLIGHT", "Highlight", "id", hid)); }
    }

    private static RawTranscriptSegment[] SelectSegments(IEnumerable<PlaudSegmentRow> segs) => segs.ToArray() is var a && a.Any(static s => string.Equals(s.Type, "POLISHED_TRANSCRIPT", StringComparison.OrdinalIgnoreCase))
        ? [.. a.Where(static s => string.Equals(s.Type, "POLISHED_TRANSCRIPT", StringComparison.OrdinalIgnoreCase)).Select(static s => new RawTranscriptSegment(s.Index, s.Speaker, s.Text!))]
        : [.. a.Select(static s => new RawTranscriptSegment(s.Index, s.Speaker, s.Text!))];
}
