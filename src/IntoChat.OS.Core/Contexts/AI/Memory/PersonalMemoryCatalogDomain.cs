using System.Text;
using DigitalBrain.State;
using IntoChat.OS.Modules.AI.Memory;

namespace IntoChat.OS.Modules.AI;

/// <summary>
/// Pure functional DDD Catalog Aggregate state &amp; query/projection rules for <see cref="PersonalMemoryNeuron"/>.
/// Keeps catalog upserts, filtering, pagination, and vector/graph projection shaping 100% pure and synchronous.
/// </summary>
[ExportableState]
internal sealed record PersonalMemoryCatalogState
{
    public long Revision { get; init; }

    public MemoryCatalogHeader[] Entries { get; init; } = [];

    public MemoryCatalogHeader[] Query(string? kind = null, int skip = 0, int take = 100)
    {
        IEnumerable<MemoryCatalogHeader> query = Entries;
        if (!string.IsNullOrWhiteSpace(kind))
        {
            var filter = kind.Trim();
            query = query.Where(h =>
                string.Equals(h.Kind.ToString(), filter, StringComparison.OrdinalIgnoreCase)
                || string.Equals(MemoryProjectionBuilder.ToKindTag(h.Kind), filter, StringComparison.OrdinalIgnoreCase));
        }

        return query
            .OrderByDescending(static h => h.OccurredAt)
            .ThenByDescending(static h => h.Importance)
            .Skip(Math.Max(0, skip))
            .Take(Math.Clamp(take, 1, 1_000))
            .ToArray();
    }

    public PersonalMemoryCatalogState UpsertHeaders(IReadOnlyList<MemoryCatalogHeader> incoming)
    {
        ArgumentNullException.ThrowIfNull(incoming);
        if (incoming.Count == 0)
        {
            return this;
        }

        var byId = new Dictionary<string, MemoryCatalogHeader>(Entries.Length + incoming.Count, StringComparer.Ordinal);
        foreach (var existing in Entries)
        {
            byId[existing.MemoryId] = existing;
        }

        foreach (var header in incoming)
        {
            byId[header.MemoryId] = header;
        }

        var nextEntries = byId.Values
            .OrderByDescending(static h => h.OccurredAt)
            .ToArray();

        return new PersonalMemoryCatalogState
        {
            Revision = Revision + 1,
            Entries = nextEntries,
        };
    }

    public (PersonalMemoryCatalogState Next, bool Removed) RemoveHeader(MemoryId id)
    {
        var remaining = Entries
            .Where(h => !string.Equals(h.MemoryId, id.Value, StringComparison.Ordinal))
            .ToArray();

        if (remaining.Length == Entries.Length)
        {
            return (this, false);
        }

        return (new PersonalMemoryCatalogState
        {
            Revision = Revision + 1,
            Entries = remaining,
        }, true);
    }
}

/// <summary>
/// Pure projection builder transforming authoritative <see cref="MemoryEntryRecord"/> aggregates
/// into catalog headers, Qdrant vector documents, and RelateDB ontology mutations.
/// </summary>
internal static class MemoryProjectionBuilder
{
    public static MemoryCatalogHeader ToHeader(MemoryEntryRecord record)
    {
        ArgumentNullException.ThrowIfNull(record);
        return new MemoryCatalogHeader(
            MemoryId: record.MemoryId,
            Kind: record.Kind,
            Trust: record.Trust,
            Scope: record.Scope,
            Title: record.Title,
            Summary: ClipSummary(record.Summary),
            Importance: record.Importance,
            OccurredAt: record.OccurredAt,
            SourceRef: record.SourceRef ?? record.RecordingFileId ?? record.MeetingEventRef,
            Participants: record.Participants.Length > 0 ? record.Participants : null);
    }

    public static (List<VectorMemoryDocument> Summaries, List<VectorMemoryDocument> Chunks) BuildVectorDocuments(
        IReadOnlyList<MemoryEntryRecord> records)
    {
        var summaryDocs = new List<VectorMemoryDocument>(records.Count);
        var chunkDocs = new List<VectorMemoryDocument>();

        foreach (var rec in records)
        {
            var kindTag = ToKindTag(rec.Kind);
            var trustTag = ToTrustTag(rec.Trust);
            summaryDocs.Add(new VectorMemoryDocument(
                Id: $"sum:{rec.MemoryId}",
                Kind: kindTag,
                Title: rec.Title,
                Text: rec.Summary,
                OccurredAt: rec.OccurredAt,
                RecordingFileId: rec.RecordingFileId,
                MeetingEventRef: rec.MeetingEventRef,
                Participants: rec.Participants,
                Language: rec.Language,
                ConversationId: rec.ConversationId,
                Trust: trustTag,
                MemoryId: rec.MemoryId));

            if (rec.Transcript.Length > 0)
            {
                var windows = BuildUtteranceWindows(rec.Transcript);
                for (var i = 0; i < windows.Count; i++)
                {
                    var win = windows[i];
                    chunkDocs.Add(new VectorMemoryDocument(
                        Id: $"chk:{rec.MemoryId}:{i}",
                        Kind: kindTag,
                        Title: rec.Title,
                        Text: win.Text,
                        OccurredAt: win.At,
                        RecordingFileId: rec.RecordingFileId,
                        MeetingEventRef: rec.MeetingEventRef,
                        Participants: rec.Participants,
                        Language: rec.Language,
                        ConversationId: rec.ConversationId,
                        Speaker: win.PrimarySpeaker,
                        Trust: trustTag,
                        MemoryId: rec.MemoryId));
                }
            }
        }

        return (summaryDocs, chunkDocs);
    }

