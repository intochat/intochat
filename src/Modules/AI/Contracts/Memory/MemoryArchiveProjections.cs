using System.Globalization;
using System.Net.Mail;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace IntoChat.OS.Modules.AI.Memory;

/// <summary>Normalized identity of a participant referenced in an email, attendee record, or speaker turn.</summary>
public readonly record struct MemoryParticipantRef(string Key, string Name, string? Email);

/// <summary>
/// Schema-driven DDD projections transforming structured Calendar and Plaud SQLite records into
/// RelateDB graph entities (<c>:Calendar</c>, <c>:Meeting</c>, <c>:MeetingSeries</c>, <c>:Recording</c>,
/// <c>:Person</c>, <c>:Topic</c>, <c>:ActionItem</c>, <c>:Highlight</c>) and speaker-attributed vector notes.
/// Relies strictly on explicit schema columns, JSON payloads, and Markdown AST structure — zero domain/word blacklists.
/// </summary>
public static partial class MemoryArchiveProjections
{
    public const int DefaultChunkCharacters = 1800;

    /// <summary>
    /// Parses an RFC-style mailbox (<c>Name &lt;user@host&gt;</c>), pipe-joined attendee (<c>user@host|Name</c>),
    /// email address, or display name into a canonical <see cref="MemoryParticipantRef"/>.
    /// Returns <c>null</c> for blank values or unattributed diarization slot placeholders (<c>Speaker 1</c>).
    /// </summary>
    public static MemoryParticipantRef? TryParseParticipant(string? raw, string? explicitDisplayName = null)
    {
        if (string.IsNullOrWhiteSpace(raw) && string.IsNullOrWhiteSpace(explicitDisplayName))
        {
            return null;
        }

        var trimmed = (raw ?? string.Empty).Trim().Trim('"', '\'');
        var explicitName = string.IsNullOrWhiteSpace(explicitDisplayName) ? null : explicitDisplayName.Trim();

        string? email = null;
        string? name = explicitName;

        var pipe = trimmed.IndexOf('|', StringComparison.Ordinal);
        if (pipe > 0)
        {
            var left = trimmed[..pipe].Trim();
            var right = trimmed[(pipe + 1)..].Trim();
            if (TryNormalizeEmail(left, out var leftMail))
            {
                email = leftMail;
                name ??= right.Length > 0 ? right : null;
            }
            else if (TryNormalizeEmail(right, out var rightMail))
            {
                email = rightMail;
                name ??= left.Length > 0 ? left : null;
            }
        }
        else if (trimmed.Contains('@', StringComparison.Ordinal) && !trimmed.StartsWith('@') && MailAddress.TryCreate(trimmed, out var parsedMail))
        {
            email = parsedMail.Address.ToLowerInvariant();
            if (string.IsNullOrWhiteSpace(name) && !string.IsNullOrWhiteSpace(parsedMail.DisplayName))
            {
                name = parsedMail.DisplayName.Trim();
            }
        }
        else
        {
            name ??= trimmed.Trim('<', '>', '@', '*', ':').Trim();
        }

        // Google Calendar resource/group synthetic calendar addresses are calendars, not people.
        if (email is not null && email.EndsWith(".calendar.google.com", StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        if (email is null && (string.IsNullOrWhiteSpace(name) || DiarizationSlotRegex().IsMatch(name)))
        {
            return null;
        }

        var resolvedName = !string.IsNullOrWhiteSpace(name) ? name! : HumanizeMailboxUser(email!);
        var slug = Slugify(resolvedName);
        if (email is null && slug.Length == 0)
        {
            return null;
        }

        var key = email ?? $"person:{slug}";
        return new MemoryParticipantRef(key, resolvedName, email);
    }

    /// <summary>
    /// Projects Calendar <c>events</c> rows and optional <c>event_attendees</c> rows using explicit schema columns:
    /// <c>[0]=rowid, [1]=event_ref, [2]=title, [3]=description, [4]=start_ms, [5]=end_ms, [6]=attendees_emails,
    /// [7]=organizer_email, [8]=recurring_event_id, [9]=recurring, [10]=calendar_id, [11]=calendar_name</c>.
    /// </summary>
    public static (MemoryWriteNote[] Notes, MemoryEntity[] Entities, MemoryLink[] Links) ProjectCalendarBatch(
        string?[][] eventRows,
        string?[][]? attendeeRows = null)
    {
        ArgumentNullException.ThrowIfNull(eventRows);

        var attendeesByRef = new Dictionary<string, List<(string Email, string? Name, bool Organizer)>>(StringComparer.Ordinal);
        foreach (var att in attendeeRows ?? [])
        {
            if (att.Length < 2 || string.IsNullOrWhiteSpace(att[0]) || string.IsNullOrWhiteSpace(att[1])) { continue; }
            var evRef = att[0]!;
            if (!attendeesByRef.TryGetValue(evRef, out var list))
            {
                list = [];
                attendeesByRef[evRef] = list;
            }
            list.Add((att[1]!.Trim(), att.Length > 2 ? att[2] : null, att.Length > 3 && att[3] == "1"));
        }

        var notes = new List<MemoryWriteNote>(eventRows.Length);
        var entities = new Dictionary<string, MemoryEntity>(StringComparer.Ordinal);
        var links = new HashSet<MemoryLink>();

        foreach (var r in eventRows)
        {
            if (r.Length < 7 || string.IsNullOrWhiteSpace(r[1])) { continue; }
            var eventId = r[1]!;
            var rawTitle = (r[2] ?? string.Empty).Trim();
            var title = rawTitle.Length > 0 ? rawTitle : "(untitled meeting)";
            var description = r[3] ?? string.Empty;
            var startMs = ParseLong(r[4]);
            var endMs = ParseLong(r[5]);
            var start = DateTimeOffset.FromUnixTimeMilliseconds(startMs);
            var end = DateTimeOffset.FromUnixTimeMilliseconds(endMs);
            var organizerEmail = r.Length > 7 ? r[7] : null;
            var explicitSeriesId = r.Length > 8 && !string.IsNullOrWhiteSpace(r[8]) ? r[8]!.Trim() : null;
            var isRecurring = (r.Length > 9 && r[9] == "1") || explicitSeriesId is not null;
            var recurringSeriesId = explicitSeriesId ?? (isRecurring ? ExtractIcalInstanceBaseId(eventId) : null);
            var calendarId = r.Length > 10 && !string.IsNullOrWhiteSpace(r[10]) ? r[10]!.Trim() : null;
            var calendarName = r.Length > 11 && !string.IsNullOrWhiteSpace(r[11]) ? r[11]!.Trim() : calendarId;

            var participantMap = new Dictionary<string, (MemoryParticipantRef Person, bool IsOrganizer)>(StringComparer.OrdinalIgnoreCase);
            if (attendeesByRef.TryGetValue(eventId, out var structuredAttendees))
            {
                foreach (var (email, displayName, isOrg) in structuredAttendees)
                {
                    if (TryParseParticipant(email, displayName) is { } p)
                    {
                        participantMap[p.Key] = (p, isOrg);
                    }
                }
            }

            foreach (var token in (r[6] ?? string.Empty).Split([',', ';'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                if (TryParseParticipant(token) is { } p && !participantMap.ContainsKey(p.Key))
                {
                    var isOrg = !string.IsNullOrWhiteSpace(organizerEmail) && string.Equals(p.Email, organizerEmail.Trim(), StringComparison.OrdinalIgnoreCase);
                    participantMap[p.Key] = (p, isOrg);
                }
            }

            if (!string.IsNullOrWhiteSpace(organizerEmail) && TryParseParticipant(organizerEmail) is { } orgPerson && !participantMap.ContainsKey(orgPerson.Key))
            {
                participantMap[orgPerson.Key] = (orgPerson, true);
            }

            var peopleLabels = participantMap.Values.Select(static x => x.Person.Email ?? x.Person.Name).ToArray();
            var text = peopleLabels.Length > 0
                ? $"[{start:yyyy-MM-dd HH:mm}–{end:HH:mm}Z | {string.Join(", ", peopleLabels)}]\n{title}\n{description}"
                : $"[{start:yyyy-MM-dd HH:mm}–{end:HH:mm}Z]\n{title}\n{description}";

            notes.Add(new MemoryWriteNote(
                HashId("meeting", eventId),
                "calendar_meeting",
                title,
                text.Length > 2000 ? text[..2000] : text,
                start,
                new Dictionary<string, string?>
                {
                    [MemoryFacets.MeetingEventRef] = eventId,
                    [MemoryFacets.Participants] = participantMap.Count > 0
                        ? string.Join(",", participantMap.Values.Select(static x => x.Person.Name))
                        : null,
                }));

            entities[$"Meeting:{eventId}"] = new MemoryEntity("Meeting", "eventId", eventId, new Dictionary<string, object?>
            {
                ["title"] = title,
                ["startAtMs"] = startMs,
                ["endAtMs"] = endMs,
                ["startAt"] = start.ToString("O"),
            });

            if (!string.IsNullOrWhiteSpace(calendarId))
            {
                entities[$"Calendar:{calendarId}"] = new MemoryEntity("Calendar", "calendarId", calendarId!, new Dictionary<string, object?>
                {
                    ["name"] = calendarName ?? calendarId,
                });
                links.Add(new MemoryLink("Meeting", "eventId", eventId, "IN_CALENDAR", "Calendar", "calendarId", calendarId!));
            }

            if (!string.IsNullOrWhiteSpace(recurringSeriesId))
            {
                entities[$"MeetingSeries:{recurringSeriesId}"] = new MemoryEntity("MeetingSeries", "seriesId", recurringSeriesId!, new Dictionary<string, object?>
                {
                    ["title"] = title,
                });
                links.Add(new MemoryLink("Meeting", "eventId", eventId, "INSTANCE_OF", "MeetingSeries", "seriesId", recurringSeriesId!));
            }

            foreach (var (person, isOrg) in participantMap.Values)
            {
                entities[$"Person:{person.Key}"] = new MemoryEntity("Person", "key", person.Key, new Dictionary<string, object?>
                {
                    ["name"] = person.Name,
                    ["email"] = person.Email,
                });
                links.Add(new MemoryLink("Person", "key", person.Key, "ATTENDED", "Meeting", "eventId", eventId));
                if (isOrg)
                {
                    links.Add(new MemoryLink("Person", "key", person.Key, "ORGANIZED", "Meeting", "eventId", eventId));
                }
            }
        }

        return ([.. notes], [.. entities.Values], [.. links]);
    }

    /// <summary>
    /// Projects Plaud <c>recordings</c>, optional <c>transcript_segments</c>, and optional <c>content_objects</c>
    /// using structured Plaud columns:
    /// <c>recordingRows: [0]=rowid, [1]=file_id, [2]=name, [3]=start_at_ms, [4]=primary_summary_md, [5]=transcript, [6]=outline_json</c>.
    /// <c>contentRows: [0]=file_id, [1]=content_type, [2]=note_tab_name, [3]=text_content, [4]=items_json</c>.
    /// </summary>
    public static (MemoryWriteNote[] Summaries, MemoryWriteNote[] Chunks, MemoryEntity[] Entities, MemoryLink[] Links) ProjectPlaudBatch(
        string?[][] recordingRows,
        IReadOnlyList<(long AtMs, string? EventId, string? Title)> candidateMeetings,
        string?[][]? segmentRows = null,
        string?[][]? contentRows = null,
        long matchWindowMs = 10 * 60 * 1000)
    {
        ArgumentNullException.ThrowIfNull(recordingRows);
        ArgumentNullException.ThrowIfNull(candidateMeetings);

        var segmentsByFile = new Dictionary<string, List<(string Type, int Index, string? Speaker, string Text)>>(StringComparer.Ordinal);
        foreach (var seg in segmentRows ?? [])
        {
            if (seg.Length < 5 || string.IsNullOrWhiteSpace(seg[0]) || string.IsNullOrWhiteSpace(seg[4])) { continue; }
            var fId = seg[0]!;
            if (!segmentsByFile.TryGetValue(fId, out var list))
            {
                list = [];
                segmentsByFile[fId] = list;
            }
            list.Add((seg[1] ?? "TRANSCRIPT", (int)ParseLong(seg[2]), seg[3], seg[4]!.Trim()));
        }

        var contentsByFile = new Dictionary<string, List<(string Type, string? Tab, string? Text, string? ItemsJson)>>(StringComparer.Ordinal);
        foreach (var co in contentRows ?? [])
        {
            if (co.Length < 4 || string.IsNullOrWhiteSpace(co[0])) { continue; }
            var fId = co[0]!;
            if (!contentsByFile.TryGetValue(fId, out var list))
            {
                list = [];
                contentsByFile[fId] = list;
            }
            list.Add((co[1] ?? string.Empty, co[2], co[3], co.Length > 4 ? co[4] : null));
        }

        var summaries = new List<MemoryWriteNote>();
        var chunks = new List<MemoryWriteNote>();
        var entities = new Dictionary<string, MemoryEntity>(StringComparer.Ordinal);
        var links = new HashSet<MemoryLink>();

        foreach (var r in recordingRows)
        {
            if (r.Length < 6 || string.IsNullOrWhiteSpace(r[1])) { continue; }
            var fileId = r[1]!;
            var startMs = ParseLong(r[3]);
            var at = DateTimeOffset.FromUnixTimeMilliseconds(startMs);
            var matched = candidateMeetings
                .Where(m => !string.IsNullOrWhiteSpace(m.EventId) && Math.Abs(m.AtMs - startMs) <= matchWindowMs)
                .OrderBy(m => Math.Abs(m.AtMs - startMs))
                .FirstOrDefault();

            var title = !string.IsNullOrWhiteSpace(r[2]) ? r[2]!.Trim() : matched.Title ?? "(recording)";
            var meetingId = matched.EventId;
            var summaryMd = CleanPlaudMarkdown(r[4]);
            var outlineTopics = new List<string>();
            var markHighlights = new List<string>();

            if (r.Length > 6 && !string.IsNullOrWhiteSpace(r[6]))
            {
                ParseOutlineTopicsJson(r[6]!, outlineTopics);
            }

            if (contentsByFile.TryGetValue(fileId, out var extras))
            {
                var appendix = new StringBuilder();
                foreach (var (cType, tab, body, itemsJson) in extras)
                {
                    if (string.Equals(cType, "OUTLINE", StringComparison.OrdinalIgnoreCase) && !string.IsNullOrWhiteSpace(itemsJson))
                    {
                        ParseOutlineTopicsJson(itemsJson!, outlineTopics);
                    }
                    else if (string.Equals(cType, "MARK_MEMO", StringComparison.OrdinalIgnoreCase) && !string.IsNullOrWhiteSpace(itemsJson))
                    {
                        ParseMarkMemoJson(itemsJson!, markHighlights);
                    }

                    if (cType is "OUTLINE" or "MARK_MEMO" || cType.StartsWith("NOTE:", StringComparison.OrdinalIgnoreCase))
                    {
                        var cleanExtra = CleanPlaudMarkdown(body);
                        if (cleanExtra.Length > 0)
                        {
                            appendix.AppendLine().Append("## ").AppendLine(!string.IsNullOrWhiteSpace(tab) ? tab : cType).AppendLine(cleanExtra);
                        }
                    }
                }
                if (appendix.Length > 0)
                {
                    summaryMd = string.IsNullOrWhiteSpace(summaryMd) ? appendix.ToString().Trim() : $"{summaryMd}\n{appendix}".Trim();
                }
            }

            var speakers = new Dictionary<string, MemoryParticipantRef>(StringComparer.OrdinalIgnoreCase);
            var chunkBodies = new List<string>();
            if (segmentsByFile.TryGetValue(fileId, out var segs) && segs.Count > 0)
            {
                var hasPolished = segs.Any(static s => string.Equals(s.Type, "POLISHED_TRANSCRIPT", StringComparison.OrdinalIgnoreCase));
                var chosen = segs
                    .Where(s => !hasPolished || string.Equals(s.Type, "POLISHED_TRANSCRIPT", StringComparison.OrdinalIgnoreCase))
                    .OrderBy(static s => s.Index)
                    .ToArray();

                var sb = new StringBuilder();
                string? overlapLine = null;
                foreach (var seg in chosen)
                {
                    if (TryParseParticipant(seg.Speaker) is { } sp)
                    {
                        speakers[sp.Key] = sp;
                    }
                    var formatted = string.IsNullOrWhiteSpace(seg.Speaker) ? seg.Text : $"{seg.Speaker.Trim()}: {seg.Text}";
                    if (sb.Length > 0 && sb.Length + formatted.Length + 1 > DefaultChunkCharacters)
                    {
                        chunkBodies.Add(sb.ToString().TrimEnd());
                        sb.Clear();
                        if (overlapLine is not null && overlapLine.Length < 360)
                        {
                            sb.AppendLine(overlapLine);
                        }
                    }
                    sb.AppendLine(formatted);
                    overlapLine = formatted;
                }
                if (sb.Length > 0)
                {
                    chunkBodies.Add(sb.ToString().TrimEnd());
                }
            }
            else if (!string.IsNullOrWhiteSpace(r[5]))
            {
                chunkBodies.AddRange(ChunkOnLineBoundaries(r[5]!, DefaultChunkCharacters, speakers));
            }

            var speakerNames = speakers.Values.Select(static s => s.Name).ToArray();
            var header = speakerNames.Length > 0
                ? $"[{at:yyyy-MM-dd HH:mm}Z | {matched.Title ?? title} | {string.Join(", ", speakerNames)}]"
                : $"[{at:yyyy-MM-dd HH:mm}Z | {matched.Title ?? title}]";

            var facets = new Dictionary<string, string?>
            {
                [MemoryFacets.RecordingFileId] = fileId,
                [MemoryFacets.MeetingEventRef] = meetingId,
                [MemoryFacets.Participants] = speakerNames.Length > 0 ? string.Join(",", speakerNames) : null,
            };

            if (!string.IsNullOrWhiteSpace(summaryMd))
            {
                summaries.Add(new MemoryWriteNote(
                    HashId("summary", fileId),
                    "recording_summary",
                    title,
                    $"{header}\n{summaryMd}",
                    at,
                    facets));
            }

            for (var i = 0; i < chunkBodies.Count; i++)
            {
                chunks.Add(new MemoryWriteNote(
                    HashId("transcript", fileId, i.ToString(CultureInfo.InvariantCulture)),
                    "transcript_chunk",
                    title,
                    $"{header}\n{chunkBodies[i]}",
                    at,
                    facets));
            }

            entities[$"Recording:{fileId}"] = new MemoryEntity("Recording", "fileId", fileId, new Dictionary<string, object?>
            {
                ["title"] = title,
                ["startAtMs"] = startMs,
                ["startAt"] = at.ToString("O"),
                ["summary"] = summaryMd.Length > 1200 ? summaryMd[..1200] : summaryMd,
            });

            if (!string.IsNullOrWhiteSpace(meetingId))
            {
                links.Add(new MemoryLink("Recording", "fileId", fileId, "RECORDING_OF", "Meeting", "eventId", meetingId!));
            }

            foreach (var sp in speakers.Values)
            {
                entities[$"Person:{sp.Key}"] = new MemoryEntity("Person", "key", sp.Key, new Dictionary<string, object?>
                {
                    ["name"] = sp.Name,
                    ["email"] = sp.Email,
                });
                links.Add(new MemoryLink("Person", "key", sp.Key, "SPOKE_IN", "Recording", "fileId", fileId));
            }

            // Structured chapter topics directly from Plaud's outline JSON AST (zero regex word guessing).
            foreach (var topic in outlineTopics.Take(12))
            {
                entities[$"Topic:{topic}"] = new MemoryEntity("Topic", "name", topic);
                links.Add(new MemoryLink("Recording", "fileId", fileId, "COVERS_TOPIC", "Topic", "name", topic));
            }

            // Structured @Owner subheadings and markdown checkboxes/bullets from Plaud summary AST.
            foreach (var (assignee, actionText) in ExtractMarkdownOwnerAndTaskItems(summaryMd))
            {
                var actionId = HashId("action", fileId, assignee ?? string.Empty, actionText);
                entities[$"ActionItem:{actionId}"] = new MemoryEntity("ActionItem", "id", actionId, new Dictionary<string, object?>
                {
                    ["text"] = actionText,
                    ["status"] = "open",
                    ["owner"] = assignee,
                });
                links.Add(new MemoryLink("Recording", "fileId", fileId, "PRODUCED_ACTION", "ActionItem", "id", actionId));

                if (TryParseParticipant(assignee) is { } assignedPerson)
                {
                    entities[$"Person:{assignedPerson.Key}"] = new MemoryEntity("Person", "key", assignedPerson.Key, new Dictionary<string, object?>
                    {
                        ["name"] = assignedPerson.Name,
                        ["email"] = assignedPerson.Email,
                    });
                    links.Add(new MemoryLink("ActionItem", "id", actionId, "ASSIGNED_TO", "Person", "key", assignedPerson.Key));
                }
            }

            // Structured mark_memo JSON entries recorded by the user/device during the call.
            foreach (var highlight in markHighlights.Take(12))
            {
                var hlId = HashId("highlight", fileId, highlight);
                entities[$"Highlight:{hlId}"] = new MemoryEntity("Highlight", "id", hlId, new Dictionary<string, object?>
                {
                    ["text"] = highlight,
                });
                links.Add(new MemoryLink("Recording", "fileId", fileId, "HAS_HIGHLIGHT", "Highlight", "id", hlId));
            }
        }

        return ([.. summaries], [.. chunks], [.. entities.Values], [.. links]);
    }

    /// <summary>
    /// Parses explicit Markdown task items (<c>- [ ] ...</c>) and <c>### @Assignee</c> / <c>### **@Assignee**</c>
    /// blocks emitted by structured meeting notes without natural-language word blacklists.
    /// </summary>
    public static (string? Assignee, string Text)[] ExtractMarkdownOwnerAndTaskItems(string? markdown)
    {
        if (string.IsNullOrWhiteSpace(markdown)) { return []; }
        var results = new List<(string? Assignee, string Text)>();
        string? currentMentionOwner = null;

        foreach (var raw in markdown.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n'))
        {
            var line = raw.Trim();
            if (line.Length == 0) { continue; }

            if (line.StartsWith("## ", StringComparison.Ordinal))
            {
                currentMentionOwner = null;
                continue;
            }

            if (line.StartsWith("### ", StringComparison.Ordinal))
            {
                var heading = line[4..].Trim().Trim('*', '_', ':').Trim();
                // Structured Plaud owner subheadings use explicit '@Name' syntax (e.g., "### @Jeff" or "### **@Diego**").
                currentMentionOwner = heading.StartsWith('@') && heading.Length > 1
                    ? heading[1..].Trim('*', '_', ':', ' ')
                    : null;
                continue;
            }

            if (line.StartsWith("- ", StringComparison.Ordinal) || line.StartsWith("* ", StringComparison.Ordinal))
            {
                var body = line[2..].Trim();
                var isCheckbox = body.StartsWith("[ ]", StringComparison.Ordinal) || body.StartsWith("[x]", StringComparison.OrdinalIgnoreCase);
                if (isCheckbox)
                {
                    body = body[3..].Trim();
                }

                if ((currentMentionOwner is not null || isCheckbox)
                    && body.Length is >= 4 and <= 360
                    && !results.Any(e => string.Equals(e.Text, body, StringComparison.OrdinalIgnoreCase)))
                {
                    results.Add((currentMentionOwner, body));
                    if (results.Count >= 24) { break; }
                }
            }
        }

        return [.. results];
    }

    private static void ParseOutlineTopicsJson(string json, List<string> target)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            if (doc.RootElement.ValueKind != JsonValueKind.Array) { return; }
            foreach (var el in doc.RootElement.EnumerateArray())
            {
                if (el.ValueKind == JsonValueKind.Object
                    && el.TryGetProperty("topic", out var topicProp)
                    && topicProp.ValueKind == JsonValueKind.String)
                {
                    var topic = topicProp.GetString()?.Trim();
                    if (!string.IsNullOrWhiteSpace(topic) && !target.Contains(topic, StringComparer.OrdinalIgnoreCase))
                    {
                        target.Add(topic);
                    }
                }
            }
        }
        catch (JsonException ex)
        {
            System.Diagnostics.Trace.TraceWarning($"MemoryArchiveProjections outline JSON skipped: {ex.Message}");
        }
    }

    private static void ParseMarkMemoJson(string json, List<string> target)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            if (doc.RootElement.ValueKind != JsonValueKind.Array) { return; }
            foreach (var el in doc.RootElement.EnumerateArray())
            {
                if (el.ValueKind == JsonValueKind.Object
                    && el.TryGetProperty("mark_content", out var contentProp)
                    && contentProp.ValueKind == JsonValueKind.String)
                {
                    var text = contentProp.GetString()?.Trim();
                    if (!string.IsNullOrWhiteSpace(text) && !target.Contains(text, StringComparer.OrdinalIgnoreCase))
                    {
                        target.Add(text);
                    }
                }
            }
        }
        catch (JsonException ex)
        {
            System.Diagnostics.Trace.TraceWarning($"MemoryArchiveProjections mark_memo JSON skipped: {ex.Message}");
        }
    }

    private static List<string> ChunkOnLineBoundaries(string text, int maxChars, Dictionary<string, MemoryParticipantRef> speakers)
    {
        var list = new List<string>();
        var sb = new StringBuilder();
        foreach (var rawLine in text.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n', StringSplitOptions.RemoveEmptyEntries))
        {
            var line = rawLine.Trim();
            if (line.Length == 0) { continue; }

            var colon = line.IndexOf(':', StringComparison.Ordinal);
            if (colon is > 1 and <= 40
                && !line[..colon].Contains("//", StringComparison.Ordinal)
                && TryParseParticipant(line[..colon]) is { } sp)
            {
                speakers[sp.Key] = sp;
            }

            if (line.Length > maxChars)
            {
                if (sb.Length > 0)
                {
                    list.Add(sb.ToString().TrimEnd());
                    sb.Clear();
                }
                for (var i = 0; i < line.Length; i += maxChars)
                {
                    list.Add(line.Substring(i, Math.Min(maxChars, line.Length - i)));
                }
                continue;
            }

            if (sb.Length > 0 && sb.Length + line.Length + 1 > maxChars)
            {
                list.Add(sb.ToString().TrimEnd());
                sb.Clear();
            }
            sb.AppendLine(line);
        }

        if (sb.Length > 0)
        {
            list.Add(sb.ToString().TrimEnd());
        }

        return list;
    }

    private static string CleanPlaudMarkdown(string? raw)
        => string.IsNullOrWhiteSpace(raw) ? string.Empty : PlaudImageLinkRegex().Replace(raw, string.Empty).Trim();

    /// <summary>Extracts the RFC 5545 / Google Calendar base event UID from an instance id ending in <c>_YYYYMMDDTHHMMSSZ</c>.</summary>
    private static string? ExtractIcalInstanceBaseId(string eventId)
    {
        var match = IcalInstanceSuffixRegex().Match(eventId);
        return match.Success && match.Index > 4 ? eventId[..match.Index] : null;
    }

    private static bool TryNormalizeEmail(string value, out string normalized)
    {
        normalized = string.Empty;
        if (!value.Contains('@', StringComparison.Ordinal) || value.StartsWith('@'))
        {
            return false;
        }
        if (!MailAddress.TryCreate(value, out var addr))
        {
            return false;
        }
        normalized = addr.Address.ToLowerInvariant();
        return true;
    }

    private static string HumanizeMailboxUser(string email)
    {
        var at = email.IndexOf('@', StringComparison.Ordinal);
        var local = (at > 0 ? email[..at] : email).Replace('.', ' ').Replace('_', ' ').Replace('-', ' ').Trim();
        return local.Length == 0 ? email : CultureInfo.InvariantCulture.TextInfo.ToTitleCase(local);
    }

    private static string Slugify(string value)
    {
        var sb = new StringBuilder(value.Length);
        foreach (var ch in value.ToLowerInvariant())
        {
            if (char.IsLetterOrDigit(ch)) { sb.Append(ch); }
            else if (sb.Length > 0 && sb[^1] != '-') { sb.Append('-'); }
        }
        return sb.ToString().Trim('-');
    }

    public static string HashId(params string[] parts)
        => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(string.Join('|', parts)))[..16]);

    public static long ParseLong(string? value)
        => long.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var n) ? n : 0;

    [GeneratedRegex(@"!\?\[[^\]]*\]\(plaud://[^)]+\)|\[\]\(plaud://[^)]+\)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex PlaudImageLinkRegex();

    [GeneratedRegex(@"^speaker(?:\s+\d+)?$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex DiarizationSlotRegex();

    [GeneratedRegex(@"_\d{8}T\d{6}Z$", RegexOptions.CultureInvariant)]
    private static partial Regex IcalInstanceSuffixRegex();
}
