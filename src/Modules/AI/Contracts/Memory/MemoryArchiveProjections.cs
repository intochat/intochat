using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace IntoChat.OS.Modules.AI.Memory;

/// <summary>
/// Pure DDD projection builders transforming raw Calendar and Plaud archive rows into connected
/// graph entities (<c>:Meeting</c>, <c>:MeetingSeries</c>, <c>:Recording</c>, <c>:Person</c>,
/// <c>:Organization</c>, <c>:Topic</c>, <c>:ActionItem</c>, <c>:Decision</c>) and speaker-attributed vector notes.
/// </summary>
public static partial class MemoryArchiveProjections
{
    public const int DefaultChunkCharacters = 1800;

    private static readonly HashSet<string> PublicEmailDomains = new(StringComparer.OrdinalIgnoreCase)
    {
        "gmail.com", "googlemail.com", "outlook.com", "hotmail.com", "live.com", "msn.com",
        "icloud.com", "me.com", "mac.com", "yahoo.com", "proton.me", "protonmail.com",
        "yandex.ru", "yandex.com", "mail.ru", "ukr.net", "i.ua",
        "group.calendar.google.com", "resource.calendar.google.com", "calendar.google.com",
        "example.com", "example.org", "test.local", "localhost",
    };

    private static readonly HashSet<string> NoiseMeetingTitles = new(StringComparer.OrdinalIgnoreCase)
    {
        "lunch", "no book", "booked", "busy", "focus", "focus time", "hold", "block", "blocked",
        "out of office", "ooo", "dns", "do not schedule", "commute", "break", "personal",
    };

    private static readonly HashSet<string> GenericSpeakerLabels = new(StringComparer.OrdinalIgnoreCase)
    {
        "speaker", "speaker 1", "speaker 2", "speaker 3", "speaker 4", "speaker 5", "speaker 6",
        "unknown", "you", "assistant", "user", "agent",
    };

    private static readonly HashSet<string> TopicStopWords = new(StringComparer.OrdinalIgnoreCase)
    {
        "The", "And", "For", "With", "From", "Into", "Daily", "Weekly", "Monthly", "Sync", "Call",
        "Meeting", "Review", "Check", "Update", "Notes", "Task", "Chat", "Team", "Work", "Session",
        "Monday", "Tuesday", "Wednesday", "Thursday", "Friday", "Interview", "Intro", "Follow",
    };

    /// <summary>
    /// Projects a batch of Calendar <c>events</c> rows and optional <c>event_attendees</c> rows into
    /// summary vector notes and a rich connected graph (<c>:Meeting</c>, <c>:MeetingSeries</c>, <c>:Person</c>, <c>:Organization</c>, <c>:Topic</c>).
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
            var rawTitle = r[2] ?? string.Empty;
            var description = r[3] ?? string.Empty;
            var startMs = ParseLong(r[4]);
            var endMs = ParseLong(r[5]);
            var start = DateTimeOffset.FromUnixTimeMilliseconds(startMs);
            var end = DateTimeOffset.FromUnixTimeMilliseconds(endMs);
            var organizerEmail = r.Length > 7 ? r[7] : null;
            var recurringSeriesId = r.Length > 8 && !string.IsNullOrWhiteSpace(r[8]) ? r[8]!.Trim() : RecoverRecurringSeriesKey(eventId);

            var participantMap = new Dictionary<string, (string Key, string Name, string? Email, string? Org, bool IsOrganizer)>(StringComparer.OrdinalIgnoreCase);
            if (attendeesByRef.TryGetValue(eventId, out var structuredAttendees))
            {
                foreach (var (email, displayName, isOrg) in structuredAttendees)
                {
                    if (ParsePerson(string.IsNullOrWhiteSpace(displayName) ? email : $"{email}|{displayName}") is { } p)
                    {
                        participantMap[p.Key] = (p.Key, p.Name, p.Email, p.Org, isOrg);
                    }
                }
            }

