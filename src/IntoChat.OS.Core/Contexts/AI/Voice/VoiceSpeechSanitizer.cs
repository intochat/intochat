using System.Collections.Concurrent;
using System.Text;
using System.Text.RegularExpressions;

namespace IntoChat.OS.Modules.AI.Voice;

/// <summary>
/// Delivery modality for an assistant turn.
/// </summary>
public enum ResponseModality
{
    Text = 0,
    Voice = 1,
}

/// <summary>
/// Deterministic ASD-STE100 voice directive, modality propagation helper, and TTS/caption sanitizer.
/// Strips fenced code blocks, raw JSON, markdown formatting, and URLs, and enforces a hard spoken budget
/// so voice replies stay crisp and natural.
/// </summary>
public static partial class VoiceSpeechSanitizer
{
    public const int DefaultMaxSentences = 3;
    public const int DefaultMaxChars = 450;
    internal const string VoiceMessageIdPrefix = "voice:";

    /// <summary>
    /// Single unified ASD-STE100 Voice Directive shared by <c>AgentTurnEngineNeuron</c>,
    /// <c>TalkEndpoint</c>, and <c>VoiceContextAssembler</c>.
    /// </summary>
    public const string AsdSte100VoiceDirective =
        "Voice response rules (ASD-STE100): Reply in 1 to 3 short spoken sentences. "
        + "Use at most 20 words per sentence. Use active voice and plain everyday words. "
        + "Never output markdown, bullet lists, numbered lists, code blocks, JSON, or URLs.";

    private static readonly ConcurrentDictionary<string, int> ActiveVoiceTurnsByConversation = new(StringComparer.OrdinalIgnoreCase);

