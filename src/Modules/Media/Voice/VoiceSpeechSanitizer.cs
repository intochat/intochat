using System.Collections.Concurrent;
using System.Text;

namespace IntoChat.OS.Modules.AI.Voice;

public enum ResponseModality
{
    Text = 0,
    Voice = 1,
}

public static partial class VoiceSpeechSanitizer
{
    public const int DefaultMaxSentences = 3;
    public const int DefaultMaxChars = 450;
    internal const string VoiceMessageIdPrefix = "voice:";

    public const string AsdSte100VoiceDirective =
        "Voice response rules (ASD-STE100): Reply in 1 to 3 short spoken sentences. "
        + "Use at most 20 words per sentence. Use active voice and plain everyday words. "
        + "Never output markdown, bullet lists, numbered lists, code blocks, JSON, or URLs.";

    private static readonly ConcurrentDictionary<string, int> ActiveVoiceTurnsByConversation = new(StringComparer.OrdinalIgnoreCase);

    internal static IDisposable BeginVoiceTurnScope(string? conversationKey)
    {
        if (string.IsNullOrWhiteSpace(conversationKey)) { return NoopDisposable.Instance; }
        var normalized = NormalizeKey(conversationKey);
        ActiveVoiceTurnsByConversation.AddOrUpdate(normalized, 1, static (_, count) => count + 1);
        return new VoiceTurnScope(normalized);
    }