            foreach (var token in (r[6] ?? string.Empty).Split([',', ';'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                if (ParsePerson(token) is { } p && !participantMap.ContainsKey(p.Key))
                {
                    var isOrg = !string.IsNullOrWhiteSpace(organizerEmail) && string.Equals(p.Email, organizerEmail.Trim(), StringComparison.OrdinalIgnoreCase);
                    participantMap[p.Key] = (p.Key, p.Name, p.Email, p.Org, isOrg);
                }
            }

            if (!string.IsNullOrWhiteSpace(organizerEmail) && ParsePerson(organizerEmail) is { } orgPerson && !participantMap.ContainsKey(orgPerson.Key))
            {
                participantMap[orgPerson.Key] = (orgPerson.Key, orgPerson.Name, orgPerson.Email, orgPerson.Org, true);
            }

            var title = rawTitle.Length > 0 ? rawTitle : "(untitled meeting)";
            var peopleLabels = participantMap.Values.Select(static p => p.Email ?? p.Name).ToArray();
            var text = $"[{start:yyyy-MM-dd HH:mm}–{end:HH:mm}Z | {string.Join(", ", peopleLabels)}]\n{title}\n{description}";

            notes.Add(new MemoryWriteNote(
                HashId("meeting", eventId),
                "calendar_meeting",
                title,
                text.Length > 2000 ? text[..2000] : text,
                start,
                new Dictionary<string, string?>
                {
                    [MemoryFacets.MeetingEventRef] = eventId,
                    [MemoryFacets.Participants] = string.Join(",", participantMap.Values.Select(static p => p.Name)),
                }));

            // Skip cluttering the RelateDB graph with solo calendar hold blocks ("Lunch", "No book", "Booked")
            if (IsNoiseBlock(rawTitle, participantMap.Count))
            {
                continue;
            }

            entities[$"Meeting:{eventId}"] = new MemoryEntity("Meeting", "eventId", eventId, new Dictionary<string, object?>
            {
                ["title"] = title,
                ["startAtMs"] = startMs,
                ["startAt"] = start.ToString("O"),
            });

            if (!string.IsNullOrWhiteSpace(recurringSeriesId))
            {
                entities[$"MeetingSeries:{recurringSeriesId}"] = new MemoryEntity("MeetingSeries", "seriesId", recurringSeriesId!, new Dictionary<string, object?>
                {
                    ["title"] = title,
                });
                links.Add(new MemoryLink("Meeting", "eventId", eventId, "INSTANCE_OF", "MeetingSeries", "seriesId", recurringSeriesId!));
            }

            foreach (var p in participantMap.Values)
            {
                entities[$"Person:{p.Key}"] = new MemoryEntity("Person", "key", p.Key, new Dictionary<string, object?>
                {
                    ["name"] = p.Name,
                    ["email"] = p.Email,
                });
                links.Add(new MemoryLink("Person", "key", p.Key, p.IsOrganizer ? "ORGANIZED" : "ATTENDED", "Meeting", "eventId", eventId));
                if (p.IsOrganizer)
                {
                    links.Add(new MemoryLink("Person", "key", p.Key, "ATTENDED", "Meeting", "eventId", eventId));
                }

                if (!string.IsNullOrWhiteSpace(p.Org))
                {
                    entities[$"Organization:{p.Org}"] = new MemoryEntity("Organization", "name", p.Org!);
                    links.Add(new MemoryLink("Person", "key", p.Key, "AFFILIATED_WITH", "Organization", "name", p.Org!));
                }
            }

            foreach (var topic in ExtractTopics(title, description, maxTopics: 4))
            {
                entities[$"Topic:{topic}"] = new MemoryEntity("Topic", "name", topic);
                links.Add(new MemoryLink("Meeting", "eventId", eventId, "MENTIONS", "Topic", "name", topic));
            }
        }

        return ([.. notes], [.. entities.Values], [.. links]);
    }

    /// <summary>
    /// Projects a batch of Plaud <c>recordings</c>, optional <c>transcript_segments</c>, and optional <c>content_objects</c>
    /// (<c>OUTLINE</c>, <c>NOTE:high_light</c>, <c>MARK_MEMO</c>), cross-linking recordings to matched Calendar meetings,
    /// speakers, organizations, topics, decisions, and assigned <c>:ActionItem</c> commitments.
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