    public static (List<MemoryEntity> Entities, List<MemoryLink> Links) BuildGraphMutations(
        IReadOnlyList<MemoryEntryRecord> records,
        MemoryEntity[]? extraEntities,
        MemoryLink[]? extraLinks)
    {
        var entities = new List<MemoryEntity>(extraEntities ?? []);
        var links = new List<MemoryLink>(extraLinks ?? []);

        foreach (var rec in records)
        {
            entities.Add(new MemoryEntity("Memory", "memoryId", rec.MemoryId, new Dictionary<string, object?>
            {
                ["memoryId"] = rec.MemoryId,
                ["kind"] = ToKindTag(rec.Kind),
                ["title"] = rec.Title,
                ["occurredAt"] = rec.OccurredAt.ToString("O"),
                ["occurredAtMs"] = rec.OccurredAt.ToUnixTimeMilliseconds(),
            }));

            if (!string.IsNullOrWhiteSpace(rec.MeetingEventRef))
            {
                links.Add(new MemoryLink("Memory", "memoryId", rec.MemoryId, "MEMORY_OF", "Meeting", "eventId", rec.MeetingEventRef));
            }

            if (!string.IsNullOrWhiteSpace(rec.RecordingFileId))
            {
                links.Add(new MemoryLink("Memory", "memoryId", rec.MemoryId, "MEMORY_OF", "Recording", "fileId", rec.RecordingFileId));
            }
        }

        return (entities, links);
    }

    public static string? FormatRecordingChapter(MemoryEntryRecord? authoritative, int? chapterIndex)
    {
        if (authoritative is not { Transcript.Length: > 0 })
        {
            return null;
        }

        var lines = authoritative.Transcript;
        if (chapterIndex is { } ch && ch >= 0)
        {
            const int chapterLines = 40;
            var start = Math.Min(ch * chapterLines, lines.Length);
            var count = Math.Min(chapterLines, lines.Length - start);
            return string.Join('\n', lines.Skip(start).Take(count).Select(static u => $"{u.SpeakerName}: {u.Text}"));
        }

        return string.Join('\n', lines.Take(60).Select(static u => $"{u.SpeakerName}: {u.Text}"));
    }

    public static string ClipSummary(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return string.Empty;
        }

        var trimmed = text.Trim();
        return trimmed.Length <= 320 ? trimmed : trimmed[..320] + "…";
    }

    public static string BuildEpisodePreview(
        string title,
        MemoryUtterance[] utterances,
        string[] decisions,
        string[] actions)
    {
        var sb = new StringBuilder();
        if (!string.IsNullOrWhiteSpace(title))
        {
            sb.AppendLine(title.Trim());
        }

        foreach (var u in utterances.Take(8))
        {
            var t = u.Text.Length <= 200 ? u.Text : u.Text[..200] + "…";
            sb.Append("- ").Append(u.SpeakerName).Append(": ").AppendLine(t);
        }

        if (decisions.Length > 0)
        {
            sb.Append("Decisions: ").AppendLine(string.Join("; ", decisions));
        }

        if (actions.Length > 0)
        {
            sb.Append("Actions: ").AppendLine(string.Join("; ", actions));
        }

        return sb.ToString().Trim();
    }

    public static List<(string Text, DateTimeOffset At, string PrimarySpeaker)> BuildUtteranceWindows(MemoryUtterance[] utterances)
    {
        const int maxChars = 1_800;
        var list = new List<(string, DateTimeOffset, string)>();
        var sb = new StringBuilder();
        var at = utterances[0].OccurredAt;
        var speaker = utterances[0].SpeakerName;

        foreach (var u in utterances)
        {
            if (string.IsNullOrWhiteSpace(u.Text))
            {
                continue;
            }

            var line = $"[{u.OccurredAt:HH:mm} {u.SpeakerName}]: {u.Text}";
            if (sb.Length > 0 && sb.Length + line.Length + 1 > maxChars)
            {
                list.Add((sb.ToString().TrimEnd(), at, speaker));
                sb.Clear();
                at = u.OccurredAt;
                speaker = u.SpeakerName;
            }

            sb.AppendLine(line);
        }

        if (sb.Length > 0)
        {
            list.Add((sb.ToString().TrimEnd(), at, speaker));
        }

        return list;
    }

    public static MemoryEntryKind MapSourceKind(MemorySourceKind kind) => kind switch
    {
        MemorySourceKind.VoiceVideoCall => MemoryEntryKind.CallEpisode,
        MemorySourceKind.CalendarMeeting => MemoryEntryKind.CalendarMeeting,
        MemorySourceKind.PlaudRecording => MemoryEntryKind.PlaudRecording,
        _ => MemoryEntryKind.ChatEpisode,
    };

    public static string ToKindTag(MemoryEntryKind kind) => kind switch
    {
        MemoryEntryKind.Rule => "rule",
        MemoryEntryKind.Preference => "preference",
        MemoryEntryKind.Fact => "fact",
        MemoryEntryKind.CallEpisode => "call",
        MemoryEntryKind.CalendarMeeting => "meeting",
        MemoryEntryKind.PlaudRecording => "recording",
        _ => "assistant_chat",
    };

    public static string ToTrustTag(MemoryTrustLevel trust) => trust switch
    {
        MemoryTrustLevel.OwnerRule => "owner_rule",
        MemoryTrustLevel.OwnerDirect => "owner_direct",
        MemoryTrustLevel.SharedParticipant => "shared_participant",
        _ => "imported_history",
    };
}