    internal static IDisposable BeginVoiceTurnScope(string? conversationKey)
    {
        if (string.IsNullOrWhiteSpace(conversationKey))
        {
            return NoopDisposable.Instance;
        }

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

        if (!string.IsNullOrWhiteSpace(conversationKey))
        {
            var normalized = NormalizeKey(conversationKey);
            if (ActiveVoiceTurnsByConversation.TryGetValue(normalized, out var count) && count > 0)
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// Strips fenced code blocks, raw JSON payloads, markdown syntax, and URLs,
    /// then enforces a hard spoken budget of <paramref name="maxSentences"/> sentences
    /// and <paramref name="maxChars"/> characters.
    /// </summary>
    public static string Sanitize(string? input, int maxSentences = DefaultMaxSentences, int maxChars = DefaultMaxChars)
    {
        if (string.IsNullOrWhiteSpace(input))
        {
            return string.Empty;
        }

        var text = input.Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n');

        // 1. Remove fenced code blocks (closed and unclosed trailing fences).
        text = FencedCodeBlockRegex().Replace(text, " ");
        var unclosedFence = text.IndexOf("```", StringComparison.Ordinal);
        if (unclosedFence >= 0)
        {
            text = text[..unclosedFence];
        }

        // 2. Remove raw JSON objects/arrays that look like tool calls or structured payloads.
        text = StripJsonPayloads(text);

        // 3. Replace markdown links [label](url) with label, then strip bare URLs.
        text = MarkdownLinkRegex().Replace(text, "$1");
        text = BareUrlRegex().Replace(text, " ");

        // 4. Strip markdown headings, blockquotes, horizontal rules, and list prefixes line-by-line.
        var lines = text.Split('\n');
        var sb = new StringBuilder(text.Length);
        foreach (var rawLine in lines)
        {
            var line = rawLine.Trim();
            if (line.Length == 0 || HorizontalRuleRegex().IsMatch(line))
            {
                continue;
            }

            line = LinePrefixRegex().Replace(line, string.Empty).Trim();
            if (line.Length == 0)
            {
                continue;
            }

            if (sb.Length > 0)
            {
                sb.Append(' ');
            }

            sb.Append(line);
        }

        text = sb.ToString();

        // 5. Strip inline markdown emphasis and backticks.
        text = InlineCodeRegex().Replace(text, "$1");
        text = BoldItalicRegex().Replace(text, "$1");
        text = StrikethroughRegex().Replace(text, "$1");
        text = text.Replace("`", string.Empty, StringComparison.Ordinal);

        // 6. Collapse whitespace.
        text = MultiWhitespaceRegex().Replace(text, " ").Trim();
        if (text.Length == 0)
        {
            return string.Empty;
        }

        // 7. Enforce hard spoken budget (sentences + characters).
        return ApplySpokenBudget(text, Math.Max(1, maxSentences), Math.Max(1, maxChars));
    }

    private static string StripJsonPayloads(string text)
    {
        if (!text.Contains('{') && !text.Contains('['))
        {
            return text;
        }

        var sb = new StringBuilder(text.Length);
        var i = 0;
        while (i < text.Length)
        {
            var ch = text[i];
            if (ch is '{' or '[')
            {
                var close = ch == '{' ? '}' : ']';
                var depth = 0;
                var inString = false;
                var escaped = false;
                var end = -1;

                for (var j = i; j < text.Length; j++)
                {
                    var c = text[j];
                    if (inString)
                    {
                        if (escaped)
                        {
                            escaped = false;
                        }
                        else if (c == '\\')
                        {
                            escaped = true;
                        }
                        else if (c == '"')
                        {
                            inString = false;
                        }
                        continue;
                    }

                    if (c == '"')
                    {
                        inString = true;
                    }
                    else if (c == ch)
                    {
                        depth++;
                    }
                    else if (c == close)
                    {
                        depth--;
                        if (depth == 0)
                        {
                            end = j;
                            break;
                        }
                    }
                }

                if (end > i)
                {
                    var slice = text.AsSpan(i, end - i + 1);
                    if (LooksLikeJson(slice))
                    {
                        sb.Append(' ');
                        i = end + 1;
                        continue;
                    }
                }
            }

            sb.Append(ch);
            i++;
        }

        return sb.ToString();
    }

    private static bool LooksLikeJson(ReadOnlySpan<char> slice)
    {
        if (slice.Length < 2)
        {
            return false;
        }

        // Object with quoted key: {"foo": ...}
        if (slice[0] == '{' && slice.IndexOf("\":", StringComparison.Ordinal) >= 0)
        {
            return true;
        }

        // Array of objects or quoted strings: [{"a":1}] or ["a","b"]
        if (slice[0] == '[' && (slice.IndexOf("\":", StringComparison.Ordinal) >= 0 || slice.IndexOf("\",\"", StringComparison.Ordinal) >= 0))
        {
            return true;
        }

        return false;
    }

    private static string ApplySpokenBudget(string text, int maxSentences, int maxChars)
    {
        var sentenceEndings = new List<int>(maxSentences + 1);
        for (var i = 0; i < text.Length; i++)
        {
            var c = text[i];
            if (c is '.' or '!' or '?')
            {
                var isEnd = i == text.Length - 1 || char.IsWhiteSpace(text[i + 1]);
                if (isEnd)
                {
                    sentenceEndings.Add(i + 1);
                    if (sentenceEndings.Count == maxSentences)
                    {
                        break;
                    }
                }
            }
        }

        var budgeted = sentenceEndings.Count >= maxSentences
            ? text[..sentenceEndings[maxSentences - 1]].Trim()
            : text;

        if (budgeted.Length <= maxChars)
        {
            return budgeted;
        }

        // Prefer cutting at the last complete sentence that fits within maxChars.
        for (var i = sentenceEndings.Count - 1; i >= 0; i--)
        {
            if (sentenceEndings[i] <= maxChars)
            {
                return text[..sentenceEndings[i]].Trim();
            }
        }

        // Otherwise cut cleanly on a word boundary within maxChars.
        var cut = budgeted.LastIndexOf(' ', maxChars - 1);
        var trimmed = (cut > 0 ? budgeted[..cut] : budgeted[..(maxChars - 1)]).TrimEnd(' ', ',', ';', ':');
        if (trimmed.Length == 0)
        {
            return string.Empty;
        }

        var last = trimmed[^1];
        return last is '.' or '!' or '?' ? trimmed : trimmed + ".";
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
            if (Interlocked.Exchange(ref _disposed, 1) != 0)
            {
                return;
            }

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

    [GeneratedRegex(@"```[\s\S]*?```", RegexOptions.Compiled)]
    private static partial Regex FencedCodeBlockRegex();

    [GeneratedRegex(@"\[([^\]]+)\]\((?:https?|os)://[^\)]+\)", RegexOptions.IgnoreCase | RegexOptions.Compiled)]
    private static partial Regex MarkdownLinkRegex();

    [GeneratedRegex(@"(?:https?|os)://\S+", RegexOptions.IgnoreCase | RegexOptions.Compiled)]
    private static partial Regex BareUrlRegex();

    [GeneratedRegex(@"^(\s*[-*_]\s*){3,}$", RegexOptions.Compiled)]
    private static partial Regex HorizontalRuleRegex();

    [GeneratedRegex(@"^(?:#{1,6}\s+|>\s*|[-*+]\s+|\d+[.)]\s+)+", RegexOptions.Compiled)]
    private static partial Regex LinePrefixRegex();

    [GeneratedRegex(@"`([^`]+)`", RegexOptions.Compiled)]
    private static partial Regex InlineCodeRegex();

    [GeneratedRegex(@"(?:\*\*|__|\*|_)([^\*_]+?)(?:\*\*|__|\*|_)", RegexOptions.Compiled)]
    private static partial Regex BoldItalicRegex();

    [GeneratedRegex(@"~~([^~]+)~~", RegexOptions.Compiled)]
    private static partial Regex StrikethroughRegex();

    [GeneratedRegex(@"\s+", RegexOptions.Compiled)]
    private static partial Regex MultiWhitespaceRegex();
}