        var extraNotesByFile = new Dictionary<string, List<(string Type, string? Tab, string Text)>>(StringComparer.Ordinal);
        foreach (var co in contentRows ?? [])
        {
            if (co.Length < 4 || string.IsNullOrWhiteSpace(co[0]) || string.IsNullOrWhiteSpace(co[3])) { continue; }
            var fId = co[0]!;
            if (!extraNotesByFile.TryGetValue(fId, out var list))
            {
                list = [];
                extraNotesByFile[fId] = list;
            }
            list.Add((co[1] ?? string.Empty, co[2], co[3]!.Trim()));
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

            var title = !string.IsNullOrWhiteSpace(r[2]) ? r[2]! : matched.Title ?? "(recording)";
            var meetingId = matched.EventId;
            var summaryMd = CleanPlaudMarkdown(r[4]);

            if (extraNotesByFile.TryGetValue(fileId, out var extras))
            {
                var appendix = new StringBuilder();
                foreach (var (cType, tab, body) in extras)
                {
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

            var speakers = new Dictionary<string, (string Key, string Name)>(StringComparer.OrdinalIgnoreCase);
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
                    if (ParsePerson(seg.Speaker) is { } sp)
                    {
                        speakers[sp.Key] = (sp.Key, sp.Name);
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
                var transcript = r[5]!;
                chunkBodies.AddRange(ChunkOnLineBoundaries(transcript, DefaultChunkCharacters, speakers));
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
                });
                links.Add(new MemoryLink("Person", "key", sp.Key, "SPOKE_IN", "Recording", "fileId", fileId));
            }

            foreach (var topic in ExtractTopics(title, summaryMd, maxTopics: 5))
            {
                entities[$"Topic:{topic}"] = new MemoryEntity("Topic", "name", topic);
                links.Add(new MemoryLink("Recording", "fileId", fileId, "MENTIONS", "Topic", "name", topic));
            }

            foreach (var (assignee, actionText) in ExtractActionItems(summaryMd))
            {
                var actionId = HashId("action", fileId, assignee ?? string.Empty, actionText);
                entities[$"ActionItem:{actionId}"] = new MemoryEntity("ActionItem", "id", actionId, new Dictionary<string, object?>
                {
                    ["text"] = actionText,
                    ["status"] = "open",
                    ["owner"] = assignee,
                });
                links.Add(new MemoryLink("Recording", "fileId", fileId, "PRODUCED_ACTION", "ActionItem", "id", actionId));

                if (ParsePerson(assignee) is { } assignedPerson)
                {
                    entities[$"Person:{assignedPerson.Key}"] = new MemoryEntity("Person", "key", assignedPerson.Key, new Dictionary<string, object?>
                    {
                        ["name"] = assignedPerson.Name,
                    });
                    links.Add(new MemoryLink("ActionItem", "id", actionId, "ASSIGNED_TO", "Person", "key", assignedPerson.Key));
                }
            }

            foreach (var decisionText in ExtractDecisions(summaryMd, r[5]))
            {
                var decId = HashId("decision", fileId, decisionText);
                entities[$"Decision:{decId}"] = new MemoryEntity("Decision", "id", decId, new Dictionary<string, object?>
                {
                    ["text"] = decisionText,
                });
                links.Add(new MemoryLink("Recording", "fileId", fileId, "PRODUCED_DECISION", "Decision", "id", decId));
            }
        }