    internal static bool IsVoiceTurn(string? conversationKey, string? messageId)
    {
        if (!string.IsNullOrWhiteSpace(messageId)
            && messageId.Trim().StartsWith(VoiceMessageIdPrefix, StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        if (!string.IsNullOrWhiteSpace(conversationKey)
            && ActiveVoiceTurnsByConversation.TryGetValue(NormalizeKey(conversationKey), out var count)
            && count > 0)
        {
            return true;
        }

        return false;
    }

    public static string Sanitize(string? input, int maxSentences = DefaultMaxSentences, int maxChars = DefaultMaxChars)
    {
        if (string.IsNullOrWhiteSpace(input)) { return string.Empty; }

        var text = input.Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n');
        text = VoiceSpeechSanitizerRegexes.FencedCodeBlockRegex().Replace(text, " ");
        var unclosedFence = text.IndexOf("```", StringComparison.Ordinal);
        if (unclosedFence >= 0) { text = text[..unclosedFence]; }

        text = StripJsonPayloads(text);
        text = VoiceSpeechSanitizerRegexes.MarkdownLinkRegex().Replace(text, "$1");
        text = VoiceSpeechSanitizerRegexes.BareUrlRegex().Replace(text, " ");
        text = StripLineMarkdown(text);
        text = VoiceSpeechSanitizerRegexes.InlineCodeRegex().Replace(text, "$1");
        text = VoiceSpeechSanitizerRegexes.BoldItalicRegex().Replace(text, "$1");
        text = VoiceSpeechSanitizerRegexes.StrikethroughRegex().Replace(text, "$1");
        text = text.Replace("`", string.Empty, StringComparison.Ordinal);
        text = VoiceSpeechSanitizerRegexes.MultiWhitespaceRegex().Replace(text, " ").Trim();

        return text.Length == 0 ? string.Empty : ApplySpokenBudget(text, Math.Max(1, maxSentences), Math.Max(1, maxChars));
    }

    private static string StripLineMarkdown(string text)
    {
        var sb = new StringBuilder(text.Length);
        foreach (var rawLine in text.Split('\n'))
        {
            var line = rawLine.Trim();
            if (line.Length == 0 || VoiceSpeechSanitizerRegexes.HorizontalRuleRegex().IsMatch(line)) { continue; }
            line = VoiceSpeechSanitizerRegexes.LinePrefixRegex().Replace(line, string.Empty).Trim();
            if (line.Length == 0) { continue; }
            if (sb.Length > 0) { sb.Append(' '); }
            sb.Append(line);
        }
        return sb.ToString();
    }

    private static string StripJsonPayloads(string text)
    {
        if (!text.Contains('{') && !text.Contains('[')) { return text; }

        var sb = new StringBuilder(text.Length);
        for (var i = 0; i < text.Length;)
        {
            if (text[i] is '{' or '[' && TryFindBalancedJsonEnd(text, i, out var end) && LooksLikeJson(text.AsSpan(i, end - i + 1)))
            {
                sb.Append(' ');
                i = end + 1;
                continue;
            }

            sb.Append(text[i++]);
        }

        return sb.ToString();
    }

    private static bool TryFindBalancedJsonEnd(string text, int start, out int end)
    {
        var open = text[start];
        var close = open == '{' ? '}' : ']';
        var depth = 0;
        var inString = false;
        var escaped = false;
        for (var j = start; j < text.Length; j++)
        {
            var c = text[j];
            if (inString)
            {
                if (escaped) { escaped = false; }
                else if (c == '\\') { escaped = true; }
                else if (c == '"') { inString = false; }
                continue;
            }

            if (c == '"') { inString = true; }
            else if (c == open) { depth++; }
            else if (c == close && --depth == 0) { end = j; return true; }
        }

        end = -1;
        return false;
    }

    private static bool LooksLikeJson(ReadOnlySpan<char> slice)
    {
        if (slice.Length < 2) { return false; }
        if (slice[0] == '{' && slice.IndexOf("\":", StringComparison.Ordinal) >= 0) { return true; }
        return slice[0] == '[' && (slice.IndexOf("\":", StringComparison.Ordinal) >= 0 || slice.IndexOf("\",\"", StringComparison.Ordinal) >= 0);
    }

    private static string ApplySpokenBudget(string text, int maxSentences, int maxChars)
    {
        var endings = CollectSentenceEndings(text, maxSentences);
        var budgeted = endings.Count >= maxSentences ? text[..endings[maxSentences - 1]].Trim() : text;
        if (budgeted.Length <= maxChars) { return budgeted; }

        for (var i = endings.Count - 1; i >= 0; i--)
        {
            if (endings[i] <= maxChars) { return text[..endings[i]].Trim(); }
        }

        var cut = budgeted.LastIndexOf(' ', maxChars - 1);
        var trimmed = (cut > 0 ? budgeted[..cut] : budgeted[..(maxChars - 1)]).TrimEnd(' ', ',', ';', ':');
        if (trimmed.Length == 0) { return string.Empty; }
        return trimmed[^1] is '.' or '!' or '?' ? trimmed : trimmed + ".";
    }

    private static List<int> CollectSentenceEndings(string text, int maxSentences)
    {
        var endings = new List<int>(maxSentences + 1);
        for (var i = 0; i < text.Length; i++)
        {
            if (text[i] is '.' or '!' or '?' && (i == text.Length - 1 || char.IsWhiteSpace(text[i + 1])))
            {
                endings.Add(i + 1);
                if (endings.Count == maxSentences) { break; }
            }
        }
        return endings;
    }

    private static string NormalizeKey(string key)
    {
        var trimmed = key.Trim();
        var slash = trimmed.IndexOf("conversations/", StringComparison.OrdinalIgnoreCase);
        return slash >= 0 ? trimmed[slash..] : trimmed;
    }

    private sealed class VoiceTurnScope(string normalizedKey) : IDisposable
    {
        private int _disposed;

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _disposed, 1) != 0) { return; }
            ActiveVoiceTurnsByConversation.AddOrUpdate(normalizedKey, 0, static (_, count) => Math.Max(0, count - 1));
            if (ActiveVoiceTurnsByConversation.TryGetValue(normalizedKey, out var remaining) && remaining <= 0)
            {
                ActiveVoiceTurnsByConversation.TryRemove(new KeyValuePair<string, int>(normalizedKey, 0));
            }
        }
    }

    private sealed class NoopDisposable : IDisposable
    {
        public static readonly NoopDisposable Instance = new();
        public void Dispose() { }
    }
}
