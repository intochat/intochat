using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace IntoChat.OS.Modules.AI.Memory;

public sealed record CalendarEventExport(
    string EventId,
    string CalendarId,
    string Title,
    string? Description,
    DateTimeOffset StartAt,
    DateTimeOffset EndAt,
    string[] Attendees);

public sealed record PlaudRecordingExport(
    string FileId,
    string Title,
    long StartAtMs,
    long CreatedAtMs,
    string? SummaryMarkdown,
    string? Language,
    PlaudSegmentExport[] Segments);

public sealed record PlaudSegmentExport(
    string SegmentType,
    string? Speaker,
    string? Text,
    long StartMs,
    long EndMs);

public sealed record ExtractedActionItem(
    string Owner,
    string Text,
    string SourceRecordingFileId,
    string? MatchedMeetingEventId);

public sealed record PersonalExportsImportReport(
    int MeetingsProcessed,
    int RecordingsProcessed,
    int MatchedRecordings,
    int SummaryVectorsUpserted,
    int TranscriptChunksUpserted,
    ExtractedActionItem[] ActionItems);

/// <summary>
/// Idempotent Calendar + Plaud personal memory importer:
/// - Matches recordings strictly on <c>StartAtMs</c> (avoiding BLE <c>CreatedAtMs</c> lag) within ±10 min of Calendar meetings.
/// - Prefers <c>POLISHED_TRANSCRIPT</c> over <c>TRANSCRIPT</c> per <c>file_id</c> (never indexing both).
/// - Recovers recurring <c>MeetingSeries</c> by stripping <c>_YYYYMMDDTHHMMSSZ</c> suffixes.
/// - Extracts bilingual EN + RU action items and explicit <c>### @Owner</c> subheadings.
/// - Uses deterministic SHA-256 document IDs so re-running produces 0 duplicates.
/// </summary>
public sealed partial class PersonalExportsImporter(IVectorMemoryIndex vectorIndex)
{
    private static readonly TimeSpan MatchTolerance = TimeSpan.FromMinutes(10);

    public async Task<PersonalExportsImportReport> ImportAsync(
        string brainId,
        IReadOnlyList<CalendarEventExport> calendarEvents,
        IReadOnlyList<PlaudRecordingExport> recordings,
        CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(brainId);
        ArgumentNullException.ThrowIfNull(calendarEvents);
        ArgumentNullException.ThrowIfNull(recordings);

        var matchedRecordings = 0;
        var summaryCount = 0;
        var chunkCount = 0;
        var actionItems = new List<ExtractedActionItem>();

        foreach (var rec in recordings)
        {
            var recStart = DateTimeOffset.FromUnixTimeMilliseconds(rec.StartAtMs);
            var matchedMeeting = FindClosestMeeting(recStart, calendarEvents);
            if (matchedMeeting is not null)
            {
                matchedRecordings++;
            }

            var participants = matchedMeeting?.Attendees ?? [];
            var header = $"[{recStart:yyyy-MM-dd HH:mm}Z | {matchedMeeting?.Title ?? rec.Title} | {rec.FileId} | {string.Join(", ", participants)}]";

            if (!string.IsNullOrWhiteSpace(rec.SummaryMarkdown))
            {
                var summaryId = DeterministicId(brainId, "summary", rec.FileId);
                await vectorIndex.UpsertAsync(brainId, IVectorMemoryIndex.EpisodicSummariesCollection, new VectorMemoryDocument(
                    Id: summaryId,
                    Kind: "recording_summary",
                    Title: rec.Title,
                    Text: $"{header}\n{rec.SummaryMarkdown}",
                    OccurredAt: recStart,
                    RecordingFileId: rec.FileId,
                    MeetingEventRef: matchedMeeting?.EventId,
                    Participants: participants,
                    Language: rec.Language), ct).ConfigureAwait(false);
                summaryCount++;

                actionItems.AddRange(ExtractActionItems(rec.SummaryMarkdown, rec.FileId, matchedMeeting?.EventId));
            }

            var preferredSegments = SelectPreferredTranscriptSegments(rec.Segments);
            if (preferredSegments.Length > 0)
            {
                var chunkText = string.Join("\n", preferredSegments.Select(static s =>
                    string.IsNullOrWhiteSpace(s.Speaker) ? s.Text : $"{s.Speaker}: {s.Text}"));
                var chunkId = DeterministicId(brainId, "transcript", rec.FileId, "0");
                await vectorIndex.UpsertAsync(brainId, IVectorMemoryIndex.TranscriptChunksCollection, new VectorMemoryDocument(
                    Id: chunkId,
                    Kind: "transcript_chunk",
                    Title: rec.Title,
                    Text: $"{header}\n{chunkText}",
                    OccurredAt: recStart,
                    RecordingFileId: rec.FileId,
                    MeetingEventRef: matchedMeeting?.EventId,
                    Participants: participants,
                    Language: rec.Language), ct).ConfigureAwait(false);
                chunkCount++;
            }
        }

        return new PersonalExportsImportReport(
            MeetingsProcessed: calendarEvents.Count,
            RecordingsProcessed: recordings.Count,
            MatchedRecordings: matchedRecordings,
            SummaryVectorsUpserted: summaryCount,
            TranscriptChunksUpserted: chunkCount,
            ActionItems: [.. actionItems]);
    }

