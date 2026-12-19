using System.Globalization;
using System.Net.Mail;
using System.Text;
using System.Text.RegularExpressions;

namespace IntoChat.OS.Modules.AI.Memory;

public readonly record struct MemoryParticipantRef(string Key, string Name, string? Email);

public readonly record struct RawTranscriptSegment(int Index, string? Speaker, string Text);

public static partial class MemoryArchiveProjections
{
    public const int MaxUtteranceCharacters = 1_600;
    public const int MaxRecordingTranscriptCharacters = 40_000;

    public static MemoryParticipantRef? TryParseParticipant(string? raw, string? explicitDisplayName = null)
    {
        if (string.IsNullOrWhiteSpace(raw) && string.IsNullOrWhiteSpace(explicitDisplayName)) { return null; }
        var trimmed = (raw ?? string.Empty).Trim().Trim('"', '\'');
        var name = string.IsNullOrWhiteSpace(explicitDisplayName) ? null : explicitDisplayName.Trim();
        var (email, resolvedName) = ResolveEmailAndName(trimmed, name);
        if (email is not null && email.EndsWith(".calendar.google.com", StringComparison.OrdinalIgnoreCase)) { return null; }
        if (email is null && (string.IsNullOrWhiteSpace(resolvedName) || DiarizationSlotRegex().IsMatch(resolvedName))) { return null; }
        var finalName = !string.IsNullOrWhiteSpace(resolvedName) ? resolvedName! : HumanizeMailboxUser(email!);
        var slug = Slugify(finalName);
        return email is null && slug.Length == 0 ? null : new MemoryParticipantRef(email ?? $"person:{slug}", finalName, email);
    }

    private static (string? Email, string? Name) ResolveEmailAndName(string trimmed, string? name)
    {
        var pipe = trimmed.IndexOf('|', StringComparison.Ordinal);
        if (pipe > 0)
        {
            var (left, right) = (trimmed[..pipe].Trim(), trimmed[(pipe + 1)..].Trim());
            if (TryNormalizeEmail(left, out var lm)) { return (lm, name ?? (right.Length > 0 ? right : null)); }
            if (TryNormalizeEmail(right, out var rm)) { return (rm, name ?? (left.Length > 0 ? left : null)); }
            return (null, name);
        }
        if (trimmed.Contains('@', StringComparison.Ordinal) && !trimmed.StartsWith('@') && MailAddress.TryCreate(trimmed, out var mail))
        {
            return (mail.Address.ToLowerInvariant(), string.IsNullOrWhiteSpace(name) && !string.IsNullOrWhiteSpace(mail.DisplayName) ? mail.DisplayName.Trim() : name);
        }
        return (null, name ?? trimmed.Trim('<', '>', '@', '*', ':').Trim());
    }

    public static (MemoryUtterance[] Utterances, MemoryParticipantRef[] Speakers) CoalesceBoundedTranscript(
        IReadOnlyList<RawTranscriptSegment>? segments, string? fallbackText, DateTimeOffset occurredAt)
    {
        var utterances = new List<MemoryUtterance>();
        var speakers = new Dictionary<string, MemoryParticipantRef>(StringComparer.OrdinalIgnoreCase);
        var totalChars = 0;
        if (segments is { Count: > 0 }) { AppendSegments(segments, occurredAt, utterances, speakers, ref totalChars); }
        else if (!string.IsNullOrWhiteSpace(fallbackText)) { AppendFallbackLines(fallbackText, occurredAt, utterances, speakers, ref totalChars); }
        return ([.. utterances], [.. speakers.Values]);
    }

    private static void AppendSegments(
        IReadOnlyList<RawTranscriptSegment> segments, DateTimeOffset occurredAt,
        List<MemoryUtterance> utterances, Dictionary<string, MemoryParticipantRef> speakers, ref int totalChars)
    {
        foreach (var seg in segments.OrderBy(static s => s.Index))
        {
            if (TryParseParticipant(seg.Speaker) is { } sp) { speakers[sp.Key] = sp; }
            var label = string.IsNullOrWhiteSpace(seg.Speaker) ? "Speaker" : seg.Speaker.Trim();
            AppendTurn($"seg-{seg.Index}", label, seg.Text, occurredAt, utterances, ref totalChars);
            if (totalChars >= MaxRecordingTranscriptCharacters) { break; }
        }
    }

    private static void AppendFallbackLines(
        string fallbackText, DateTimeOffset occurredAt,
        List<MemoryUtterance> utterances, Dictionary<string, MemoryParticipantRef> speakers, ref int totalChars)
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
                AppendTurn($"line-{i}", sp.Name, line[(colon + 1)..], occurredAt, utterances, ref totalChars);
            }
            else { AppendTurn($"line-{i}", "Transcript", line, occurredAt, utterances, ref totalChars); }
        }
    }

    private static void AppendTurn(
        string turnId, string speaker, string rawText, DateTimeOffset occurredAt,
        List<MemoryUtterance> utterances, ref int totalChars)
    {
        var remaining = MaxRecordingTranscriptCharacters - totalChars;
        if (remaining <= 0 || string.IsNullOrWhiteSpace(rawText)) { return; }
        var text = rawText.Trim();
        if (text.Length > remaining) { text = text[..remaining]; }
        if (utterances.Count > 0 && string.Equals(utterances[^1].SpeakerId, speaker, StringComparison.Ordinal)
            && utterances[^1].Text.Length + 1 + text.Length <= MaxUtteranceCharacters)
        {
            var prev = utterances[^1];
            utterances[^1] = prev with { Text = $"{prev.Text} {text}" };
            totalChars += 1 + text.Length;
            return;
        }
        utterances.Add(new MemoryUtterance(turnId, speaker, speaker, IsOwner: false, text, occurredAt));
        totalChars += text.Length;
    }

    private static bool TryNormalizeEmail(string value, out string normalized)
    {
        normalized = string.Empty;
        if (!value.Contains('@', StringComparison.Ordinal) || value.StartsWith('@') || !MailAddress.TryCreate(value, out var addr)) { return false; }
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
            if (char.IsLetterOrDigit(ch)) { _ = sb.Append(ch); }
            else if (sb.Length > 0 && sb[^1] != '-') { _ = sb.Append('-'); }
        }
        return sb.ToString().Trim('-');
    }

    [GeneratedRegex(@"^speaker(?:\s+\d+)?$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex DiarizationSlotRegex();
}
