using System.Globalization;
using System.Text;
using IntoChat.Sdk.Memory;
using IntoChat.Sdk.Storage;
using Microsoft.Data.Sqlite;

namespace IntoChat.Software.Memory.Internal;

internal sealed record ImportedMemoryRecord(
    string CanonicalKey,
    string Kind,
    string Title,
    string Body,
    string MediaType,
    DateTimeOffset? OccurredAt);

internal sealed record MeetingImportResult(
    bool Succeeded,
    string SourceKind,
    int ImportedCount,
    int DeduplicatedCount,
    int SkippedCancelledCount,
    ImportedMemoryRecord[] Records,
    string Message);

/// <summary>
/// Imports meeting history from standard <c>.ics</c> (iCalendar) exports, <c>calendar.sqlite</c>,
/// and <c>plaud.sqlite</c> archives into <see cref="IMemory"/> with canonical <c>cal:{eventId}</c>
/// and <c>plaud:{recordingId}</c> keys so OAuth sync and file imports never create duplicates.
/// </summary>
internal static class MeetingArchiveImporter
{
    public static async Task<MeetingImportResult> ImportBytesAsync(
        string fileName,
        byte[] bytes,
        IMemory? memory = null,
        string? declaredMediaType = null,
        CancellationToken ct = default)
    {
        var validation = MemoryAttachmentValidator.Validate(fileName, bytes, declaredMediaType);
        if (!validation.IsValid)
        {
            return new MeetingImportResult(false, "invalid", 0, 0, 0, [], validation.ErrorMessage ?? "Invalid file.");
        }

        if (string.Equals(validation.MediaType, MemoryAttachmentValidator.CalendarMediaType, StringComparison.OrdinalIgnoreCase))
        {
            var text = DecodeUtf8WithoutBom(bytes);
            var (records, skippedCancelled) = ParseIcsEvents(text, Path.GetFileNameWithoutExtension(fileName));
            return await PersistRecordsAsync("ics", fileName, records, skippedCancelled, memory, ct);
        }

        var tempPath = Path.Combine(Path.GetTempPath(), $"intochat-import-{Guid.NewGuid():N}.sqlite");
        try
        {
            await File.WriteAllBytesAsync(tempPath, bytes, ct);
            return await ImportSqliteFileAsync(tempPath, fileName, memory, ct);
        }
        finally
        {
            try
            {
                if (File.Exists(tempPath))
                {
                    File.Delete(tempPath);
                }
            }
            catch (IOException)
            {
            }
        }
    }

    public static async Task<MeetingImportResult> ImportFileAsync(
        string filePath,
        IMemory? memory = null,
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(filePath) || !File.Exists(filePath))
        {
            return new MeetingImportResult(
                false,
                "missing",
                0,
                0,
                0,
                [],
                $"File not found: '{filePath}'. Select an existing .ics, calendar.sqlite, or plaud.sqlite file.");
        }

