using System.Buffers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using IntoChat.OS.Modules.Apps;
using IntoChat.OS.Modules.Flutter.Conversations;

namespace IntoChat.OS.Modules.AI.Conversations;

internal sealed record LoggedEntry(
    long Revision,
    ConversationEntry Entry,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] CallSummaryDto? CallSummary = null);

internal static class ConversationLog
{
    public const int MaxEntries = 1_024;
    public const int CoveredPreview = 512;

    public static LoggedEntry[] Append(LoggedEntry[] log, long revision, params ConversationEntry[] entries)
    {
        ArgumentNullException.ThrowIfNull(log);
        ArgumentNullException.ThrowIfNull(entries);
        if (entries.Length == 0)
        {
            return log;
        }

        var seen = new HashSet<EntryId>(log.Length + entries.Length);
        foreach (var item in log)
        {
            seen.Add(item.Entry.Id);
        }

        var combined = new LoggedEntry[log.Length + entries.Length];
        Array.Copy(log, combined, log.Length);
        var hasSummary = CopyEntries(combined, log.Length, seen, revision, entries);
        if (hasSummary)
        {
            ShrinkCoveredPayloads(combined);
        }

        return combined.Length > MaxEntries ? combined[(combined.Length - MaxEntries)..] : combined;
    }

    public static ConversationEntry[] Visible(LoggedEntry[] log, long? since, bool owner)
    {
        ArgumentNullException.ThrowIfNull(log);
        var result = new List<ConversationEntry>(log.Length);
        foreach (var item in log)
        {
            if ((since is { } rev && item.Revision <= rev) || (!owner && item.Entry.Visible != Visibility.Everyone))
            {
                continue;
            }

            result.Add(item.Entry);
        }

        return [.. result];
    }

    public static bool IsSuperseded(LoggedEntry[] log, EntryId reply)
    {
        ArgumentNullException.ThrowIfNull(log);
        return log.Any(item => item.Entry is Said { Replaces: { } replaced } && replaced == reply);
    }

    public static Said? SaidWithMessageId(LoggedEntry[] log, string messageId, Participant sender)
    {
        ArgumentNullException.ThrowIfNull(log);
        for (var i = log.Length - 1; i >= 0; i--)
        {
            if (log[i].Entry is Said said && string.Equals(said.MessageId, messageId, StringComparison.Ordinal) && said.By == sender)
            {
                return said;
            }
        }

        return null;
    }

    public static LoggedEntry[] Replace(LoggedEntry[] log, EntryId target, long revision, Func<Said, Said> transform)
    {
        ArgumentNullException.ThrowIfNull(log);
        ArgumentNullException.ThrowIfNull(transform);
        var index = Array.FindIndex(log, item => item.Entry.Id == target);
        if (index < 0 || log[index].Entry is not Said existing)
        {
            throw new KeyNotFoundException($"Conversation entry '{target}' was not found.");
        }

        var copy = new LoggedEntry[log.Length];
        Array.Copy(log, copy, log.Length);
        copy[index] = new LoggedEntry(revision, transform(existing));
        return copy;
    }

    internal static int LastSummaryIndex(LoggedEntry[] log)
    {
        for (var i = log.Length - 1; i >= 0; i--)
        {
            if (log[i].Entry is Summarized)
            {
                return i;
            }
        }

        return -1;
    }

    internal static int CoveredEndIndex(LoggedEntry[] log, int summaryIndex)
    {
        if (summaryIndex < 0 || log[summaryIndex].Entry is not Summarized sum)
        {
            return -1;
        }

        var upToIndex = Array.FindIndex(log, item => item.Entry.Id == sum.UpTo);
        return upToIndex >= 0 && upToIndex < summaryIndex ? upToIndex : summaryIndex - 1;
    }

    internal static string ShrinkJson(string json, int maxTotalLength)
    {
        if (json.Length <= maxTotalLength)
        {
            return json;
        }

        var maxPreview = Math.Max(0, maxTotalLength - 64);
        while (true)
        {
            var previewLen = Math.Min(maxPreview, json.Length);
            if (previewLen > 0 && char.IsHighSurrogate(json[previewLen - 1]))
            {
                previewLen--;
            }

            var encoded = EncodeTruncated(json, previewLen);
            if (encoded.Length <= maxTotalLength || previewLen == 0)
            {
                return encoded;
            }

            var excess = encoded.Length - maxTotalLength;
            maxPreview = Math.Max(0, previewLen - Math.Max(1, excess));
        }
    }

    private static bool CopyEntries(LoggedEntry[] combined, int writeAt, HashSet<EntryId> seen, long revision, ConversationEntry[] entries)
    {
        var hasSummary = false;
        foreach (var entry in entries)
        {
            ArgumentNullException.ThrowIfNull(entry);
            if (!seen.Add(entry.Id))
            {
                throw new ArgumentException($"Entry id '{entry.Id}' is already in the conversation log.", nameof(entries));
            }

            hasSummary |= entry is Summarized;
            combined[writeAt++] = new LoggedEntry(revision, entry, (entry as Said)?.CallSummary);
        }

        return hasSummary;
    }

    private static void ShrinkCoveredPayloads(LoggedEntry[] log)
    {
        var coveredEnd = CoveredEndIndex(log, LastSummaryIndex(log));
        for (var i = 0; i <= coveredEnd; i++)
        {
            var item = log[i];
            log[i] = item.Entry switch
            {
                Called called when called.ArgsJson.Length > CoveredPreview => item with { Entry = called with { ArgsJson = ShrinkJson(called.ArgsJson, CoveredPreview) } },
                Returned returned when returned.ResultJson.Length > CoveredPreview => item with { Entry = returned with { ResultJson = ShrinkJson(returned.ResultJson, CoveredPreview) } },
                _ => item,
            };
        }
    }

    private static string EncodeTruncated(string original, int previewLen)
    {
        var buffer = new ArrayBufferWriter<byte>(previewLen + 64);
        using (var writer = new Utf8JsonWriter(buffer))
        {
            writer.WriteStartObject();
            writer.WriteBoolean("truncated", true);
            writer.WriteNumber("characters", original.Length);
            writer.WriteString("preview", original.AsSpan(0, previewLen));
            writer.WriteEndObject();
        }

        return Encoding.UTF8.GetString(buffer.WrittenSpan);
    }
}
