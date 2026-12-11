using System.Globalization;
using System.Net.Mail;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace IntoChat.OS.Modules.AI.Memory;

/// <summary>Normalized identity of a participant referenced in an email, attendee record, or speaker turn.</summary>
public readonly record struct MemoryParticipantRef(string Key, string Name, string? Email);

/// <summary>Typed diarized utterance row input for deterministic transcript coalescing and bounding.</summary>
public readonly record struct RawTranscriptSegment(int Index, string? Speaker, string Text);

/// <summary>
/// Pure DDD extraction and normalization primitives for Calendar and Plaud archives:
/// participant identity parsing, Markdown task/owner extraction, Plaud JSON AST parsing, and bounded speaker coalescing.
/// </summary>
public static partial class MemoryArchiveProjections
{
    public const int MaxUtteranceCharacters = 1_600;
    public const int MaxRecordingTranscriptCharacters = 40_000;

    public static MemoryParticipantRef? TryParseParticipant(string? raw, string? explicitDisplayName = null)
    {
        if (string.IsNullOrWhiteSpace(raw) && string.IsNullOrWhiteSpace(explicitDisplayName))
        {
            return null;
        }

        var trimmed = (raw ?? string.Empty).Trim().Trim('"', '\'');
        var name = string.IsNullOrWhiteSpace(explicitDisplayName) ? null : explicitDisplayName.Trim();
        string? email = null;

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
        return email is null && slug.Length == 0
            ? null
            : new MemoryParticipantRef(email ?? $"person:{slug}", resolvedName, email);
    }

    /// <summary>
    /// Coalesces consecutive same-speaker turns up to <see cref="MaxUtteranceCharacters"/> and bounds total characters
    /// per recording to <see cref="MaxRecordingTranscriptCharacters"/> so multi-item RPC pages stay under 512 KiB even in 6-byte Cyrillic JSON.
    /// </summary>
    public static (MemoryUtterance[] Utterances, MemoryParticipantRef[] Speakers) CoalesceBoundedTranscript(
        IReadOnlyList<RawTranscriptSegment>? segments,
        string? fallbackText,
        DateTimeOffset occurredAt)
    {
        var utterances = new List<MemoryUtterance>();
        var speakers = new Dictionary<string, MemoryParticipantRef>(StringComparer.OrdinalIgnoreCase);
        var totalChars = 0;

        void AppendTurn(string turnId, string speaker, string rawText)
        {
            var remaining = MaxRecordingTranscriptCharacters - totalChars;
            if (remaining <= 0 || string.IsNullOrWhiteSpace(rawText)) { return; }
            var text = rawText.Trim();
            if (text.Length > remaining) { text = text[..remaining]; }

            if (utterances.Count > 0
                && string.Equals(utterances[^1].SpeakerId, speaker, StringComparison.Ordinal)
                && utterances[^1].Text.Length + 1 + text.Length <= MaxUtteranceCharacters)
            {
                var prev = utterances[^1];
                utterances[^1] = prev with { Text = $"{prev.Text} {text}" };
                totalChars += 1 + text.Length;
            }
            else
            {
                utterances.Add(new MemoryUtterance(turnId, speaker, speaker, IsOwner: false, text, occurredAt));
                totalChars += text.Length;
            }
        }

        if (segments is { Count: > 0 })
        {
            foreach (var seg in segments.OrderBy(static s => s.Index))
            {
                if (TryParseParticipant(seg.Speaker) is { } sp) { speakers[sp.Key] = sp; }
                var label = string.IsNullOrWhiteSpace(seg.Speaker) ? "Speaker" : seg.Speaker.Trim();
                AppendTurn($"seg-{seg.Index}", label, seg.Text);
                if (totalChars >= MaxRecordingTranscriptCharacters) { break; }
            }
        }
        else if (!string.IsNullOrWhiteSpace(fallbackText))
        {
            var lines = fallbackText.Replace("\r\n", "\n", StringComparison.Ordinal)
                .Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            for (var i = 0; i < lines.Length && totalChars < MaxRecordingTranscriptCharacters; i++)
            {
                var line = lines[i];
                var colon = line.IndexOf(':', StringComparison.Ordinal);
                if (colon is > 1 and <= 40 && !line[..colon].Contains("//", StringComparison.Ordinal) && TryParseParticipant(line[..colon]) is { } sp)
                {
                    speakers[sp.Key] = sp;
                    AppendTurn($"line-{i}", sp.Name, line[(colon + 1)..]);
                }
                else
                {
                    AppendTurn($"line-{i}", "Transcript", line);
                }
            }
        }

        return ([.. utterances], [.. speakers.Values]);
    }