        return ([.. summaries], [.. chunks], [.. entities.Values], [.. links]);
    }

    private static List<string> ChunkOnLineBoundaries(string text, int maxChars, Dictionary<string, (string Key, string Name)> speakers)
    {
        var list = new List<string>();
        var sb = new StringBuilder();
        foreach (var rawLine in text.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n', StringSplitOptions.RemoveEmptyEntries))
        {
            var line = rawLine.Trim();
            if (line.Length == 0) { continue; }

            var colon = line.IndexOf(':', StringComparison.Ordinal);
            if (colon is > 1 and <= 36 && ParsePerson(line[..colon]) is { } sp && !line[..colon].Contains("http", StringComparison.OrdinalIgnoreCase))
            {
                speakers[sp.Key] = (sp.Key, sp.Name);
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
    {
        if (string.IsNullOrWhiteSpace(raw)) { return string.Empty; }
        return PlaudImageLinkRegex().Replace(raw, string.Empty).Trim();
    }

    private static string? RecoverRecurringSeriesKey(string eventId)
    {
        var idx = eventId.LastIndexOf("_202", StringComparison.Ordinal);
        return idx > 8 && eventId.EndsWith('Z') ? eventId[..idx] : null;
    }

    private static bool IsNoiseBlock(string? title, int participantCount)
    {
        if (participantCount > 1) { return false; }
        var clean = (title ?? string.Empty).Trim();
        return NoiseMeetingTitles.Contains(clean);
    }

    private static (string Key, string Name, string? Email, string? Org)? ParsePerson(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) { return null; }
        var trimmed = raw.Trim().Trim('"', '\'', '<', '>', '@');
        if (trimmed.Length < 2 || GenericSpeakerLabels.Contains(trimmed)) { return null; }

        string? email = null;
        string? name = null;
        var pipe = trimmed.IndexOf('|', StringComparison.Ordinal);
        if (pipe > 0)
        {
            email = trimmed[..pipe].Trim().ToLowerInvariant();
            name = trimmed[(pipe + 1)..].Trim();
        }
        else if (trimmed.Contains('@', StringComparison.Ordinal))
        {
            email = trimmed.ToLowerInvariant();
        }
        else
        {
            name = trimmed;
        }

        if (email is not null && email.EndsWith("calendar.google.com", StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        var display = !string.IsNullOrWhiteSpace(name) ? name! : HumanizeEmail(email!);
        var key = !string.IsNullOrWhiteSpace(email) ? email! : "person:" + Slugify(display);
        string? org = null;
        if (!string.IsNullOrWhiteSpace(email))
        {
            var at = email!.LastIndexOf('@');
            if (at > 0 && at < email.Length - 1)
            {
                var domain = email[(at + 1)..];
                if (!PublicEmailDomains.Contains(domain))
                {
                    var label = domain.Split('.', StringSplitOptions.RemoveEmptyEntries).FirstOrDefault();
                    if (!string.IsNullOrWhiteSpace(label) && label.Length >= 2)
                    {
                        org = CultureInfo.InvariantCulture.TextInfo.ToTitleCase(label.Replace('-', ' '));
                    }
                }
            }
        }

        return (key, display, email, org);
    }

    private static string[] ExtractTopics(string? title, string? body, int maxTopics)
    {
        var list = new List<string>();
        foreach (Match m in TopicTokenRegex().Matches(title ?? string.Empty))
        {
            var val = m.Value.Trim();
            if (val.Length is >= 3 and <= 32 && !TopicStopWords.Contains(val) && !list.Contains(val, StringComparer.OrdinalIgnoreCase))
            {
                list.Add(val);
                if (list.Count >= maxTopics) { return [.. list]; }
            }
        }
        foreach (Match m in TopicTokenRegex().Matches(body ?? string.Empty))
        {
            var val = m.Value.Trim();
            if (val.Length is >= 3 and <= 32 && !TopicStopWords.Contains(val) && !list.Contains(val, StringComparer.OrdinalIgnoreCase))
            {
                list.Add(val);
                if (list.Count >= maxTopics) { return [.. list]; }
            }
        }
        return [.. list];
    }

    private static (string? Assignee, string Text)[] ExtractActionItems(string? markdown)
    {
        if (string.IsNullOrWhiteSpace(markdown)) { return []; }
        var results = new List<(string? Assignee, string Text)>();
        var inActions = false;
        string? owner = null;
        foreach (var raw in markdown.Split('\n'))
        {
            var line = raw.Trim();
            if (line.Length == 0) { continue; }
            if (line.StartsWith("## ", StringComparison.Ordinal))
            {
                var h = line[3..];
                inActions = h.Contains("action", StringComparison.OrdinalIgnoreCase)
                    || h.Contains("next step", StringComparison.OrdinalIgnoreCase)
                    || h.Contains("todo", StringComparison.OrdinalIgnoreCase)
                    || h.Contains("follow-up", StringComparison.OrdinalIgnoreCase);
                owner = null;
                continue;
            }
            if (inActions && line.StartsWith("### ", StringComparison.Ordinal))
            {
                owner = line[4..].Trim().TrimStart('@').Trim(':', '*', ' ');
                continue;
            }
            if (inActions && (line.StartsWith("- ", StringComparison.Ordinal) || line.StartsWith("* ", StringComparison.Ordinal)))
            {
                var item = line[2..].Trim();
                if (item.StartsWith("[ ]", StringComparison.Ordinal) || item.StartsWith("[x]", StringComparison.OrdinalIgnoreCase))
                {
                    item = item[3..].Trim();
                }
                if (item.Length is >= 8 and <= 320 && !results.Any(e => string.Equals(e.Text, item, StringComparison.OrdinalIgnoreCase)))
                {
                    results.Add((owner, item));
                    if (results.Count >= 16) { break; }
                }
            }
        }
        return [.. results];
    }

    private static string[] ExtractDecisions(string? summaryMd, string? transcript)
    {
        var list = new List<string>();
        foreach (var source in new[] { summaryMd, transcript })
        {
            if (string.IsNullOrWhiteSpace(source)) { continue; }
            foreach (var raw in source.Split(['\n', '\r', '.', '!', '?'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                if (raw.Length is >= 12 and <= 240 && DecisionCueRegex().IsMatch(raw) && !list.Contains(raw, StringComparer.OrdinalIgnoreCase))
                {
                    list.Add(raw.TrimStart('-', '*', ' '));
                    if (list.Count >= 8) { return [.. list]; }
                }
            }
        }
        return [.. list];
    }

    private static string HumanizeEmail(string email)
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

    [GeneratedRegex(@"\b(?:[A-Z]{2,10}|[A-Z][a-z]+(?:[A-Z][a-z0-9]+)+|(?:Salesforce|Qdrant|RelateDB|Orleans|LiveKit|Flutter|Aspire|Muncly|Plaud|Postgres|ClickHouse))\b", RegexOptions.CultureInvariant)]
    private static partial Regex TopicTokenRegex();

    [GeneratedRegex(@"\b(?:we decided|we agreed|agreed on|agreed to|let's go with|decision:|решили|договорились)\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex DecisionCueRegex();
}
