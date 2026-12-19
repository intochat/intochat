using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace IntoChat.OS.Modules.AI.Memory;

public static partial class MemoryArchiveProjections
{
    public static (string? Assignee, string Text)[] ExtractMarkdownOwnerAndTaskItems(string? markdown)
    {
        if (string.IsNullOrWhiteSpace(markdown)) { return []; }
        var results = new List<(string? Assignee, string Text)>();
        string? currentOwner = null;

        foreach (var raw in markdown.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n'))
        {
            var line = raw.Trim();
            if (line.Length == 0) { continue; }
            if (TryUpdateMarkdownOwner(line, ref currentOwner)) { continue; }
            if (TryExtractTaskBody(line, currentOwner, results) && results.Count >= 24) { break; }
        }
        return [.. results];
    }

    private static bool TryUpdateMarkdownOwner(string line, ref string? currentOwner)
    {
        if (line.StartsWith("## ", StringComparison.Ordinal))
        {
            currentOwner = null;
            return true;
        }
        if (!line.StartsWith("### ", StringComparison.Ordinal)) { return false; }
        var heading = line[4..].Trim().Trim('*', '_', ':').Trim();
        currentOwner = heading.StartsWith('@') && heading.Length > 1 ? heading[1..].Trim('*', '_', ':', ' ') : null;
        return true;
    }

    private static bool TryExtractTaskBody(string line, string? currentOwner, List<(string? Assignee, string Text)> results)
    {
        if (!line.StartsWith("- ", StringComparison.Ordinal) && !line.StartsWith("* ", StringComparison.Ordinal)) { return false; }
        var body = line[2..].Trim();
        var isCheckbox = body.StartsWith("[ ]", StringComparison.Ordinal) || body.StartsWith("[x]", StringComparison.OrdinalIgnoreCase);
        if (isCheckbox) { body = body[3..].Trim(); }
        if ((currentOwner is null && !isCheckbox) || body.Length is < 4 or > 360 || results.Any(e => string.Equals(e.Text, body, StringComparison.OrdinalIgnoreCase)))
        {
            return false;
        }
        results.Add((currentOwner, body));
        return true;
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
            return;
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
            if (string.Equals(type, "OUTLINE", StringComparison.OrdinalIgnoreCase)) { AppendJsonArrayProperty(itemsJson, "topic", topics); }
            else if (string.Equals(type, "MARK_MEMO", StringComparison.OrdinalIgnoreCase)) { AppendJsonArrayProperty(itemsJson, "mark_content", highlights); }

            if ((type is "OUTLINE" or "MARK_MEMO" || type.StartsWith("NOTE:", StringComparison.OrdinalIgnoreCase)) && CleanPlaudMarkdown(body) is { Length: > 0 } clean)
            {
                _ = appendix.AppendLine().Append("## ").AppendLine(tab ?? type).AppendLine(clean);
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

    [GeneratedRegex(@"!\?\[[^\]]*\]\(plaud://[^)]+\)|\[\]\(plaud://[^)]+\)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex PlaudImageLinkRegex();

    [GeneratedRegex(@"_\d{8}T\d{6}Z$", RegexOptions.CultureInvariant)]
    private static partial Regex IcalInstanceSuffixRegex();
}