    public static (string? Assignee, string Text)[] ExtractMarkdownOwnerAndTaskItems(string? markdown)
    {
        if (string.IsNullOrWhiteSpace(markdown)) { return []; }
        var results = new List<(string? Assignee, string Text)>();
        string? currentOwner = null;

        foreach (var raw in markdown.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n'))
        {
            var line = raw.Trim();
            if (line.Length == 0) { continue; }
            if (line.StartsWith("## ", StringComparison.Ordinal)) { currentOwner = null; continue; }
            if (line.StartsWith("### ", StringComparison.Ordinal))
            {
                var heading = line[4..].Trim().Trim('*', '_', ':').Trim();
                currentOwner = heading.StartsWith('@') && heading.Length > 1 ? heading[1..].Trim('*', '_', ':', ' ') : null;
                continue;
            }
            if (!line.StartsWith("- ", StringComparison.Ordinal) && !line.StartsWith("* ", StringComparison.Ordinal)) { continue; }

            var body = line[2..].Trim();
            var isCheckbox = body.StartsWith("[ ]", StringComparison.Ordinal) || body.StartsWith("[x]", StringComparison.OrdinalIgnoreCase);
            if (isCheckbox) { body = body[3..].Trim(); }

            if ((currentOwner is not null || isCheckbox)
                && body.Length is >= 4 and <= 360
                && !results.Any(e => string.Equals(e.Text, body, StringComparison.OrdinalIgnoreCase)))
            {
                results.Add((currentOwner, body));
                if (results.Count >= 24) { break; }
            }
        }
        return [.. results];
    }

    public static void AppendJsonArrayProperty(string? json, string propertyName, List<string> target)
    {
        if (string.IsNullOrWhiteSpace(json)) { return; }
        try
        {
            using var doc = JsonDocument.Parse(json);
            if (doc.RootElement.ValueKind != JsonValueKind.Array) { return; }
            foreach (var el in doc.RootElement.EnumerateArray())
            {
                if (el.ValueKind == JsonValueKind.Object
                    && el.TryGetProperty(propertyName, out var prop)
                    && prop.ValueKind == JsonValueKind.String
                    && prop.GetString()?.Trim() is { Length: > 0 } val
                    && !target.Contains(val, StringComparer.OrdinalIgnoreCase))
                {
                    target.Add(val);
                }
            }
        }
        catch (JsonException)
        {
        }
    }

    public static string CleanPlaudMarkdown(string? raw)
        => string.IsNullOrWhiteSpace(raw) ? string.Empty : PlaudImageLinkRegex().Replace(raw, string.Empty).Trim();

    public static (string SummaryMd, string[] Topics, string[] Highlights) ExtractPlaudContent(
        string? rawSummaryMd,
        string? recordingOutlineJson,
        IEnumerable<(string Type, string? Tab, string? Body, string? ItemsJson)> contentObjects)
    {
        var (topics, highlights, appendix) = (new List<string>(), new List<string>(), new StringBuilder());
        AppendJsonArrayProperty(recordingOutlineJson, "topic", topics);
        foreach (var (type, tab, body, itemsJson) in contentObjects)
        {
            if (string.Equals(type, "OUTLINE", StringComparison.OrdinalIgnoreCase))
            {
                AppendJsonArrayProperty(itemsJson, "topic", topics);
            }
            else if (string.Equals(type, "MARK_MEMO", StringComparison.OrdinalIgnoreCase))
            {
                AppendJsonArrayProperty(itemsJson, "mark_content", highlights);
            }

            if ((type is "OUTLINE" or "MARK_MEMO" || type.StartsWith("NOTE:", StringComparison.OrdinalIgnoreCase))
                && CleanPlaudMarkdown(body) is { Length: > 0 } clean)
            {
                appendix.AppendLine().Append("## ").AppendLine(tab ?? type).AppendLine(clean);
            }
        }

        var baseMd = CleanPlaudMarkdown(rawSummaryMd);
        var combined = appendix.Length == 0 ? baseMd : $"{baseMd}\n{appendix}".Trim();
        return (combined, [.. topics.Take(12)], [.. highlights.Take(12)]);
    }

    public static (MemoryParticipantRef Person, bool IsOrganizer)[] CollectCalendarParticipants(
        IEnumerable<(string? Email, string? DisplayName, bool IsOrganizer)> structuredAttendees,
        string? rawAttendeesList,
        string? organizerEmail)
    {
        var map = new Dictionary<string, (MemoryParticipantRef Person, bool IsOrganizer)>(StringComparer.OrdinalIgnoreCase);
        foreach (var (email, displayName, isOrg) in structuredAttendees)
        {
            if (TryParseParticipant(email, displayName) is { } p) { map[p.Key] = (p, isOrg); }
        }
        foreach (var tok in (rawAttendeesList ?? string.Empty).Split([',', ';'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (TryParseParticipant(tok) is { } p && !map.ContainsKey(p.Key))
            {
                map[p.Key] = (p, organizerEmail is not null && string.Equals(p.Email, organizerEmail, StringComparison.OrdinalIgnoreCase));
            }
        }
        if (organizerEmail is not null && TryParseParticipant(organizerEmail) is { } org && !map.ContainsKey(org.Key))
        {
            map[org.Key] = (org, true);
        }
        return [.. map.Values];
    }

    public static string? ExtractIcalInstanceBaseId(string eventId)
        => IcalInstanceSuffixRegex().Match(eventId) is { Success: true, Index: > 4 } m ? eventId[..m.Index] : null;

    public static string HashId(params string[] parts)
        => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(string.Join('|', parts)))[..16]);

    public static long ParseLong(string? value)
        => long.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var n) ? n : 0;

    private static bool TryNormalizeEmail(string value, out string normalized)
    {
        normalized = string.Empty;
        if (!value.Contains('@', StringComparison.Ordinal) || value.StartsWith('@') || !MailAddress.TryCreate(value, out var addr))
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

    [GeneratedRegex(@"!\?\[[^\]]*\]\(plaud://[^)]+\)|\[\]\(plaud://[^)]+\)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex PlaudImageLinkRegex();

    [GeneratedRegex(@"^speaker(?:\s+\d+)?$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex DiarizationSlotRegex();

    [GeneratedRegex(@"_\d{8}T\d{6}Z$", RegexOptions.CultureInvariant)]
    private static partial Regex IcalInstanceSuffixRegex();
}