    public static string RecoverSeriesKey(string eventId)
        => RecurrenceSuffixRegex().Replace(eventId, string.Empty);

    public static PlaudSegmentExport[] SelectPreferredTranscriptSegments(IReadOnlyList<PlaudSegmentExport> segments)
    {
        var polished = segments
            .Where(static s => string.Equals(s.SegmentType, "POLISHED_TRANSCRIPT", StringComparison.OrdinalIgnoreCase) && !string.IsNullOrWhiteSpace(s.Text))
            .ToArray();
        if (polished.Length > 0) { return polished; }

        return segments
            .Where(static s => string.Equals(s.SegmentType, "TRANSCRIPT", StringComparison.OrdinalIgnoreCase) && !string.IsNullOrWhiteSpace(s.Text))
            .ToArray();
    }

    public static ExtractedActionItem[] ExtractActionItems(string markdown, string recordingFileId, string? meetingEventId)
    {
        var items = new List<ExtractedActionItem>();
        var currentOwner = "Unassigned";
        var inActionSection = false;

        foreach (var rawLine in markdown.Split('\n'))
        {
            var line = rawLine.Trim();
            if (line.Length == 0) { continue; }

            if (line.StartsWith('#'))
            {
                var heading = line.TrimStart('#').Trim();
                if (heading.StartsWith('@'))
                {
                    currentOwner = heading.Split(' ', 2)[0];
                    inActionSection = true;
                    continue;
                }

                inActionSection = heading.Contains("Action Items", StringComparison.OrdinalIgnoreCase)
                    || heading.Contains("Next Move", StringComparison.OrdinalIgnoreCase)
                    || heading.Contains("Следующие шаги", StringComparison.OrdinalIgnoreCase)
                    || heading.Contains("План действий", StringComparison.OrdinalIgnoreCase)
                    || heading.Contains("Итог", StringComparison.OrdinalIgnoreCase);
                continue;
            }

            if (inActionSection && (line.StartsWith("- ", StringComparison.Ordinal) || line.StartsWith("* ", StringComparison.Ordinal)))
            {
                var text = line[2..].Trim();
                if (text.Length > 0)
                {
                    items.Add(new ExtractedActionItem(currentOwner, text, recordingFileId, meetingEventId));
                }
            }
        }

        return [.. items];
    }

    private static CalendarEventExport? FindClosestMeeting(DateTimeOffset recStart, IReadOnlyList<CalendarEventExport> events)
    {
        CalendarEventExport? best = null;
        var bestDelta = MatchTolerance;
        foreach (var ev in events)
        {
            var delta = (ev.StartAt - recStart).Duration();
            if (delta <= bestDelta)
            {
                bestDelta = delta;
                best = ev;
            }
        }
        return best;
    }

    private static string DeterministicId(params string[] parts)
    {
        var bytes = SHA256.HashData(Encoding.UTF8.GetBytes(string.Join('|', parts)));
        return Convert.ToHexString(bytes[..16]).ToLowerInvariant();
    }

    [GeneratedRegex(@"_\d{8}T\d{6}Z$", RegexOptions.CultureInvariant)]
    private static partial Regex RecurrenceSuffixRegex();
}