        var fileName = Path.GetFileName(filePath);
        var bytes = await File.ReadAllBytesAsync(filePath, ct);
        return await ImportBytesAsync(fileName, bytes, memory, ct: ct);
    }

    internal static (ImportedMemoryRecord[] Records, int SkippedCancelled) ParseIcsEvents(string icsText, string defaultCalendarName)
    {
        var lines = UnfoldIcsLines(icsText);
        var calendarName = string.IsNullOrWhiteSpace(defaultCalendarName) ? "Imported Calendar" : defaultCalendarName;
        var records = new List<ImportedMemoryRecord>();
        var seenKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var skippedCancelled = 0;

        var inEvent = false;
        string? uid = null;
        string? summary = null;
        string? description = null;
        string? location = null;
        string? status = null;
        string? organizer = null;
        string? recurrence = null;
        DateTimeOffset? startUtc = null;
        DateTimeOffset? endUtc = null;
        var attendees = new List<string>();
        var eventIndex = 0;

        foreach (var line in lines)
        {
            if (line.Equals("BEGIN:VEVENT", StringComparison.OrdinalIgnoreCase))
            {
                inEvent = true;
                uid = null;
                summary = null;
                description = null;
                location = null;
                status = null;
                organizer = null;
                recurrence = null;
                startUtc = null;
                endUtc = null;
                attendees.Clear();
                continue;
            }

            if (line.Equals("END:VEVENT", StringComparison.OrdinalIgnoreCase))
            {
                if (inEvent)
                {
                    inEvent = false;
                    eventIndex++;
                    if (string.Equals(status, "CANCELLED", StringComparison.OrdinalIgnoreCase))
                    {
                        skippedCancelled++;
                        continue;
                    }

                    var eventId = !string.IsNullOrWhiteSpace(uid)
                        ? uid.Trim()
                        : $"ics-{eventIndex.ToString(CultureInfo.InvariantCulture)}";
                    var canonicalKey = $"cal:{eventId}";
                    if (!seenKeys.Add(canonicalKey))
                    {
                        continue;
                    }

                    var title = string.IsNullOrWhiteSpace(summary) ? "(Untitled meeting)" : UnescapeIcsText(summary);
                    var body = FormatMeetingBody(
                        title,
                        calendarName,
                        startUtc,
                        endUtc,
                        location is not null ? UnescapeIcsText(location) : null,
                        recurrence,
                        organizer,
                        attendees,
                        description is not null ? UnescapeIcsText(description) : null);

                    records.Add(new ImportedMemoryRecord(
                        CanonicalKey: canonicalKey,
                        Kind: "meeting",
                        Title: title,
                        Body: body,
                        MediaType: MemoryAttachmentValidator.CalendarMediaType,
                        OccurredAt: startUtc));
                }

                continue;
            }

            var colon = line.IndexOf(':');
            if (colon <= 0)
            {
                continue;
            }

            var keyPart = line[..colon];
            var value = line[(colon + 1)..];
            var semi = keyPart.IndexOf(';');
            var propName = (semi >= 0 ? keyPart[..semi] : keyPart).Trim().ToUpperInvariant();
            var paramsPart = semi >= 0 ? keyPart[(semi + 1)..] : string.Empty;

            if (!inEvent)
            {
                if (propName == "X-WR-CALNAME" && !string.IsNullOrWhiteSpace(value))
                {
                    calendarName = UnescapeIcsText(value.Trim());
                }

                continue;
            }

            switch (propName)
            {
                case "UID":
                    uid = value.Trim();
                    break;
                case "SUMMARY":
                    summary = value.Trim();
                    break;
                case "DESCRIPTION":
                    description = value.Trim();
                    break;
                case "LOCATION":
                    location = value.Trim();
                    break;
                case "STATUS":
                    status = value.Trim();
                    break;
                case "DTSTART":
                    startUtc = TryParseIcsDate(value.Trim());
                    break;
                case "DTEND":
                    endUtc = TryParseIcsDate(value.Trim());
                    break;
                case "RRULE":
                case "RECURRENCE-ID":
                    recurrence ??= value.Trim();
                    break;
                case "ORGANIZER":
                    organizer = FormatIcsPerson(paramsPart, value);
                    break;
                case "ATTENDEE":
                    var person = FormatIcsPerson(paramsPart, value);
                    if (!string.IsNullOrWhiteSpace(person))
                    {
                        attendees.Add(person);
                    }

                    break;
            }
        }

        return ([.. records], skippedCancelled);
    }

    private static async Task<MeetingImportResult> ImportSqliteFileAsync(
        string dbPath,
        string displayFileName,
        IMemory? memory,
        CancellationToken ct)
    {
        var csb = new SqliteConnectionStringBuilder
        {
            DataSource = dbPath,
            Mode = SqliteOpenMode.ReadOnly,
            Pooling = false,
        };

        await using var conn = new SqliteConnection(csb.ToString());
        try
        {
            await conn.OpenAsync(ct);
        }
        catch (SqliteException ex)
        {
            return new MeetingImportResult(
                false,
                "sqlite-invalid",
                0,
                0,
                0,
                [],
                $"Could not open '{displayFileName}' as a SQLite database: {ex.Message}. Expected calendar.sqlite or plaud.sqlite.");
        }

        var tables = await ListTablesAsync(conn, ct);
        if (tables.Contains("events"))
        {
            var (records, skippedCancelled) = await ReadCalendarSqliteAsync(conn, displayFileName, ct);
            return await PersistRecordsAsync("calendar.sqlite", displayFileName, records, skippedCancelled, memory, ct);
        }

        if (tables.Contains("recordings"))
        {
            var records = await ReadPlaudSqliteAsync(conn, ct);
            return await PersistRecordsAsync("plaud.sqlite", displayFileName, records, 0, memory, ct);
        }

        return new MeetingImportResult(
            false,
            "sqlite-unrecognized",
            0,
            0,
            0,
            [],
            $"Unrecognized SQLite schema in '{displayFileName}'. Expected calendar.sqlite (with an 'events' table), plaud.sqlite (with a 'recordings' table), or a standard .ics calendar export.");
    }

    private static async Task<HashSet<string>> ListTablesAsync(SqliteConnection conn, CancellationToken ct)
    {
        var tables = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT name FROM sqlite_master WHERE type = 'table'";
        await using var reader = await cmd.ExecuteReaderAsync(ct);
        while (await reader.ReadAsync(ct))
        {
            if (!reader.IsDBNull(0))
            {
                tables.Add(reader.GetString(0));
            }
        }

        return tables;
    }

    private static async Task<HashSet<string>> ListColumnsAsync(SqliteConnection conn, string tableName, CancellationToken ct)
    {
        var cols = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = $"PRAGMA table_info({tableName})";
        await using var reader = await cmd.ExecuteReaderAsync(ct);
        while (await reader.ReadAsync(ct))
        {
            if (!reader.IsDBNull(1))
            {
                cols.Add(reader.GetString(1));
            }
        }

        return cols;
    }

    private static async Task<(ImportedMemoryRecord[] Records, int SkippedCancelled)> ReadCalendarSqliteAsync(
        SqliteConnection conn,
        string fileName,
        CancellationToken ct)
    {
        var cols = await ListColumnsAsync(conn, "events", ct);
        var idCol = PickColumn(cols, "event_ref", "event_id", "id");
        var summaryCol = PickColumn(cols, "summary", "title");
        var descCol = PickColumn(cols, "description", "notes");
        var locCol = PickColumn(cols, "location");
        var statusCol = PickColumn(cols, "status");
        var calCol = PickColumn(cols, "calendar_name", "calendar_id");
        var startMsCol = PickColumn(cols, "start_ms");
        var endMsCol = PickColumn(cols, "end_ms");
        var organizerCol = PickColumn(cols, "organizer_email", "organizer");
        var attendeesCol = PickColumn(cols, "attendees", "participants");
        var seriesCol = PickColumn(cols, "recurring_event_id", "series_id");

        await using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT * FROM events";
        await using var reader = await cmd.ExecuteReaderAsync(ct);

        var records = new List<ImportedMemoryRecord>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var skippedCancelled = 0;
        var rowIndex = 0;

        while (await reader.ReadAsync(ct))
        {
            rowIndex++;
            var status = ReadOptionalString(reader, statusCol);
            if (string.Equals(status, "cancelled", StringComparison.OrdinalIgnoreCase))
            {
                skippedCancelled++;
                continue;
            }

            var rawId = ReadOptionalString(reader, idCol);
            var eventId = !string.IsNullOrWhiteSpace(rawId)
                ? rawId.Trim()
                : $"sqlite-{rowIndex.ToString(CultureInfo.InvariantCulture)}";
            var canonicalKey = eventId.StartsWith("cal:", StringComparison.OrdinalIgnoreCase)
                ? eventId
                : $"cal:{eventId}";
            if (!seen.Add(canonicalKey))
            {
                continue;
            }

            var title = ReadOptionalString(reader, summaryCol) ?? "(Untitled meeting)";
            var calName = ReadOptionalString(reader, calCol) ?? Path.GetFileNameWithoutExtension(fileName);
            var startUtc = ReadOptionalEpochMs(reader, startMsCol);
            var endUtc = ReadOptionalEpochMs(reader, endMsCol);
            var location = ReadOptionalString(reader, locCol);
            var description = ReadOptionalString(reader, descCol);
            var organizer = ReadOptionalString(reader, organizerCol);
            var series = ReadOptionalString(reader, seriesCol);
            var attendeesRaw = ReadOptionalString(reader, attendeesCol);
            var attendees = string.IsNullOrWhiteSpace(attendeesRaw)
                ? Array.Empty<string>()
                : attendeesRaw.Split([',', ';'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

            var body = FormatMeetingBody(title, calName, startUtc, endUtc, location, series, organizer, attendees, description);
            records.Add(new ImportedMemoryRecord(
                CanonicalKey: canonicalKey,
                Kind: "meeting",
                Title: title,
                Body: body,
                MediaType: MemoryAttachmentValidator.SqliteMediaType,
                OccurredAt: startUtc));
        }

        return ([.. records], skippedCancelled);
    }

    private static async Task<ImportedMemoryRecord[]> ReadPlaudSqliteAsync(SqliteConnection conn, CancellationToken ct)
    {
        var cols = await ListColumnsAsync(conn, "recordings", ct);
        var idCol = PickColumn(cols, "id", "recording_id", "file_id");
        var titleCol = PickColumn(cols, "title", "filename", "name");
        var transcriptCol = PickColumn(cols, "transcript", "summary", "content");
        var createdMsCol = PickColumn(cols, "created_ms", "start_ms", "recorded_ms");

        await using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT * FROM recordings";
        await using var reader = await cmd.ExecuteReaderAsync(ct);

        var records = new List<ImportedMemoryRecord>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var rowIndex = 0;

        while (await reader.ReadAsync(ct))
        {
            rowIndex++;
            var rawId = ReadOptionalString(reader, idCol) ?? rowIndex.ToString(CultureInfo.InvariantCulture);
            var canonicalKey = rawId.StartsWith("plaud:", StringComparison.OrdinalIgnoreCase)
                ? rawId
                : $"plaud:{rawId}";
            if (!seen.Add(canonicalKey))
            {
                continue;
            }

            var title = ReadOptionalString(reader, titleCol) ?? $"Plaud Recording {rawId}";
            var transcript = ReadOptionalString(reader, transcriptCol) ?? "(No transcript available)";
            var occurredAt = ReadOptionalEpochMs(reader, createdMsCol);

            var sb = new StringBuilder();
            sb.Append("Recording: ").AppendLine(title);
            if (occurredAt is { } ts)
            {
                sb.Append("RecordedAt: ").AppendLine(ts.ToString("O", CultureInfo.InvariantCulture));
            }

            sb.Append("Transcript: ").Append(transcript.Trim());

            records.Add(new ImportedMemoryRecord(
                CanonicalKey: canonicalKey,
                Kind: "recording",
                Title: title,
                Body: sb.ToString(),
                MediaType: MemoryAttachmentValidator.SqliteMediaType,
                OccurredAt: occurredAt));
        }

        return [.. records];
    }

    private static async Task<MeetingImportResult> PersistRecordsAsync(
        string sourceKind,
        string fileName,
        ImportedMemoryRecord[] records,
        int skippedCancelled,
        IMemory? memory,
        CancellationToken ct)
    {
        var imported = 0;
        var deduplicated = 0;

        if (memory is not null)
        {
            foreach (var rec in records)
            {
                var grounding = new StorageRef(new StorageUri(rec.CanonicalKey), MediaType: rec.MediaType);
                await memory.RememberAsync(
                    new MemoryDraft(
                        Scope: MemoryScope.Brain,
                        Kind: rec.Kind,
                        Title: rec.Title,
                        Body: rec.Body,
                        GroundingRefs: [grounding],
                        VerbatimQuote: rec.Body,
                        Importance: 7),
                    ct);
                imported++;
            }
        }
        else
        {
            imported = records.Length;
        }

        var noun = sourceKind == "plaud.sqlite" ? "recording(s)" : "meeting(s)";
        var skippedNote = skippedCancelled > 0 ? $" ({skippedCancelled} cancelled skipped)" : string.Empty;
        var message = $"Imported {imported} {noun} from {fileName}{skippedNote}.";

        return new MeetingImportResult(
            Succeeded: true,
            SourceKind: sourceKind,
            ImportedCount: imported,
            DeduplicatedCount: deduplicated,
            SkippedCancelledCount: skippedCancelled,
            Records: records,
            Message: message);
    }

    private static string FormatMeetingBody(
        string title,
        string calendarName,
        DateTimeOffset? startUtc,
        DateTimeOffset? endUtc,
        string? location,
        string? series,
        string? organizer,
        IReadOnlyCollection<string> attendees,
        string? description)
    {
        var sb = new StringBuilder();
        sb.Append("Meeting: ").AppendLine(title);
        sb.Append("Calendar: ").AppendLine(calendarName);
        if (startUtc is { } start)
        {
            sb.Append("Start: ").AppendLine(start.ToString("O", CultureInfo.InvariantCulture));
        }

        if (endUtc is { } end)
        {
            sb.Append("End: ").AppendLine(end.ToString("O", CultureInfo.InvariantCulture));
        }

        if (!string.IsNullOrWhiteSpace(location))
        {
            sb.Append("Location: ").AppendLine(location);
        }

        if (!string.IsNullOrWhiteSpace(series))
        {
            sb.Append("MeetingSeries: ").AppendLine(series);
        }

        if (!string.IsNullOrWhiteSpace(organizer))
        {
            sb.Append("Organizer: ").AppendLine(organizer);
        }

        if (attendees.Count > 0)
        {
            sb.Append("Participants: ").AppendLine(string.Join(", ", attendees));
        }

        if (!string.IsNullOrWhiteSpace(description))
        {
            sb.Append("Notes: ").AppendLine(description.Trim());
        }

        return sb.ToString().TrimEnd();
    }

    private static List<string> UnfoldIcsLines(string text)
    {
        var rawLines = text.Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n').Split('\n');
        var unfolded = new List<string>(rawLines.Length);
        foreach (var raw in rawLines)
        {
            if (raw.Length > 0 && (raw[0] == ' ' || raw[0] == '\t') && unfolded.Count > 0)
            {
                unfolded[^1] += raw[1..];
            }
            else if (raw.Length > 0)
            {
                unfolded.Add(raw);
            }
        }

        return unfolded;
    }

    private static string UnescapeIcsText(string value)
        => value
            .Replace("\\n", "\n", StringComparison.OrdinalIgnoreCase)
            .Replace("\\,", ",", StringComparison.Ordinal)
            .Replace("\\;", ";", StringComparison.Ordinal)
            .Replace("\\\\", "\\", StringComparison.Ordinal);

    private static string FormatIcsPerson(string paramsPart, string value)
    {
        var email = value.Trim();
        if (email.StartsWith("mailto:", StringComparison.OrdinalIgnoreCase))
        {
            email = email["mailto:".Length..].Trim();
        }

        string? cn = null;
        foreach (var part in paramsPart.Split(';', StringSplitOptions.RemoveEmptyEntries))
        {
            if (part.StartsWith("CN=", StringComparison.OrdinalIgnoreCase))
            {
                cn = part["CN=".Length..].Trim().Trim('"');
                break;
            }
        }

        return !string.IsNullOrWhiteSpace(cn) && !string.IsNullOrWhiteSpace(email)
            ? $"{cn} <{email}>"
            : !string.IsNullOrWhiteSpace(email) ? email : cn ?? string.Empty;
    }

    private static DateTimeOffset? TryParseIcsDate(string raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return null;
        }

        string[] formats =
        [
            "yyyyMMdd'T'HHmmss'Z'",
            "yyyyMMdd'T'HHmmss",
            "yyyyMMdd",
        ];

        if (DateTimeOffset.TryParseExact(
            raw,
            formats,
            CultureInfo.InvariantCulture,
            DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal,
            out var exact))
        {
            return exact;
        }

        if (DateTimeOffset.TryParse(raw, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var parsed))
        {
            return parsed.ToUniversalTime();
        }

        return null;
    }

    private static string DecodeUtf8WithoutBom(byte[] bytes)
    {
        var offset = bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF ? 3 : 0;
        return Encoding.UTF8.GetString(bytes, offset, bytes.Length - offset);
    }

    private static string? PickColumn(HashSet<string> cols, params string[] candidates)
    {
        foreach (var candidate in candidates)
        {
            if (cols.Contains(candidate))
            {
                return candidate;
            }
        }

        return null;
    }

    private static string? ReadOptionalString(SqliteDataReader reader, string? columnName)
    {
        if (columnName is null)
        {
            return null;
        }

        var ordinal = reader.GetOrdinal(columnName);
        return reader.IsDBNull(ordinal) ? null : Convert.ToString(reader.GetValue(ordinal), CultureInfo.InvariantCulture);
    }

    private static DateTimeOffset? ReadOptionalEpochMs(SqliteDataReader reader, string? columnName)
    {
        if (columnName is null)
        {
            return null;
        }

        var ordinal = reader.GetOrdinal(columnName);
        if (reader.IsDBNull(ordinal))
        {
            return null;
        }

        var raw = reader.GetValue(ordinal);
        if (raw is long ms)
        {
            return DateTimeOffset.FromUnixTimeMilliseconds(ms);
        }

        if (long.TryParse(Convert.ToString(raw, CultureInfo.InvariantCulture), NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsedMs))
        {
            return DateTimeOffset.FromUnixTimeMilliseconds(parsedMs);
        }

        return null;
    }
}
